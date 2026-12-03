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

    public MainWindow? MainWindow { get; private set; }
    private MiniTimerWindow? _miniTimerWindow;
    private DispatcherQueue? _uiDispatcher;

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
        DataService.TaskCompleted += (_, _) => SoundService.PlayTaskCompleted();
        SecurityAuthService = new SecurityAuthService(DataService);
        FocusTimerService = new FocusTimerService(DataService, _uiDispatcher);
        TrayIconService = new TrayIconService();

        WireTrayEvents();
        FocusTimerService.StateChanged += OnFocusTimerStateChanged;

        MainWindow = new MainWindow();
        MainWindow.Activate();
        TrayIconService.Show(BuildTrayTooltip());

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
        TrayIconService.MenuStateProvider = () => (FocusTimerService.IsRunning, IsMiniTimerVisible);
        TrayIconService.RestoreRequested += (_, _) => _uiDispatcher?.TryEnqueue(RestoreFromTray);
        TrayIconService.TogglePauseRequested += (_, _) => _uiDispatcher?.TryEnqueue(() =>
        {
            if (FocusTimerService.IsForcedFullscreenLocked)
            {
                RestoreFromTray();
                return;
            }

            FocusTimerService.ToggleStartPause();
        });
        TrayIconService.ToggleTopMostRequested += (_, _) => _uiDispatcher?.TryEnqueue(ToggleMiniTimerWindow);
        TrayIconService.ExitRequested += (_, _) => _uiDispatcher?.TryEnqueue(ExitApplication);
    }

    private void OnFocusTimerStateChanged(object? sender, EventArgs e)
    {
        if (TrayIconService.IsVisible)
        {
            TrayIconService.UpdateTooltip(BuildTrayTooltip());
        }
    }

    private string BuildTrayTooltip()
    {
        if (!FocusTimerService.IsRunning)
        {
            return "NanoNeuro WorkBench";
        }

        var taskTitle = FocusTimerService.CurrentFocusTask?.Title ?? "未指定任务";
        return $"{FocusTimerService.FormattedRemaining} (专注中) {taskTitle}";
    }

    public void SyncMiniTimerTheme()
    {
        _miniTimerWindow?.ApplyTheme(DataService.Store.AppTheme);
    }

    public void SyncMiniTimerFont()
    {
        _miniTimerWindow?.ApplyFont(DataService.Store.CustomFontFamily);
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
                    DataService.Store.FocusSettings.AlwaysOnTopMini = false;
                    DataService.Save();
                };
            }
            _miniTimerWindow.Activate();
            DataService.Store.FocusSettings.AlwaysOnTopMini = true;
            DataService.Save();
        }
        else if (_miniTimerWindow is not null)
        {
            _miniTimerWindow.Close();
            _miniTimerWindow = null;
            DataService.Store.FocusSettings.AlwaysOnTopMini = false;
            DataService.Save();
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

        _miniTimerWindow?.Close();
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
