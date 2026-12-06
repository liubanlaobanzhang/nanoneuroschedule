using Microsoft.UI.Dispatching;
using NanoNeuroSchedule.Models;

namespace NanoNeuroSchedule.Services;

public enum PomodoroPhase
{
    Work,
    ShortBreak,
    LongBreak
}

public sealed record FocusOvertimeEventArgs(Guid TaskId, string TaskTitle, int EstimatedMinutes, int FocusedSeconds);

public sealed class FocusTimerService
{
    public const int PomodorosBeforeLongBreak = 4;

    private readonly DataService _dataService;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly DispatcherQueueTimer _timer;
    private int _ticksSinceLastCheckpoint;
    private bool _hasPendingFocusTime;
    private string _completedPomodorosDate = string.Empty;
    private TimerPreset? _activePresetOverride;
    private readonly List<PlanSegmentRecord> _planRecords = [];
    private int _currentSegmentElapsedSeconds;
    private bool _segmentWarningFired;

    public TimerMode Mode { get; private set; } = TimerMode.Pomodoro;
    public PomodoroPhase Phase { get; private set; } = PomodoroPhase.Work;
    public PomodoroPhase LastCompletedPhase { get; private set; } = PomodoroPhase.Work;
    public Guid? ActivePresetId { get; private set; }
    public int CurrentSegmentIndex { get; private set; }
    public bool HasStartedPlanSession { get; private set; }
    public bool ShowTotalRemaining { get; private set; }
    public TimeSpan TotalDuration { get; private set; }
    public TimeSpan Remaining { get; private set; }
    public bool IsRunning { get; private set; }
    public bool IsForcedFullscreenLocked { get; private set; }
    public Guid? CurrentFocusTaskId { get; private set; }
    public int CompletedPomodorosToday { get; private set; }

    public event EventHandler? StateChanged;
    public event EventHandler? ControlStateChanged;
    public event EventHandler? PhaseCompleted;
    public event EventHandler<FocusOvertimeEventArgs>? TaskOvertimeReached;
    public event EventHandler<string>? SegmentWarningReached;
    public event EventHandler<string>? PlanSegmentTransitioned;
    public event EventHandler<PlanCompletedEventArgs>? PlanCompleted;
    public event EventHandler<bool>? ForcedFullscreenLockChanged;
    public event EventHandler? BreakEndedForcedFocusPromptRequested;

    public DateTimeOffset? PhaseEndAtUtc { get; private set; }
    public bool IsRemoteUpdateInProgress { get; private set; }
    public bool LastWorkUsedForcedFullscreen { get; private set; }
    public bool IsPendingBreakEndPrompt { get; private set; }
    public string TodayKey => TodayDateKey();

    public FocusTimerService(DataService dataService, DispatcherQueue dispatcherQueue)
    {
        _dataService = dataService;
        _dispatcherQueue = dispatcherQueue;

        var settings = _dataService.Store.FocusSettings;
        var todayKey = TodayDateKey();
        _completedPomodorosDate = todayKey;
        bool needsSilentSave = false;

        if (settings.LastFocusTaskId.HasValue && _dataService.GetTaskById(settings.LastFocusTaskId.Value) is not null)
        {
            CurrentFocusTaskId = settings.LastFocusTaskId;
        }
        else if (settings.LastFocusTaskId.HasValue)
        {
            CurrentFocusTaskId = null;
            settings.LastFocusTaskId = null;
            needsSilentSave = true;
        }

        if (string.Equals(settings.CompletedPomodorosDate, todayKey, StringComparison.Ordinal))
        {
            CompletedPomodorosToday = Math.Max(0, settings.CompletedPomodorosToday);
        }
        else
        {
            CompletedPomodorosToday = 0;
            settings.CompletedPomodorosDate = todayKey;
            settings.CompletedPomodorosToday = 0;
            needsSilentSave = true;
        }

        Mode = Enum.TryParse<TimerMode>(settings.ActiveTimerMode, ignoreCase: true, out var savedMode)
            ? savedMode
            : TimerMode.Pomodoro;
        ShowTotalRemaining = settings.PreferTotalRemainingDisplay;
        ActivePresetId = _dataService.GetTimerPresetById(settings.SelectedTimerPresetId)?.Id
            ?? _dataService.Store.TimerPresets.OrderBy(p => p.SortOrder).FirstOrDefault()?.Id;

        Phase = Enum.TryParse<PomodoroPhase>(settings.SavedPhase, ignoreCase: true, out var savedPhase)
            ? savedPhase
            : PomodoroPhase.Work;

        if (Mode == TimerMode.CustomPlan && ActivePreset is { Segments.Count: > 0 } initPreset)
        {
            CurrentSegmentIndex = Math.Clamp(settings.SavedPlanSegmentIndex, 0, initPreset.Segments.Count - 1);
            int plannedSec = Math.Max(5, initPreset.Segments[CurrentSegmentIndex].DurationSeconds);
            TotalDuration = TimeSpan.FromSeconds(plannedSec);
            if (settings.HasSavedSession &&
                settings.SavedTotalSeconds == plannedSec &&
                settings.SavedRemainingSeconds > 0 &&
                settings.SavedRemainingSeconds <= plannedSec)
            {
                Remaining = TimeSpan.FromSeconds(settings.SavedRemainingSeconds);
                HasStartedPlanSession = settings.HasSavedPlanSessionStarted;
            }
            else
            {
                Remaining = TotalDuration;
                HasStartedPlanSession = false;
            }
        }
        else
        {
            Mode = TimerMode.Pomodoro;
            HasStartedPlanSession = false;
            if (settings.HasSavedSession &&
                settings.SavedTotalSeconds >= 60 &&
                settings.SavedRemainingSeconds > 0 &&
                settings.SavedRemainingSeconds <= settings.SavedTotalSeconds)
            {
                TotalDuration = TimeSpan.FromSeconds(settings.SavedTotalSeconds);
                Remaining = TimeSpan.FromSeconds(settings.SavedRemainingSeconds);
            }
            else
            {
                TotalDuration = TimeSpan.FromMinutes(GetConfiguredMinutes(Phase));
                Remaining = TotalDuration;
            }
        }

        if (needsSilentSave)
        {
            _dataService.Save(notify: false);
        }

        _timer = _dispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += OnTimerTick;
    }

    private static string TodayDateKey() => DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd");

    private int GetConfiguredMinutes(PomodoroPhase phase)
    {
        var s = _dataService.Store.FocusSettings;
        return phase switch
        {
            PomodoroPhase.Work => Math.Clamp(s.WorkMinutes, 1, 240),
            PomodoroPhase.ShortBreak => Math.Clamp(s.ShortBreakMinutes, 1, 60),
            PomodoroPhase.LongBreak => Math.Clamp(s.LongBreakMinutes, 1, 90),
            _ => 25
        };
    }

    public TaskItem? CurrentFocusTask => _dataService.GetTaskById(CurrentFocusTaskId);

    public TimerPreset? ActivePreset =>
        _activePresetOverride
        ?? _dataService.GetTimerPresetById(ActivePresetId)
        ?? _dataService.Store.TimerPresets.OrderBy(p => p.SortOrder).FirstOrDefault();

    public TimerSegment? CurrentSegment
    {
        get
        {
            var segments = ActivePreset?.Segments;
            if (segments is null || segments.Count == 0) return null;
            int idx = Math.Clamp(CurrentSegmentIndex, 0, segments.Count - 1);
            return segments[idx];
        }
    }

    public bool IsCurrentSegmentBreak =>
        Mode == TimerMode.CustomPlan ? (CurrentSegment?.IsBreak ?? false) : Phase != PomodoroPhase.Work;

    public TimeSpan TotalPlanDuration
    {
        get
        {
            var segments = ActivePreset?.Segments;
            if (segments is null || segments.Count == 0) return TotalDuration;
            return TimeSpan.FromSeconds(segments.Sum(s => Math.Max(5, s.DurationSeconds)));
        }
    }

    public TimeSpan TotalPlanRemaining
    {
        get
        {
            if (Mode != TimerMode.CustomPlan) return Remaining;
            var segments = ActivePreset?.Segments;
            if (segments is null || segments.Count == 0) return Remaining;
            int idx = Math.Clamp(CurrentSegmentIndex, 0, segments.Count - 1);
            double tailSec = 0;
            for (int i = idx + 1; i < segments.Count; i++)
            {
                tailSec += Math.Max(5, segments[i].DurationSeconds);
            }
            return TimeSpan.FromSeconds(Math.Max(0, Remaining.TotalSeconds) + tailSec);
        }
    }

    public double CurrentSegmentProgress01 =>
        TotalDuration.TotalSeconds <= 0
            ? 0
            : Math.Clamp(1.0 - (Remaining.TotalSeconds / TotalDuration.TotalSeconds), 0.0, 1.0);

    public bool IsInSegmentWarningWindow =>
        Mode == TimerMode.CustomPlan &&
        IsRunning &&
        ActivePreset is { WarningBeforeEndSeconds: > 0 } p &&
        CurrentSegment is { } seg &&
        Math.Max(5, seg.DurationSeconds) > p.WarningBeforeEndSeconds &&
        Remaining.TotalSeconds > 0 &&
        Remaining.TotalSeconds <= p.WarningBeforeEndSeconds;

    public string CurrentPlanSubtitle
    {
        get
        {
            var segments = ActivePreset?.Segments;
            if (segments is null || segments.Count == 0 || CurrentSegment is not { } seg) return "方案计时";
            int idx = Math.Clamp(CurrentSegmentIndex, 0, segments.Count - 1);
            return $"{idx + 1}/{segments.Count} {seg.Name}";
        }
    }

    public bool CanGoPreviousSegment => Mode == TimerMode.CustomPlan && CurrentSegmentIndex > 0;
    public bool CanGoNextSegment => Mode == TimerMode.CustomPlan && ActivePreset?.Segments is { Count: > 0 };
    public bool CanAdjustPlanInitialProgress =>
        Mode == TimerMode.CustomPlan &&
        !IsRunning &&
        !HasStartedPlanSession &&
        !IsForcedFullscreenLocked &&
        ActivePreset?.Segments is { Count: > 0 };

    public bool IsFocusSessionInProgress =>
        Mode == TimerMode.CustomPlan
            ? (IsRunning || HasStartedPlanSession)
            : (IsRunning || (Remaining < TotalDuration && Remaining > TimeSpan.Zero));

    public static string FormatTimeSpan(TimeSpan ts) =>
        ts.TotalHours >= 1
            ? ts.ToString(@"hh\:mm\:ss")
            : ts.ToString(@"mm\:ss");

    public string FormattedRemaining => FormatTimeSpan(Remaining);

    public string FormattedPrimaryCountdown =>
        ShowTotalRemaining && Mode == TimerMode.CustomPlan
            ? FormatTimeSpan(TotalPlanRemaining)
            : FormattedRemaining;

    public double ProgressPercent =>
        TotalDuration.TotalSeconds <= 0
            ? 0
            : Math.Clamp((1.0 - (Remaining.TotalSeconds / TotalDuration.TotalSeconds)) * 100.0, 0, 100);

    private bool EnsureCurrentDayInMemory()
    {
        var todayKey = TodayDateKey();
        if (string.Equals(_completedPomodorosDate, todayKey, StringComparison.Ordinal))
        {
            return false;
        }

        _completedPomodorosDate = todayKey;
        CompletedPomodorosToday = 0;
        return true;
    }

    public void CheckDateRollover(bool notifySync = true)
    {
        var memoryRolled = EnsureCurrentDayInMemory();
        var settings = _dataService.Store.FocusSettings;
        if (!memoryRolled && string.Equals(settings.CompletedPomodorosDate, _completedPomodorosDate, StringComparison.Ordinal))
        {
            return;
        }

        CompletedPomodorosToday = 0;
        PersistSessionState(notifySync: notifySync);
        RaiseStateChanged(isControlChange: notifySync);
    }

    private void FlushPendingFocusTime(Guid? taskId, bool notifySync)
    {
        if (!_hasPendingFocusTime) return;
        _hasPendingFocusTime = false;

        var task = _dataService.GetTaskById(taskId);
        if (task is not null)
        {
            task.UpdatedAtUtc = DateTimeOffset.UtcNow;
            _dataService.Save(notify: notifySync);
        }
    }

    private void RecordWorkFocusSecond()
    {
        if (Phase != PomodoroPhase.Work || CurrentFocusTask is not { } task) return;

        task.FocusedSeconds++;
        _hasPendingFocusTime = true;

        if (!task.OvertimeAlerted && task.IsFocusOvertime && task.EstimatedDurationMinutes is int estMins)
        {
            task.OvertimeAlerted = true;
            task.UpdatedAtUtc = DateTimeOffset.UtcNow;
            _hasPendingFocusTime = false;
            _dataService.Save(notify: true);
            TaskOvertimeReached?.Invoke(this, new FocusOvertimeEventArgs(task.Id, task.Title, estMins, task.FocusedSeconds));
        }
    }

    public void PersistSessionState(bool immediate = false, bool notifySync = false)
    {
        EnsureCurrentDayInMemory();
        if (immediate)
        {
            FlushPendingFocusTime(CurrentFocusTaskId, notifySync: false);
        }
        var settings = _dataService.Store.FocusSettings;
        int minSec = Mode == TimerMode.CustomPlan ? 5 : 60;
        int totalSeconds = Math.Max(minSec, (int)Math.Round(TotalDuration.TotalSeconds));
        int remainingSeconds = Math.Clamp((int)Math.Round(Remaining.TotalSeconds), 0, totalSeconds);

        settings.ActiveTimerMode = Mode.ToString();
        settings.SelectedTimerPresetId = ActivePresetId;
        settings.SavedPlanSegmentIndex = CurrentSegmentIndex;
        settings.HasSavedPlanSessionStarted = Mode == TimerMode.CustomPlan && HasStartedPlanSession;
        settings.PreferTotalRemainingDisplay = ShowTotalRemaining;
        settings.LastFocusTaskId = CurrentFocusTaskId;
        settings.CompletedPomodorosDate = _completedPomodorosDate;
        settings.CompletedPomodorosToday = CompletedPomodorosToday;
        settings.SavedPhase = Phase.ToString();
        settings.SavedTotalSeconds = totalSeconds;
        settings.SavedRemainingSeconds = remainingSeconds;
        settings.HasSavedSession = true;

        _dataService.Save(notify: false, immediate: immediate);
        if (notifySync)
        {
            _dataService.NotifyLocalMutation();
        }
    }

    public void SetFocusTask(Guid? taskId)
    {
        if (taskId != CurrentFocusTaskId)
        {
            FlushPendingFocusTime(CurrentFocusTaskId, notifySync: true);
        }
        CurrentFocusTaskId = taskId;
        _dataService.Store.FocusSettings.FocusConfigUpdatedAtUtc = DateTimeOffset.UtcNow;
        PersistSessionState();
        RaiseStateChanged(isControlChange: true);
    }

    public void ConfigureDurations(int workMinutes, int shortBreakMinutes, int longBreakMinutes)
    {
        var settings = _dataService.Store.FocusSettings;
        settings.WorkMinutes = Math.Clamp(workMinutes, 1, 240);
        settings.ShortBreakMinutes = Math.Clamp(shortBreakMinutes, 1, 60);
        settings.LongBreakMinutes = Math.Clamp(longBreakMinutes, 1, 90);
        settings.FocusConfigUpdatedAtUtc = DateTimeOffset.UtcNow;

        if (!IsRunning)
        {
            ApplyPhaseDuration(Phase);
            PersistSessionState();
            RaiseControlStateChanged();
        }
        else
        {
            PersistSessionState();
            RaiseStateChanged(isControlChange: true);
        }
    }

    public void SetPhase(PomodoroPhase phase)
    {
        if (IsForcedFullscreenLocked || Mode != TimerMode.Pomodoro || phase == Phase) return;
        FlushPendingFocusTime(CurrentFocusTaskId, notifySync: true);
        IsPendingBreakEndPrompt = false;
        StopInternal();
        Phase = phase;
        ApplyPhaseDuration(phase);
        PersistSessionState();
        RaiseControlStateChanged();
    }

    public void SetCustomMinutesForCurrentPhase(int minutes)
    {
        if (IsForcedFullscreenLocked || Mode != TimerMode.Pomodoro) return;
        FlushPendingFocusTime(CurrentFocusTaskId, notifySync: true);
        var clamped = Math.Clamp(minutes, 1, 240);
        StopInternal();
        TotalDuration = TimeSpan.FromMinutes(clamped);
        Remaining = TotalDuration;

        if (Phase == PomodoroPhase.Work)
        {
            _dataService.Store.FocusSettings.WorkMinutes = clamped;
            _dataService.Store.FocusSettings.FocusConfigUpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        PersistSessionState();
        RaiseStateChanged(isControlChange: true);
    }

    public void ToggleCountdownDisplayMode()
    {
        ShowTotalRemaining = !ShowTotalRemaining;
        PersistSessionState();
        RaiseStateChanged();
    }

    public void SetTimerMode(TimerMode mode)
    {
        if (IsForcedFullscreenLocked || Mode == mode) return;
        FlushPendingFocusTime(CurrentFocusTaskId, notifySync: true);
        IsPendingBreakEndPrompt = false;
        StopInternal();
        HasStartedPlanSession = false;
        _activePresetOverride = null;
        _planRecords.Clear();
        _currentSegmentElapsedSeconds = 0;
        _segmentWarningFired = false;

        Mode = mode;
        if (mode == TimerMode.CustomPlan)
        {
            ActivePresetId ??= _dataService.Store.TimerPresets.OrderBy(p => p.SortOrder).FirstOrDefault()?.Id;
            LoadPlanSegment(0, raiseState: false);
        }
        else
        {
            ApplyPhaseDuration(Phase);
        }

        PersistSessionState();
        RaiseStateChanged(isControlChange: true);
    }

    public void SelectPreset(Guid presetId)
    {
        if (IsForcedFullscreenLocked) return;
        var preset = _dataService.GetTimerPresetById(presetId);
        if (preset is null || preset.Segments.Count == 0) return;

        FlushPendingFocusTime(CurrentFocusTaskId, notifySync: true);
        IsPendingBreakEndPrompt = false;
        StopInternal();
        HasStartedPlanSession = false;
        _activePresetOverride = null;
        Mode = TimerMode.CustomPlan;
        ActivePresetId = preset.Id;
        _planRecords.Clear();
        _currentSegmentElapsedSeconds = 0;
        _segmentWarningFired = false;
        LoadPlanSegment(0, raiseState: false);
        PersistSessionState();
        RaiseStateChanged(isControlChange: true);
    }

    public void SeekPlanInitialProgress(int segmentIndex, double progress01, bool persist = false)
    {
        if (!CanAdjustPlanInitialProgress) return;
        var segments = ActivePreset!.Segments;
        int idx = Math.Clamp(segmentIndex, 0, segments.Count - 1);
        int segSec = Math.Max(5, segments[idx].DurationSeconds);
        double clamped = Math.Clamp(progress01, 0.0, 1.0);
        int elapsedSec = clamped <= 0.015
            ? 0
            : Math.Clamp((int)Math.Round(segSec * clamped), 0, Math.Max(0, segSec - 1));

        CurrentSegmentIndex = idx;
        TotalDuration = TimeSpan.FromSeconds(segSec);
        Remaining = TimeSpan.FromSeconds(segSec - elapsedSec);
        _currentSegmentElapsedSeconds = 0;
        _segmentWarningFired = false;
        _planRecords.Clear();

        if (persist)
        {
            PersistSessionState();
        }
        RaiseStateChanged(isControlChange: persist);
    }

    public void PreviousSegment()
    {
        if (Mode != TimerMode.CustomPlan || !CanGoPreviousSegment) return;
        var segments = ActivePreset?.Segments;
        if (segments is null || segments.Count == 0) return;

        bool wasRunning = IsRunning;
        IsPendingBreakEndPrompt = false;
        CurrentSegmentIndex = Math.Max(0, CurrentSegmentIndex - 1);
        if (_planRecords.Count > CurrentSegmentIndex)
        {
            _planRecords.RemoveRange(CurrentSegmentIndex, _planRecords.Count - CurrentSegmentIndex);
        }

        LoadPlanSegment(CurrentSegmentIndex, raiseState: false);
        if (wasRunning)
        {
            PhaseEndAtUtc = DateTimeOffset.UtcNow + Remaining;
        }
        else
        {
            PhaseEndAtUtc = null;
        }

        if (IsCurrentSegmentBreak && IsForcedFullscreenLocked)
        {
            IsForcedFullscreenLocked = false;
            ForcedFullscreenLockChanged?.Invoke(this, false);
        }

        PersistSessionState();
        RaiseStateChanged(isControlChange: true);
    }

    public void NextSegment(bool skippedEarly = true)
    {
        if (Mode != TimerMode.CustomPlan) return;
        var preset = ActivePreset;
        var segments = preset?.Segments;
        if (preset is null || segments is null || segments.Count == 0) return;

        int curIdx = Math.Clamp(CurrentSegmentIndex, 0, segments.Count - 1);
        var finishedSeg = segments[curIdx];
        int plannedSec = Math.Max(5, finishedSeg.DurationSeconds);
        bool didSkipEarly = skippedEarly && Remaining > TimeSpan.Zero;
        int actualSec = didSkipEarly
            ? Math.Max(0, Math.Max(_currentSegmentElapsedSeconds, plannedSec - (int)Math.Round(Remaining.TotalSeconds)))
            : Math.Max(plannedSec, _currentSegmentElapsedSeconds);

        var record = new PlanSegmentRecord(
            finishedSeg.Name,
            finishedSeg.Kind,
            finishedSeg.ColorHex,
            plannedSec,
            actualSec,
            didSkipEarly,
            true);
        if (curIdx < _planRecords.Count)
        {
            _planRecords[curIdx] = record;
        }
        else
        {
            _planRecords.Add(record);
        }

        if (curIdx + 1 < segments.Count)
        {
            bool wasRunning = IsRunning;
            bool wasBreak = finishedSeg.IsBreak;
            LoadPlanSegment(curIdx + 1, raiseState: false);
            var nextSeg = segments[CurrentSegmentIndex];

            if (nextSeg.IsBreak)
            {
                if (IsForcedFullscreenLocked)
                {
                    IsForcedFullscreenLocked = false;
                    ForcedFullscreenLockChanged?.Invoke(this, false);
                }
                if (wasRunning)
                {
                    PhaseEndAtUtc = DateTimeOffset.UtcNow + Remaining;
                }
            }
            else if (wasBreak && !didSkipEarly && LastWorkUsedForcedFullscreen)
            {
                StopInternal();
                IsPendingBreakEndPrompt = true;
                PersistSessionState();
                RaiseStateChanged(isControlChange: true);
                PlanSegmentTransitioned?.Invoke(this, CurrentPlanSubtitle);
                BreakEndedForcedFocusPromptRequested?.Invoke(this, EventArgs.Empty);
                return;
            }
            else if (wasBreak && didSkipEarly && LastWorkUsedForcedFullscreen && !IsForcedFullscreenLocked)
            {
                IsForcedFullscreenLocked = true;
                ForcedFullscreenLockChanged?.Invoke(this, true);
                if (wasRunning)
                {
                    PhaseEndAtUtc = DateTimeOffset.UtcNow + Remaining;
                }
            }
            else if (wasRunning)
            {
                PhaseEndAtUtc = DateTimeOffset.UtcNow + Remaining;
            }

            PersistSessionState();
            RaiseStateChanged(isControlChange: true);
            PlanSegmentTransitioned?.Invoke(this, CurrentPlanSubtitle);
            return;
        }

        // Last segment finished
        var summarySnapshot = _planRecords.ToList();
        _planRecords.Clear();

        if (preset.LoopEnabled && !didSkipEarly)
        {
            bool wasRunning = IsRunning;
            LoadPlanSegment(0, raiseState: false);
            var nextSeg = segments[0];
            if (nextSeg.IsBreak && IsForcedFullscreenLocked)
            {
                IsForcedFullscreenLocked = false;
                ForcedFullscreenLockChanged?.Invoke(this, false);
            }
            if (wasRunning)
            {
                PhaseEndAtUtc = DateTimeOffset.UtcNow + Remaining;
            }
            PersistSessionState();
            RaiseStateChanged(isControlChange: true);
            PlanSegmentTransitioned?.Invoke(this, CurrentPlanSubtitle);
            return;
        }

        StopInternal();
        HasStartedPlanSession = false;
        LastWorkUsedForcedFullscreen = false;
        IsPendingBreakEndPrompt = false;
        if (IsForcedFullscreenLocked)
        {
            IsForcedFullscreenLocked = false;
            ForcedFullscreenLockChanged?.Invoke(this, false);
        }
        LoadPlanSegment(0, raiseState: false);
        PersistSessionState();
        RaiseStateChanged(isControlChange: true);
        PlanCompleted?.Invoke(this, new PlanCompletedEventArgs(preset.Name, summarySnapshot));
    }

    private void LoadPlanSegment(int index, bool raiseState = true)
    {
        var segments = ActivePreset?.Segments;
        if (segments is null || segments.Count == 0)
        {
            CurrentSegmentIndex = 0;
            TotalDuration = TimeSpan.FromMinutes(25);
            Remaining = TotalDuration;
        }
        else
        {
            CurrentSegmentIndex = Math.Clamp(index, 0, segments.Count - 1);
            int sec = Math.Max(5, segments[CurrentSegmentIndex].DurationSeconds);
            TotalDuration = TimeSpan.FromSeconds(sec);
            Remaining = TotalDuration;
        }

        _currentSegmentElapsedSeconds = 0;
        _segmentWarningFired = false;
        if (raiseState)
        {
            RaiseStateChanged();
        }
    }

    public void Start(bool? enableForcedFullscreenOverride = null)
    {
        IsPendingBreakEndPrompt = false;
        if (Remaining <= TimeSpan.Zero)
        {
            if (Mode == TimerMode.CustomPlan)
            {
                LoadPlanSegment(CurrentSegmentIndex, raiseState: false);
            }
            else
            {
                ApplyPhaseDuration(Phase);
            }
        }

        bool isWorkOrFocus = Mode == TimerMode.CustomPlan ? !IsCurrentSegmentBreak : Phase == PomodoroPhase.Work;
        var useForcedFullscreen = enableForcedFullscreenOverride
            ?? (isWorkOrFocus && _dataService.Store.FocusSettings.EnableForcedFullscreen);
        if (isWorkOrFocus)
        {
            LastWorkUsedForcedFullscreen = useForcedFullscreen || IsForcedFullscreenLocked;
        }
        if (Mode == TimerMode.CustomPlan)
        {
            HasStartedPlanSession = true;
        }
        IsRunning = true;
        PhaseEndAtUtc = DateTimeOffset.UtcNow + Remaining;
        _ticksSinceLastCheckpoint = 0;
        _timer.Start();

        if (useForcedFullscreen && !IsForcedFullscreenLocked)
        {
            IsForcedFullscreenLocked = true;
            ForcedFullscreenLockChanged?.Invoke(this, true);
        }

        PersistSessionState();
        RaiseStateChanged(isControlChange: true);
    }

    public void ConfirmBreakEndForcedFocus()
    {
        IsPendingBreakEndPrompt = false;
        if (Mode == TimerMode.Pomodoro && Phase != PomodoroPhase.Work)
        {
            Phase = PomodoroPhase.Work;
            ApplyPhaseDuration(PomodoroPhase.Work);
        }
        Start(enableForcedFullscreenOverride: true);
    }

    public void CancelBreakEndForcedFocus()
    {
        IsPendingBreakEndPrompt = false;
        LastWorkUsedForcedFullscreen = false;
        PersistSessionState();
        RaiseStateChanged(isControlChange: true);
    }

    public void Pause()
    {
        if (!IsRunning) return;
        IsRunning = false;
        PhaseEndAtUtc = null;
        _timer.Stop();
        FlushPendingFocusTime(CurrentFocusTaskId, notifySync: true);
        PersistSessionState();
        RaiseStateChanged(isControlChange: true);
    }

    public void ToggleStartPause()
    {
        if (IsRunning) Pause();
        else Start();
    }

    public void Reset()
    {
        if (IsForcedFullscreenLocked) return;
        FlushPendingFocusTime(CurrentFocusTaskId, notifySync: true);
        IsPendingBreakEndPrompt = false;
        StopInternal();
        HasStartedPlanSession = false;
        if (Mode == TimerMode.CustomPlan)
        {
            _planRecords.Clear();
            LoadPlanSegment(0, raiseState: false);
            RaiseStateChanged(isControlChange: true);
        }
        else
        {
            ApplyPhaseDuration(Phase);
            RaiseControlStateChanged();
        }
        PersistSessionState();
    }

    public void UnlockForcedFullscreen()
    {
        if (!IsForcedFullscreenLocked) return;
        IsForcedFullscreenLocked = false;
        ForcedFullscreenLockChanged?.Invoke(this, false);
        RaiseStateChanged(isControlChange: true);
    }

    public void RefreshFromSyncedSettings()
    {
        EnsureCurrentDayInMemory();
        var settings = _dataService.Store.FocusSettings;
        if (string.Equals(settings.CompletedPomodorosDate, _completedPomodorosDate, StringComparison.Ordinal))
        {
            CompletedPomodorosToday = Math.Max(0, settings.CompletedPomodorosToday);
        }
        else
        {
            CompletedPomodorosToday = 0;
        }
        if (settings.LastFocusTaskId.HasValue && _dataService.GetTaskById(settings.LastFocusTaskId.Value) is not null)
        {
            CurrentFocusTaskId = settings.LastFocusTaskId;
        }
        else if (CurrentFocusTaskId.HasValue && _dataService.GetTaskById(CurrentFocusTaskId.Value) is null)
        {
            CurrentFocusTaskId = null;
        }

        if (!IsRunning && Math.Abs(Remaining.TotalSeconds - TotalDuration.TotalSeconds) < 1)
        {
            if (Mode == TimerMode.CustomPlan)
            {
                if (ActivePresetId.HasValue && _dataService.GetTimerPresetById(ActivePresetId) is null)
                {
                    ActivePresetId = _dataService.Store.TimerPresets.OrderBy(p => p.SortOrder).FirstOrDefault()?.Id;
                    CurrentSegmentIndex = 0;
                }
                LoadPlanSegment(CurrentSegmentIndex, raiseState: false);
            }
            else
            {
                TotalDuration = TimeSpan.FromMinutes(GetConfiguredMinutes(Phase));
                Remaining = TotalDuration;
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplyRemoteTimerState(TimerStatePayload remote)
    {
        if (IsForcedFullscreenLocked) return;

        IsRemoteUpdateInProgress = true;
        try
        {
            Mode = Enum.TryParse<TimerMode>(remote.TimerMode, ignoreCase: true, out var parsedMode)
                ? parsedMode
                : TimerMode.Pomodoro;

            if (Mode == TimerMode.CustomPlan)
            {
                ActivePresetId = remote.ActivePresetId;
                _activePresetOverride = remote.ActivePresetSnapshot;
                var segCount = ActivePreset?.Segments?.Count ?? 0;
                CurrentSegmentIndex = segCount > 0 ? Math.Clamp(remote.CurrentSegmentIndex, 0, segCount - 1) : 0;
                _currentSegmentElapsedSeconds = 0;
                _segmentWarningFired = false;
            }
            else
            {
                _activePresetOverride = null;
            }

            if (Enum.TryParse<PomodoroPhase>(remote.Phase, ignoreCase: true, out var parsedPhase))
            {
                Phase = parsedPhase;
            }

            int minSec = Mode == TimerMode.CustomPlan ? 5 : 60;
            int totalSec = Math.Max(minSec, remote.TotalSeconds);
            TotalDuration = TimeSpan.FromSeconds(totalSec);

            if (remote.IsRunning && remote.PhaseEndAtUtc.HasValue)
            {
                var rem = remote.PhaseEndAtUtc.Value - DateTimeOffset.UtcNow;
                if (rem <= TimeSpan.Zero)
                {
                    Remaining = TimeSpan.FromSeconds(1);
                }
                else if (rem > TotalDuration)
                {
                    Remaining = TotalDuration;
                }
                else
                {
                    Remaining = TimeSpan.FromSeconds(Math.Ceiling(rem.TotalSeconds));
                }

                PhaseEndAtUtc = DateTimeOffset.UtcNow + Remaining;
                if (Mode == TimerMode.CustomPlan)
        {
            HasStartedPlanSession = true;
        }
        IsRunning = true;
                _ticksSinceLastCheckpoint = 0;
                _timer.Start();
            }
            else
            {
                StopInternal();
                Remaining = TimeSpan.FromSeconds(Math.Clamp(remote.RemainingSeconds, 0, totalSec));
            }

            HasStartedPlanSession = Mode == TimerMode.CustomPlan &&
                (IsRunning || CurrentSegmentIndex > 0 || Remaining < TotalDuration);

            if (remote.CurrentFocusTaskId.HasValue && _dataService.GetTaskById(remote.CurrentFocusTaskId.Value) is not null)
            {
                CurrentFocusTaskId = remote.CurrentFocusTaskId;
            }
            else if (!remote.CurrentFocusTaskId.HasValue)
            {
                CurrentFocusTaskId = null;
            }

            EnsureCurrentDayInMemory();
            if (string.Equals(remote.CompletedPomodorosDate, _completedPomodorosDate, StringComparison.Ordinal))
            {
                CompletedPomodorosToday = Math.Max(CompletedPomodorosToday, remote.CompletedPomodorosToday);
            }

            PersistSessionState();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsRemoteUpdateInProgress = false;
        }
    }

    private void StopInternal()
    {
        IsRunning = false;
        PhaseEndAtUtc = null;
        _ticksSinceLastCheckpoint = 0;
        _timer.Stop();
    }

    private void ApplyPhaseDuration(PomodoroPhase phase)
    {
        var mins = GetConfiguredMinutes(phase);
        TotalDuration = TimeSpan.FromMinutes(mins);
        Remaining = TotalDuration;
        RaiseStateChanged();
    }

    private PomodoroPhase GetNextPhase(PomodoroPhase completedPhase) =>
        completedPhase == PomodoroPhase.Work
            ? (CompletedPomodorosToday > 0 && CompletedPomodorosToday % PomodorosBeforeLongBreak == 0
                ? PomodoroPhase.LongBreak
                : PomodoroPhase.ShortBreak)
            : PomodoroPhase.Work;

    private void OnTimerTick(DispatcherQueueTimer sender, object args)
    {
        if (!IsRunning) return;

        if (Mode == TimerMode.CustomPlan)
        {
            _currentSegmentElapsedSeconds++;
            Remaining -= TimeSpan.FromSeconds(1);

            if (Remaining <= TimeSpan.Zero)
            {
                NextSegment(skippedEarly: false);
                return;
            }

            if (!_segmentWarningFired &&
                ActivePreset is { WarningBeforeEndSeconds: > 0 } preset &&
                CurrentSegment is { } curSeg &&
                Math.Max(5, curSeg.DurationSeconds) > preset.WarningBeforeEndSeconds &&
                Remaining.TotalSeconds <= preset.WarningBeforeEndSeconds)
            {
                _segmentWarningFired = true;
                SegmentWarningReached?.Invoke(this, $"{curSeg.Name} 仅剩 {UiFriendlySeconds((int)Math.Round(Remaining.TotalSeconds))}");
            }

            if (++_ticksSinceLastCheckpoint >= 30)
            {
                _ticksSinceLastCheckpoint = 0;
                PersistSessionState();
            }

            RaiseStateChanged();
            return;
        }

        if (Phase == PomodoroPhase.Work)
        {
            RecordWorkFocusSecond();
        }

        Remaining -= TimeSpan.FromSeconds(1);
        if (Remaining <= TimeSpan.Zero)
        {
            IsRunning = false;
            _ticksSinceLastCheckpoint = 0;
            _timer.Stop();

            CheckDateRollover();

            var finishedPhase = Phase;
            LastCompletedPhase = finishedPhase;
            if (finishedPhase == PomodoroPhase.Work)
            {
                FlushPendingFocusTime(CurrentFocusTaskId, notifySync: true);
                CompletedPomodorosToday++;
            }

            if (IsForcedFullscreenLocked)
            {
                IsForcedFullscreenLocked = false;
                ForcedFullscreenLockChanged?.Invoke(this, false);
            }

            Phase = GetNextPhase(finishedPhase);
            ApplyPhaseDuration(Phase);
            if (Phase == PomodoroPhase.Work)
            {
                if (LastWorkUsedForcedFullscreen)
                {
                    IsRunning = false;
                    PhaseEndAtUtc = null;
                    IsPendingBreakEndPrompt = true;
                    PersistSessionState();
                    RaiseStateChanged(isControlChange: true);
                    PhaseCompleted?.Invoke(this, EventArgs.Empty);
                    BreakEndedForcedFocusPromptRequested?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    Start(enableForcedFullscreenOverride: false);
                    PhaseCompleted?.Invoke(this, EventArgs.Empty);
                }
            }
            else
            {
                if (Mode == TimerMode.CustomPlan)
        {
            HasStartedPlanSession = true;
        }
        IsRunning = true;
                PhaseEndAtUtc = DateTimeOffset.UtcNow + Remaining;
                _timer.Start();
                PersistSessionState(notifySync: finishedPhase == PomodoroPhase.Work);
                RaiseStateChanged(isControlChange: true);
                PhaseCompleted?.Invoke(this, EventArgs.Empty);
            }
            return;
        }

        if (!string.Equals(_completedPomodorosDate, TodayDateKey(), StringComparison.Ordinal))
        {
            CheckDateRollover();
        }

        if (++_ticksSinceLastCheckpoint >= 30)
        {
            _ticksSinceLastCheckpoint = 0;
            PersistSessionState();
        }

        RaiseStateChanged();
    }

    private static string UiFriendlySeconds(int seconds)
    {
        if (seconds < 60) return $"{seconds} 秒";
        int mins = seconds / 60;
        int rem = seconds % 60;
        return rem == 0 ? $"{mins} 分钟" : $"{mins} 分 {rem} 秒";
    }

    private void RaiseStateChanged(bool isControlChange = false)
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
        if (isControlChange)
        {
            RaiseControlStateChanged();
        }
    }

    private void RaiseControlStateChanged()
    {
        if (!IsRemoteUpdateInProgress)
        {
            ControlStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
