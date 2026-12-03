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

        CurrentFocusTaskId = _dataService.Store.FocusSettings.LastFocusTaskId;
        var initialMinutes = Math.Clamp(_dataService.Store.FocusSettings.WorkMinutes, 1, 240);
        TotalDuration = TimeSpan.FromMinutes(initialMinutes);
        Remaining = TotalDuration;

        _timer = _dispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += OnTimerTick;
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

    public void SetFocusTask(Guid? taskId)
    {
        CurrentFocusTaskId = taskId;
        _dataService.Store.FocusSettings.LastFocusTaskId = taskId;
        _dataService.Save();
        RaiseStateChanged();
    }

    public void ConfigureDurations(int workMinutes, int shortBreakMinutes, int longBreakMinutes)
    {
        var settings = _dataService.Store.FocusSettings;
        settings.WorkMinutes = Math.Clamp(workMinutes, 1, 240);
        settings.ShortBreakMinutes = Math.Clamp(shortBreakMinutes, 1, 60);
        settings.LongBreakMinutes = Math.Clamp(longBreakMinutes, 1, 90);
        _dataService.Save();

        if (!IsRunning)
        {
            ApplyPhaseDuration(Phase);
        }
        else
        {
            RaiseStateChanged();
        }
    }

    public void SetPhase(PomodoroPhase phase)
    {
        if (IsForcedFullscreenLocked || phase == Phase) return;
        StopInternal();
        Phase = phase;
        ApplyPhaseDuration(phase);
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
            _dataService.Save();
        }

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
        _timer.Start();

        if (useForcedFullscreen && !IsForcedFullscreenLocked)
        {
            IsForcedFullscreenLocked = true;
            ForcedFullscreenLockChanged?.Invoke(this, true);
        }

        RaiseStateChanged();
    }

    public void Pause()
    {
        if (!IsRunning) return;
        IsRunning = false;
        _timer.Stop();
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
        _timer.Stop();
    }

    private void ApplyPhaseDuration(PomodoroPhase phase)
    {
        var s = _dataService.Store.FocusSettings;
        var mins = phase switch
        {
            PomodoroPhase.Work => Math.Clamp(s.WorkMinutes, 1, 240),
            PomodoroPhase.ShortBreak => Math.Clamp(s.ShortBreakMinutes, 1, 60),
            PomodoroPhase.LongBreak => Math.Clamp(s.LongBreakMinutes, 1, 90),
            _ => 25
        };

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
            _timer.Stop();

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
                RaiseStateChanged();
            }
            PhaseCompleted?.Invoke(this, EventArgs.Empty);
            return;
        }

        RaiseStateChanged();
    }

    private void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
