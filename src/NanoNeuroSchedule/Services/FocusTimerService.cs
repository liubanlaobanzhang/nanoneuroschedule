using Microsoft.UI.Dispatching;
using NanoNeuroSchedule.Models;

namespace NanoNeuroSchedule.Services;

public enum PomodoroPhase
{
    Work,
    ShortBreak,
    LongBreak
}

public sealed class FocusTimerService
{
    public const int PomodorosBeforeLongBreak = 4;

    private readonly DataService _dataService;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly DispatcherQueueTimer _timer;
    private int _ticksSinceLastCheckpoint;

    public PomodoroPhase Phase { get; private set; } = PomodoroPhase.Work;
    public PomodoroPhase LastCompletedPhase { get; private set; } = PomodoroPhase.Work;
    public TimeSpan TotalDuration { get; private set; }
    public TimeSpan Remaining { get; private set; }
    public bool IsRunning { get; private set; }
    public bool IsForcedFullscreenLocked { get; private set; }
    public Guid? CurrentFocusTaskId { get; private set; }
    public int CompletedPomodorosToday { get; private set; }

    public event EventHandler? StateChanged;
    public event EventHandler? PhaseCompleted;
    public event EventHandler<bool>? ForcedFullscreenLockChanged;

    public FocusTimerService(DataService dataService, DispatcherQueue dispatcherQueue)
    {
        _dataService = dataService;
        _dispatcherQueue = dispatcherQueue;

        var settings = _dataService.Store.FocusSettings;
        var todayKey = TodayDateKey();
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

        Phase = Enum.TryParse<PomodoroPhase>(settings.SavedPhase, ignoreCase: true, out var savedPhase)
            ? savedPhase
            : PomodoroPhase.Work;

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

    public string FormattedRemaining =>
        Remaining.TotalHours >= 1
            ? Remaining.ToString(@"hh\:mm\:ss")
            : Remaining.ToString(@"mm\:ss");

    public double ProgressPercent =>
        TotalDuration.TotalSeconds <= 0
            ? 0
            : Math.Clamp((1.0 - (Remaining.TotalSeconds / TotalDuration.TotalSeconds)) * 100.0, 0, 100);

    public void CheckDateRollover()
    {
        var todayKey = TodayDateKey();
        var settings = _dataService.Store.FocusSettings;
        if (string.Equals(settings.CompletedPomodorosDate, todayKey, StringComparison.Ordinal))
        {
            return;
        }

        CompletedPomodorosToday = 0;
        PersistSessionState();
        RaiseStateChanged();
    }

    public void PersistSessionState(bool immediate = false)
    {
        var settings = _dataService.Store.FocusSettings;
        int totalSeconds = Math.Max(60, (int)Math.Round(TotalDuration.TotalSeconds));
        int remainingSeconds = Math.Clamp((int)Math.Round(Remaining.TotalSeconds), 0, totalSeconds);

        settings.LastFocusTaskId = CurrentFocusTaskId;
        settings.CompletedPomodorosDate = TodayDateKey();
        settings.CompletedPomodorosToday = CompletedPomodorosToday;
        settings.SavedPhase = Phase.ToString();
        settings.SavedTotalSeconds = totalSeconds;
        settings.SavedRemainingSeconds = remainingSeconds;
        settings.HasSavedSession = true;

        _dataService.Save(notify: false, immediate: immediate);
    }

    public void SetFocusTask(Guid? taskId)
    {
        CurrentFocusTaskId = taskId;
        PersistSessionState();
        RaiseStateChanged();
    }

    public void ConfigureDurations(int workMinutes, int shortBreakMinutes, int longBreakMinutes)
    {
        var settings = _dataService.Store.FocusSettings;
        settings.WorkMinutes = Math.Clamp(workMinutes, 1, 240);
        settings.ShortBreakMinutes = Math.Clamp(shortBreakMinutes, 1, 60);
        settings.LongBreakMinutes = Math.Clamp(longBreakMinutes, 1, 90);

        if (!IsRunning)
        {
            ApplyPhaseDuration(Phase);
            PersistSessionState();
        }
        else
        {
            PersistSessionState();
            RaiseStateChanged();
        }
    }

    public void SetPhase(PomodoroPhase phase)
    {
        if (IsForcedFullscreenLocked || phase == Phase) return;
        StopInternal();
        Phase = phase;
        ApplyPhaseDuration(phase);
        PersistSessionState();
    }

    public void SetCustomMinutesForCurrentPhase(int minutes)
    {
        if (IsForcedFullscreenLocked) return;
        var clamped = Math.Clamp(minutes, 1, 240);
        StopInternal();
        TotalDuration = TimeSpan.FromMinutes(clamped);
        Remaining = TotalDuration;

        if (Phase == PomodoroPhase.Work)
        {
            _dataService.Store.FocusSettings.WorkMinutes = clamped;
        }

        PersistSessionState();
        RaiseStateChanged();
    }

    public void Start(bool? enableForcedFullscreenOverride = null)
    {
        if (Remaining <= TimeSpan.Zero)
        {
            ApplyPhaseDuration(Phase);
        }

        var useForcedFullscreen = enableForcedFullscreenOverride
            ?? (Phase == PomodoroPhase.Work && _dataService.Store.FocusSettings.EnableForcedFullscreen);
        IsRunning = true;
        _ticksSinceLastCheckpoint = 0;
        _timer.Start();

        if (useForcedFullscreen && !IsForcedFullscreenLocked)
        {
            IsForcedFullscreenLocked = true;
            ForcedFullscreenLockChanged?.Invoke(this, true);
        }

        PersistSessionState();
        RaiseStateChanged();
    }

    public void Pause()
    {
        if (!IsRunning) return;
        IsRunning = false;
        _timer.Stop();
        PersistSessionState();
        RaiseStateChanged();
    }

    public void ToggleStartPause()
    {
        if (IsRunning) Pause();
        else Start();
    }

    public void Reset()
    {
        if (IsForcedFullscreenLocked) return;
        StopInternal();
        ApplyPhaseDuration(Phase);
        PersistSessionState();
    }

    public void UnlockForcedFullscreen()
    {
        if (!IsForcedFullscreenLocked) return;
        IsForcedFullscreenLocked = false;
        ForcedFullscreenLockChanged?.Invoke(this, false);
        RaiseStateChanged();
    }

    private void StopInternal()
    {
        IsRunning = false;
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
                Start();
            }
            else
            {
                IsRunning = true;
                _timer.Start();
                PersistSessionState();
                RaiseStateChanged();
            }
            PhaseCompleted?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (++_ticksSinceLastCheckpoint >= 30)
        {
            _ticksSinceLastCheckpoint = 0;
            PersistSessionState();
        }

        RaiseStateChanged();
    }

    private void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
