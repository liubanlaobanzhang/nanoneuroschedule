using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;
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
        try
        {
            // Phase segmented buttons
            PhaseWorkButton.Style = Ui.S(timer.Phase == PomodoroPhase.Work ? "ChipAccentButtonStyle" : "ChipButtonStyle");
            PhaseShortBreakButton.Style = Ui.S(timer.Phase == PomodoroPhase.ShortBreak ? "ChipAccentButtonStyle" : "ChipButtonStyle");
            PhaseLongBreakButton.Style = Ui.S(timer.Phase == PomodoroPhase.LongBreak ? "ChipAccentButtonStyle" : "ChipButtonStyle");

            bool canChangePhase = !timer.IsForcedFullscreenLocked;
            PhaseWorkButton.IsEnabled = canChangePhase;
            PhaseShortBreakButton.IsEnabled = canChangePhase;
            PhaseLongBreakButton.IsEnabled = canChangePhase;

            PhaseStatusText.Text = timer.Phase switch
            {
                PomodoroPhase.Work => "专注",
                PomodoroPhase.ShortBreak => "短休息",
                PomodoroPhase.LongBreak => "长休息",
                _ => "专注"
            };

            TimerProgressRing.Style = Ui.S(timer.Phase == PomodoroPhase.Work
                ? "FocusProgressRingStyle"
                : "BreakProgressRingStyle");
            TimerProgressRing.Value = timer.ProgressPercent;

            CountdownText.Text = timer.FormattedRemaining;
            TimerStateText.Text = timer.IsRunning
                ? (timer.Phase == PomodoroPhase.Work ? "专注中" : "休息中")
                : (timer.Remaining < timer.TotalDuration && timer.Remaining > TimeSpan.Zero ? "已暂停" : "准备开始");

            StartPauseIcon.Glyph = timer.IsRunning ? "\uE769" : "\uE768";
            ToolTipService.SetToolTip(StartPauseButton, timer.IsRunning ? "暂停" : "开始专注");

            // Today pomodoro dots (max 8)
            int doneCount = timer.CompletedPomodorosToday;
            CompletedCountText.Text = $"今日 {doneCount} 个番茄";
            PomodoroDotsPanel.Children.Clear();
            int totalDots = Math.Max(4, Math.Min(8, Math.Max(doneCount, 4)));
            int filledDots = Math.Min(doneCount, totalDots);
            for (int i = 0; i < totalDots; i++)
            {
                PomodoroDotsPanel.Children.Add(new Border
                {
                    Style = Ui.S(i < filledDots ? "PomodoroDotFilledStyle" : "PomodoroDotEmptyStyle")
                });
            }

            // Duration presets highlighting
            int activeMins = (int)Math.Round(timer.TotalDuration.TotalMinutes);
            Preset15Button.Style = Ui.S(activeMins == 15 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
            Preset25Button.Style = Ui.S(activeMins == 25 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
            Preset45Button.Style = Ui.S(activeMins == 45 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
            Preset60Button.Style = Ui.S(activeMins == 60 ? "ChipAccentButtonStyle" : "ChipButtonStyle");

            WorkMinutesBox.Value = settings.WorkMinutes;
            ShortBreakMinutesBox.Value = settings.ShortBreakMinutes;
            LongBreakMinutesBox.Value = settings.LongBreakMinutes;

            TopMostMiniToggle.IsOn = App.CurrentApp.IsMiniTimerVisible;
            ForcedFullscreenToggle.IsOn = settings.EnableForcedFullscreen;

            // Focus task combo with folder color dot
            var selectableTasks = data.Store.Tasks
                .OrderBy(t => t.IsCompleted)
                .ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue)
                .ToList();

            FocusTaskCombo.Items.Clear();
            ComboBoxItem? selectedComboItem = null;
            foreach (var t in selectableTasks)
            {
                var folder = data.GetFolderById(t.FolderId);
                var itemRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                itemRow.Children.Add(Ui.Dot(Ui.FolderColor(folder), 8));
                itemRow.Children.Add(new TextBlock
                {
                    Text = t.IsCompleted ? $"{t.Title}（已完成）" : t.Title,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                });
                var comboItem = new ComboBoxItem { Content = itemRow, Tag = t.Id };
                FocusTaskCombo.Items.Add(comboItem);
                if (t.Id == timer.CurrentFocusTaskId)
                {
                    selectedComboItem = comboItem;
                }
            }
            FocusTaskCombo.SelectedItem = selectedComboItem;

            var currentTask = timer.CurrentFocusTask;
            if (currentTask is not null)
            {
                FocusTaskEmptyPanel.Visibility = Visibility.Collapsed;
                FocusTaskDetailPanel.Visibility = Visibility.Visible;

                var folder = data.GetFolderById(currentTask.FolderId);
                FocusTaskTitleText.Text = currentTask.Title;
                FocusTaskFolderDot.Background = new SolidColorBrush(Ui.FolderColor(folder));
                FocusTaskFolderText.Text = folder?.Name ?? "未分类";

                if (currentTask.Deadline.HasValue)
                {
                    var urgency = Ui.DeadlineUrgency(currentTask);
                    FocusTaskDdlText.Text = $"· 截止 {Ui.RelativeDateTimeText(currentTask.Deadline.Value)}";
                    FocusTaskDdlText.Style = Ui.S(urgency switch
                    {
                        "overdue" => "MetaDangerTextStyle",
                        "soon" => "MetaWarningTextStyle",
                        "done" => "MetaSuccessTextStyle",
                        _ => "MetaTextStyle"
                    });
                    FocusTaskDdlText.Visibility = Visibility.Visible;
                }
                else
                {
                    FocusTaskDdlText.Visibility = Visibility.Collapsed;
                }

                FocusTaskNotesText.Text = currentTask.Notes;
                FocusTaskNotesText.Visibility = string.IsNullOrWhiteSpace(currentTask.Notes)
                    ? Visibility.Collapsed
                    : Visibility.Visible;

                CompleteFocusTaskButton.IsEnabled = !currentTask.IsCompleted;
            }
            else
            {
                FocusTaskEmptyPanel.Visibility = Visibility.Visible;
                FocusTaskDetailPanel.Visibility = Visibility.Collapsed;
            }

            var passkeyStatus = auth.HasRegisteredPasskey ? "Passkey 已注册" : "Passkey 未注册";
            var pinStatus = settings.IsDefaultPin ? "默认密码 123456（建议修改）" : "自定义 6 位密码";
            AuthStatusSummaryText.Text = $"{passkeyStatus} · {pinStatus}";
            AuthStatusSummaryText.Style = Ui.S(settings.IsDefaultPin ? "MetaWarningTextStyle" : "MetaTextStyle");
        }
        finally
        {
            _suppressUiEvents = false;
        }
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
        CustomDurationFlyout.Hide();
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
        Guid? selectedId = FocusTaskCombo.SelectedItem is ComboBoxItem item && item.Tag is Guid id
            ? id
            : null;
        App.CurrentApp.FocusTimerService.SetFocusTask(selectedId);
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
