using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using NanoNeuroSchedule.Helpers;

namespace NanoNeuroSchedule.Views;

public sealed partial class MiniTimerWindow : Window
{
    public MiniTimerWindow()
    {
        InitializeComponent();

        var appWindow = WindowHelper.GetAppWindow(this);
        appWindow.Resize(new Windows.Graphics.SizeInt32(310, 150));
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = false;
        }

        App.CurrentApp.FocusTimerService.StateChanged += OnTimerStateChanged;
        Closed += (_, _) => App.CurrentApp.FocusTimerService.StateChanged -= OnTimerStateChanged;
        RefreshUi();
    }

    private void OnTimerStateChanged(object? sender, EventArgs e) => RefreshUi();

    private void RefreshUi()
    {
        var timer = App.CurrentApp.FocusTimerService;
        MiniTimeText.Text = timer.FormattedRemaining;
        MiniPhaseText.Text = timer.Phase switch
        {
            Services.PomodoroPhase.Work => timer.IsRunning ? "🍅 专注中" : "🍅 专注 (已暂停)",
            Services.PomodoroPhase.ShortBreak => "☕ 短休息",
            Services.PomodoroPhase.LongBreak => "🌿 长休息",
            _ => "🍅 番茄钟"
        };
        MiniTaskTitleText.Text = timer.CurrentFocusTask?.Title ?? "未指定专注项目";
        MiniStartPauseButton.Content = timer.IsRunning ? "暂停" : "开始";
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
