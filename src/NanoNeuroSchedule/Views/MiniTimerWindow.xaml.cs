using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Services;

namespace NanoNeuroSchedule.Views;

public sealed partial class MiniTimerWindow : Window
{
    public MiniTimerWindow()
    {
        InitializeComponent();

        SystemBackdrop = new DesktopAcrylicBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(MiniTitleBar);
        WindowHelper.TrySetAppIcon(this);

        var appWindow = WindowHelper.GetAppWindow(this);
        appWindow.Resize(new Windows.Graphics.SizeInt32(320, 132));
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = false;
        }

        MiniRootGrid.Loaded += (_, _) => ApplyTheme(App.CurrentApp.DataService.Store.AppTheme);
        MiniRootGrid.ActualThemeChanged += (_, _) => WindowHelper.ApplyTitleBarColors(this, MiniRootGrid.ActualTheme);

        App.CurrentApp.FocusTimerService.StateChanged += OnTimerStateChanged;
        Closed += (_, _) => App.CurrentApp.FocusTimerService.StateChanged -= OnTimerStateChanged;
        RefreshUi();
    }

    public void ApplyTheme(string theme)
    {
        MiniRootGrid.RequestedTheme = Ui.ParseTheme(theme);
        WindowHelper.ApplyTitleBarColors(this, MiniRootGrid.ActualTheme);
    }

    private void OnTimerStateChanged(object? sender, EventArgs e) => RefreshUi();

    private void RefreshUi()
    {
        var timer = App.CurrentApp.FocusTimerService;
        MiniTimeText.Text = timer.FormattedRemaining;
        MiniProgressRing.Value = timer.ProgressPercent;
        MiniProgressRing.Style = Ui.S(timer.Phase == PomodoroPhase.Work
            ? "FocusProgressRingStyle"
            : "BreakProgressRingStyle");

        MiniPhaseText.Text = timer.Phase switch
        {
            PomodoroPhase.Work => timer.IsRunning ? "专注中" : "已暂停",
            PomodoroPhase.ShortBreak => "短休息",
            PomodoroPhase.LongBreak => "长休息",
            _ => "番茄钟"
        };

        MiniTaskTitleText.Text = timer.CurrentFocusTask?.Title ?? "未指定专注项目";
        MiniStartPauseIcon.Glyph = timer.IsRunning ? "\uE769" : "\uE768";
        ToolTipService.SetToolTip(MiniStartPauseButton, timer.IsRunning ? "暂停" : "开始");
    }

    private void MiniStartPauseButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.FocusTimerService.ToggleStartPause();
    }

    private void MiniRestoreButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.RestoreFromTray();
    }
}
