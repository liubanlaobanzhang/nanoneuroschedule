using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Services;
using NanoNeuroSchedule.Views;

namespace NanoNeuroSchedule;

public partial class App : Application
{
    public static App CurrentApp => (App)Current;

    public DataService DataService { get; private set; } = null!;
    public SoundService SoundService { get; private set; } = null!;
    public SecurityAuthService SecurityAuthService { get; private set; } = null!;
    public FocusTimerService FocusTimerService { get; private set; } = null!;
    public TrayIconService TrayIconService { get; private set; } = null!;
    public WorkCenterSyncService SyncService { get; private set; } = null!;

    public MainWindow? MainWindow { get; private set; }
    private MiniTimerWindow? _miniTimerWindow;
    private TrayMenuWindow? _trayMenuWindow;
    private BreakEndPromptWindow? _breakEndPromptWindow;
    private DispatcherQueue? _uiDispatcher;
    private bool _isExiting;
    private string _lastTrayTooltip = string.Empty;

    private static readonly object PendingUriLock = new();
    private static readonly Queue<string> PendingProtocolUris = new();

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Program.Log($"App.UnhandledException: {e.Message} | {e.Exception}");
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _uiDispatcher = DispatcherQueue.GetForCurrentThread();
        DataService = new DataService();
        SoundService = new SoundService(DataService);
        DataService.TaskCompleted += (_, _) => SoundService.PlayComplete();
        SecurityAuthService = new SecurityAuthService(DataService);
        FocusTimerService = new FocusTimerService(DataService, _uiDispatcher);
        FocusTimerService.PhaseCompleted += (_, _) => SoundService.PlayPhase();
        FocusTimerService.SegmentWarningReached += (_, _) => SoundService.PlayPhase();
        FocusTimerService.PlanSegmentTransitioned += (_, _) => SoundService.PlayPhase();
        FocusTimerService.PlanCompleted += (_, _) => SoundService.PlayPhase();
        FocusTimerService.TaskOvertimeReached += (_, _) => SoundService.PlayPhase();
        TrayIconService = new TrayIconService();
        SyncService = new WorkCenterSyncService(DataService, FocusTimerService, SecurityAuthService, _uiDispatcher);

        WireTrayEvents();
        FocusTimerService.StateChanged += OnFocusTimerStateChanged;
        FocusTimerService.BreakEndedForcedFocusPromptRequested += (_, _) => _uiDispatcher?.TryEnqueue(ShowBreakEndPromptWindow);

        MainWindow = new MainWindow();
        MainWindow.Activate();
        SyncService.RemoteNotification += (_, info) =>
        {
            _uiDispatcher?.TryEnqueue(() =>
            {
                if (info.IsError)
                {
                    SoundService.PlayError();
                }
                MainWindow?.HandleRemoteNotification(info.Title, info.Message, info.IsError);
            });
        };
        SyncService.StartIfEnabled();
        _lastTrayTooltip = BuildTrayTooltip();
        TrayIconService.Show(_lastTrayTooltip);

        if (DataService.Store.FocusSettings.AlwaysOnTopMini)
        {
            SetMiniTimerVisible(true);
        }

        if (!string.IsNullOrWhiteSpace(Program.StartupProtocolUri))
        {
            MainWindow.ExecuteUri(Program.StartupProtocolUri);
        }

        List<string>? queuedUris = null;
        lock (PendingUriLock)
        {
            if (PendingProtocolUris.Count > 0)
            {
                queuedUris = [];
                while (PendingProtocolUris.Count > 0)
                {
                    queuedUris.Add(PendingProtocolUris.Dequeue());
                }
            }
        }

        if (queuedUris is not null)
        {
            foreach (var queuedUri in queuedUris)
            {
                MainWindow.ExecuteUri(queuedUri);
            }
        }
    }

    private void WireTrayEvents()
    {
        TrayIconService.RestoreRequested += (_, _) => _uiDispatcher?.TryEnqueue(RestoreFromTray);
        TrayIconService.ContextMenuRequested += (_, pos) => _uiDispatcher?.TryEnqueue(() => ShowTrayContextMenu(pos.X, pos.Y));
    }

    private void ShowTrayContextMenu(int cursorPhysX, int cursorPhysY)
    {
        if (_isExiting) return;

        if (_trayMenuWindow is null)
        {
            _trayMenuWindow = new TrayMenuWindow();
            _trayMenuWindow.RestoreRequested += (_, _) => RestoreFromTray();
            _trayMenuWindow.ToggleFocusRequested += (_, _) =>
            {
                if (FocusTimerService.IsForcedFullscreenLocked)
                {
                    RestoreFromTray();
                    return;
                }
                FocusTimerService.ToggleStartPause();
            };
            _trayMenuWindow.ToggleMiniRequested += (_, _) => ToggleMiniTimerWindow();
            _trayMenuWindow.ExitRequested += (_, _) => ExitApplication();
            _trayMenuWindow.Closed += (_, _) => _trayMenuWindow = null;
        }

        var timer = FocusTimerService;
        bool isPausedMidSession = !timer.IsRunning &&
                                  timer.Remaining < timer.TotalDuration &&
                                  timer.Remaining > TimeSpan.Zero;
        bool isWorkPhase = !timer.IsCurrentSegmentBreak;
        string phaseLabel = timer.Mode == Models.TimerMode.CustomPlan
            ? timer.CurrentPlanSubtitle
            : timer.Phase switch
            {
                PomodoroPhase.Work => timer.IsRunning ? "专注中" : "已暂停",
                PomodoroPhase.ShortBreak => timer.IsRunning ? "短休息" : "短休息 · 暂停",
                PomodoroPhase.LongBreak => timer.IsRunning ? "长休息" : "长休息 · 暂停",
                _ => "专注"
            };
        string summary = $"{timer.FormattedPrimaryCountdown} · {phaseLabel}";
        string? taskTitle = timer.Mode == Models.TimerMode.CustomPlan
            ? timer.ActivePreset?.Name
            : timer.CurrentFocusTask?.Title;

        _trayMenuWindow.ShowAt(
            cursorPhysX,
            cursorPhysY,
            isFocusing: timer.IsRunning,
            isPausedMidSession: isPausedMidSession,
            isWorkPhase: isWorkPhase,
            statusSummary: summary,
            taskTitle: taskTitle,
            isMiniVisible: IsMiniTimerVisible);
    }

    private void OnFocusTimerStateChanged(object? sender, EventArgs e)
    {
        if (TrayIconService.IsVisible)
        {
            var tip = BuildTrayTooltip();
            if (!string.Equals(tip, _lastTrayTooltip, StringComparison.Ordinal))
            {
                _lastTrayTooltip = tip;
                TrayIconService.UpdateTooltip(tip);
            }
        }
    }

    private string BuildTrayTooltip()
    {
        if (!FocusTimerService.IsRunning)
        {
            return "NanoNeuro WorkBench";
        }

        if (FocusTimerService.Mode == Models.TimerMode.CustomPlan)
        {
            return $"{FocusTimerService.FormattedPrimaryCountdown} ({FocusTimerService.CurrentPlanSubtitle})";
        }
        var taskTitle = FocusTimerService.CurrentFocusTask?.Title ?? "未指定任务";
        return $"{FocusTimerService.FormattedRemaining} (专注中) {taskTitle}";
    }

    public void SyncMiniTimerTheme()
    {
        _miniTimerWindow?.ApplyTheme(DataService.Store.AppTheme);
        _trayMenuWindow?.ApplyTheme(DataService.Store.AppTheme);
        _breakEndPromptWindow?.ApplyTheme(DataService.Store.AppTheme);
    }

    public void SyncMiniTimerFont()
    {
        FontHelper.NotifyFontChanged();
        _miniTimerWindow?.ApplyFont(DataService.Store.CustomFontFamily);
        _trayMenuWindow?.ApplyFont(DataService.Store.CustomFontFamily);
        _breakEndPromptWindow?.ApplyFont(DataService.Store.CustomFontFamily);
    }

    private void ShowBreakEndPromptWindow()
    {
        if (_isExiting) return;
        try { _breakEndPromptWindow?.Close(); } catch { }

        var prompt = new BreakEndPromptWindow(FocusTimerService.CurrentFocusTask?.Title);
        _breakEndPromptWindow = prompt;
        prompt.Cancelled += (_, _) =>
        {
            _uiDispatcher?.TryEnqueue(() =>
            {
                if (ReferenceEquals(_breakEndPromptWindow, prompt))
                {
                    _breakEndPromptWindow = null;
                }
                FocusTimerService.CancelBreakEndForcedFocus();
            });
        };
        prompt.Confirmed += (_, _) =>
        {
            _uiDispatcher?.TryEnqueue(() =>
            {
                if (ReferenceEquals(_breakEndPromptWindow, prompt))
                {
                    _breakEndPromptWindow = null;
                }
                RestoreFromTray();
                FocusTimerService.ConfirmBreakEndForcedFocus();
            });
        };
        prompt.Closed += (_, _) =>
        {
            if (ReferenceEquals(_breakEndPromptWindow, prompt))
            {
                _breakEndPromptWindow = null;
            }
        };
        prompt.Activate();
    }

    public void MinimizeToTray()
    {
        if (MainWindow is null) return;
        TrayIconService.Show(BuildTrayTooltip());
        WindowHelper.HideWindow(MainWindow);
    }

    public void RestoreFromTray()
    {
        if (MainWindow is null) return;
        WindowHelper.ShowAndActivateWindow(MainWindow);
    }

    public bool IsMiniTimerVisible => _miniTimerWindow is not null;

    public void SetMiniTimerVisible(bool visible)
    {
        if (visible)
        {
            if (_miniTimerWindow is null)
            {
                _miniTimerWindow = new MiniTimerWindow();
                _miniTimerWindow.Closed += (_, _) =>
                {
                    _miniTimerWindow = null;
                    if (!_isExiting && DataService.Store.FocusSettings.AlwaysOnTopMini)
                    {
                        DataService.Store.FocusSettings.AlwaysOnTopMini = false;
                        DataService.Save(notify: false);
                    }
                };
            }
            _miniTimerWindow.Activate();
            if (!DataService.Store.FocusSettings.AlwaysOnTopMini)
            {
                DataService.Store.FocusSettings.AlwaysOnTopMini = true;
                DataService.Save(notify: false);
            }
        }
        else if (_miniTimerWindow is not null)
        {
            _miniTimerWindow.Close();
            _miniTimerWindow = null;
            if (DataService.Store.FocusSettings.AlwaysOnTopMini)
            {
                DataService.Store.FocusSettings.AlwaysOnTopMini = false;
                DataService.Save(notify: false);
            }
        }
    }

    public void ToggleMiniTimerWindow() => SetMiniTimerVisible(!IsMiniTimerVisible);

    public void ExitApplication()
    {
        if (FocusTimerService.IsForcedFullscreenLocked)
        {
            RestoreFromTray();
            return;
        }

        _isExiting = true;
        FocusTimerService.PersistSessionState(immediate: true);
        DataService.FlushPendingSaves();

        _trayMenuWindow?.Close();
        _miniTimerWindow?.Close();
        _breakEndPromptWindow?.Close();
        SyncService.Dispose();
        TrayIconService.Dispose();
        SoundService.Dispose();
        MainWindow?.ForceClose();
    }

    public static void HandleIncomingProtocolUri(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return;
        if (Current is not App app || app._uiDispatcher is null || app.MainWindow is null)
        {
            lock (PendingUriLock)
            {
                PendingProtocolUris.Enqueue(uri);
            }
            return;
        }
        app._uiDispatcher.TryEnqueue(() =>
        {
            app.RestoreFromTray();
            app.MainWindow?.ExecuteUri(uri);
        });
    }

    public static void BringMainWindowToFront()
    {
        if (Current is not App app || app._uiDispatcher is null) return;
        app._uiDispatcher.TryEnqueue(app.RestoreFromTray);
    }
}
