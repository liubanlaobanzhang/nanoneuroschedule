using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NanoNeuroSchedule.Models;
using NanoNeuroSchedule.Services;

namespace NanoNeuroSchedule.Views;

public sealed partial class FocusPage : Page
{
    private bool _suppressUiEvents;

    public FocusPage()
    {
        InitializeComponent();

        Loaded += (_, _) =>
        {
            App.CurrentApp.FocusTimerService.StateChanged += OnStateChanged;
            App.CurrentApp.DataService.DataChanged += OnStateChanged;
            RefreshUi();
        };
        Unloaded += (_, _) =>
        {
            App.CurrentApp.FocusTimerService.StateChanged -= OnStateChanged;
            App.CurrentApp.DataService.DataChanged -= OnStateChanged;
        };
    }

    private void OnStateChanged(object? sender, EventArgs e) => RefreshUi();

    private void RefreshUi()
    {
        var timer = App.CurrentApp.FocusTimerService;
        var data = App.CurrentApp.DataService;
        var auth = App.CurrentApp.SecurityAuthService;
        var settings = data.Store.FocusSettings;

        _suppressUiEvents = true;

        PhaseStatusText.Text = timer.Phase switch
        {
            PomodoroPhase.Work => "当前阶段：专注",
            PomodoroPhase.ShortBreak => "当前阶段：短休息",
            PomodoroPhase.LongBreak => "当前阶段：长休息",
            _ => "当前阶段：专注"
        };

        CountdownText.Text = timer.FormattedRemaining;
        TimerProgressBar.Value = timer.ProgressPercent;
        CompletedCountText.Text = $"今日已完成番茄数：{timer.CompletedPomodorosToday}";
        StartPauseButton.Content = timer.IsRunning ? "暂停" : "开始专注";

        WorkMinutesBox.Value = settings.WorkMinutes;
        ShortBreakMinutesBox.Value = settings.ShortBreakMinutes;
        LongBreakMinutesBox.Value = settings.LongBreakMinutes;

        TopMostMiniToggle.IsOn = App.CurrentApp.IsMiniTimerVisible;
        ForcedFullscreenToggle.IsOn = settings.EnableForcedFullscreen;

        // Task list for focus selection
        var selectableTasks = data.Store.Tasks
            .OrderBy(t => t.IsCompleted)
            .ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue)
            .ToList();
        FocusTaskCombo.ItemsSource = selectableTasks;
        FocusTaskCombo.SelectedItem = selectableTasks.FirstOrDefault(t => t.Id == timer.CurrentFocusTaskId);

        var currentTask = timer.CurrentFocusTask;
        if (currentTask is not null)
        {
            var folder = data.GetFolderName(currentTask.FolderId);
            var ddl = currentTask.Deadline.HasValue ? currentTask.Deadline.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "无 DDL";
            FocusTaskTitleText.Text = currentTask.Title;
            FocusTaskMetaText.Text = $"文件夹：{folder}  |  DDL：{ddl}  |  状态：{(currentTask.IsCompleted ? "已完成" : "进行中")}";
            FocusTaskNotesText.Text = string.IsNullOrWhiteSpace(currentTask.Notes) ? "" : $"备注：{currentTask.Notes}";
            CompleteFocusTaskButton.IsEnabled = !currentTask.IsCompleted;
        }
        else
        {
            FocusTaskTitleText.Text = "未选择专注项目";
            FocusTaskMetaText.Text = "请在上方下拉框或项目清单中指定。";
            FocusTaskNotesText.Text = string.Empty;
            CompleteFocusTaskButton.IsEnabled = false;
        }

        var passkeyStatus = auth.HasRegisteredPasskey ? "Passkey 已注册" : "Passkey 未注册";
        var pinStatus = settings.IsDefaultPin ? "6 位密码（默认 123456，建议修改）" : "6 位自定义密码已配置";
        AuthStatusSummaryText.Text = $"解锁方式：{passkeyStatus} + {pinStatus}。锁定后仅支持通过验证解除。";

        _suppressUiEvents = false;
    }

    private void PhaseWorkButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.SetPhase(PomodoroPhase.Work);

    private void PhaseShortBreakButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.SetPhase(PomodoroPhase.ShortBreak);

    private void PhaseLongBreakButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.SetPhase(PomodoroPhase.LongBreak);

    private void StartPauseButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.ToggleStartPause();

    private void ResetButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.Reset();

    private void MinimizeToTrayButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.MinimizeToTray();

    private void ApplyDurationsButton_Click(object sender, RoutedEventArgs e)
    {
        int work = double.IsNaN(WorkMinutesBox.Value) ? 25 : (int)WorkMinutesBox.Value;
        int shortBreak = double.IsNaN(ShortBreakMinutesBox.Value) ? 5 : (int)ShortBreakMinutesBox.Value;
        int longBreak = double.IsNaN(LongBreakMinutesBox.Value) ? 15 : (int)LongBreakMinutesBox.Value;
        App.CurrentApp.FocusTimerService.ConfigureDurations(work, shortBreak, longBreak);
    }

    private void QuickPresetButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag as string, out var mins))
        {
            App.CurrentApp.FocusTimerService.SetCustomMinutesForCurrentPhase(mins);
        }
    }

    private void FocusTaskCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        var selected = FocusTaskCombo.SelectedItem as TaskItem;
        App.CurrentApp.FocusTimerService.SetFocusTask(selected?.Id);
    }

    private void CompleteFocusTaskButton_Click(object sender, RoutedEventArgs e)
    {
        var task = App.CurrentApp.FocusTimerService.CurrentFocusTask;
        if (task is null) return;
        App.CurrentApp.DataService.ToggleTaskCompleted(task.Id, forceValue: true);
    }

    private void ClearFocusTaskButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.SetFocusTask(null);

    private void TopMostMiniToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        App.CurrentApp.SetMiniTimerVisible(TopMostMiniToggle.IsOn);
    }

    private void ForcedFullscreenToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        App.CurrentApp.DataService.Store.FocusSettings.EnableForcedFullscreen = ForcedFullscreenToggle.IsOn;
        App.CurrentApp.DataService.Save();
    }

    private void StartForcedFullscreenNowButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.Start(enableForcedFullscreenOverride: true);

    private void OpenSecuritySettingsButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.MainWindow?.NavigateToTag("settings");
}
