using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Services;

namespace NanoNeuroSchedule.Views;

public sealed partial class FocusPage : Page
{
    private bool _suppressUiEvents;
    private bool _pendingTaskComboRefresh;

    private PomodoroPhase? _lastRenderedPhase;
    private int _lastRenderedPomodoroCount = -1;
    private int _lastRenderedActiveMins = -1;
    private bool? _lastRenderedIsRunning;
    private bool? _lastRenderedLocked;
    private Guid? _lastRenderedTaskId;
    private string? _lastRenderedTaskSignature;

    public FocusPage()
    {
        InitializeComponent();

        Loaded += (_, _) =>
        {
            App.CurrentApp.FocusTimerService.StateChanged += OnTimerStateChanged;
            App.CurrentApp.DataService.DataChanged += OnDataChanged;
            if (App.CurrentApp.MainWindow is not null)
            {
                App.CurrentApp.MainWindow.CurrentDateChanged += OnCurrentDateChanged;
            }
            _pendingTaskComboRefresh = false;
            _lastRenderedPhase = null;
            _lastRenderedPomodoroCount = -1;
            _lastRenderedActiveMins = -1;
            _lastRenderedIsRunning = null;
            _lastRenderedLocked = null;
            _lastRenderedTaskId = null;
            _lastRenderedTaskSignature = null;
            RebuildFocusTaskCombo();
            RefreshUi();
            FontHelper.ApplyCurrentFontTo(this);
        };
        Unloaded += (_, _) =>
        {
            App.CurrentApp.FocusTimerService.StateChanged -= OnTimerStateChanged;
            App.CurrentApp.DataService.DataChanged -= OnDataChanged;
            if (App.CurrentApp.MainWindow is not null)
            {
                App.CurrentApp.MainWindow.CurrentDateChanged -= OnCurrentDateChanged;
            }
        };
    }

    private void OnTimerStateChanged(object? sender, EventArgs e) => RefreshUi();

    private void OnDataChanged(object? sender, EventArgs e)
    {
        RebuildFocusTaskCombo();
        RefreshUi();
    }

    private void OnCurrentDateChanged(object? sender, DateOnly today)
    {
        RebuildFocusTaskCombo();
        RefreshUi();
    }

    private void RebuildFocusTaskCombo()
    {
        if (FocusTaskCombo.IsDropDownOpen)
        {
            _pendingTaskComboRefresh = true;
            return;
        }

        _pendingTaskComboRefresh = false;
        var timer = App.CurrentApp.FocusTimerService;
        var data = App.CurrentApp.DataService;
        var selectableTasks = data.Store.Tasks
            .OrderBy(t => t.IsCompleted)
            .ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue)
            .ToList();

        _suppressUiEvents = true;
        try
        {
            FocusTaskCombo.Items.Clear();
            ComboBoxItem? selectedComboItem = null;
            foreach (var t in selectableTasks)
            {
                var folder = data.GetFolderById(t.FolderId);
                var itemRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                if (folder is not null)
                {
                    itemRow.Children.Add(Ui.Dot(Ui.FolderColor(folder), 8));
                }
                itemRow.Children.Add(new TextBlock
                {
                    Text = t.Title,
                    Style = Ui.S(t.IsCompleted ? "TaskTitleDoneStyle" : "TaskTitleStyle"),
                    VerticalAlignment = VerticalAlignment.Center
                });
                if (t.Deadline.HasValue)
                {
                    var urgency = Ui.DeadlineUrgency(t);
                    itemRow.Children.Add(new TextBlock
                    {
                        Text = $"{Ui.RelativeDateTimeText(t.Deadline.Value)}",
                        Style = Ui.S(urgency switch
                        {
                            "overdue" => "MetaDangerTextStyle",
                            "soon" => "MetaWarningTextStyle",
                            "done" => "MetaSuccessTextStyle",
                            _ => "MetaTextStyle"
                        }),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                var comboItem = new ComboBoxItem { Content = itemRow, Tag = t.Id };
                FocusTaskCombo.Items.Add(comboItem);
                if (t.Id == timer.CurrentFocusTaskId)
                {
                    selectedComboItem = comboItem;
                }
            }
            FocusTaskCombo.SelectedItem = selectedComboItem;
            FontHelper.ApplyCurrentFontTo(FocusTaskCombo);
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void SyncFocusTaskSelection(Guid? currentTaskId)
    {
        if (FocusTaskCombo.IsDropDownOpen) return;

        Guid? currentSelectedId = FocusTaskCombo.SelectedItem is ComboBoxItem currentItem && currentItem.Tag is Guid id
            ? id
            : null;
        if (currentSelectedId == currentTaskId) return;

        ComboBoxItem? target = null;
        if (currentTaskId.HasValue)
        {
            foreach (var item in FocusTaskCombo.Items)
            {
                if (item is ComboBoxItem comboItem && comboItem.Tag is Guid tagId && tagId == currentTaskId.Value)
                {
                    target = comboItem;
                    break;
                }
            }
        }
        FocusTaskCombo.SelectedItem = target;
    }

    private void RefreshUi()
    {
        var timer = App.CurrentApp.FocusTimerService;
        var data = App.CurrentApp.DataService;
        var settings = data.Store.FocusSettings;

        _suppressUiEvents = true;
        try
        {
            if (_lastRenderedPhase != timer.Phase)
            {
                PhaseWorkButton.Style = Ui.S(timer.Phase == PomodoroPhase.Work ? "ChipAccentButtonStyle" : "ChipButtonStyle");
                PhaseShortBreakButton.Style = Ui.S(timer.Phase == PomodoroPhase.ShortBreak ? "ChipAccentButtonStyle" : "ChipButtonStyle");
                PhaseLongBreakButton.Style = Ui.S(timer.Phase == PomodoroPhase.LongBreak ? "ChipAccentButtonStyle" : "ChipButtonStyle");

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
                _lastRenderedPhase = timer.Phase;
            }

            bool canChangePhase = !timer.IsForcedFullscreenLocked;
            if (_lastRenderedLocked != timer.IsForcedFullscreenLocked)
            {
                PhaseWorkButton.IsEnabled = canChangePhase;
                PhaseShortBreakButton.IsEnabled = canChangePhase;
                PhaseLongBreakButton.IsEnabled = canChangePhase;
                _lastRenderedLocked = timer.IsForcedFullscreenLocked;
            }

            TimerProgressRing.Value = timer.ProgressPercent;
            CountdownText.Text = timer.FormattedRemaining;
            TimerStateText.Text = timer.IsRunning
                ? (timer.Phase == PomodoroPhase.Work ? "专注中" : "休息中")
                : (timer.Remaining < timer.TotalDuration && timer.Remaining > TimeSpan.Zero ? "已暂停" : "就绪");

            if (_lastRenderedIsRunning != timer.IsRunning)
            {
                StartPauseIcon.Glyph = timer.IsRunning ? "\uE769" : "\uE768";
                ToolTipService.SetToolTip(StartPauseButton, timer.IsRunning ? "暂停" : "开始");
                _lastRenderedIsRunning = timer.IsRunning;
            }

            int doneCount = timer.CompletedPomodorosToday;
            if (_lastRenderedPomodoroCount != doneCount)
            {
                _lastRenderedPomodoroCount = doneCount;
                CompletedCountText.Text = $"今日 {doneCount}";
                ToolTipService.SetToolTip(CompletedCountText, $"今日已完成 {doneCount} 个番茄");

                PomodoroDotsPanel.Children.Clear();
                int totalDots = Math.Max(4, Math.Min(8, doneCount));
                int filledDots = Math.Min(doneCount, totalDots);
                for (int i = 0; i < totalDots; i++)
                {
                    PomodoroDotsPanel.Children.Add(new Border
                    {
                        Style = Ui.S(i < filledDots ? "PomodoroDotFilledStyle" : "PomodoroDotEmptyStyle")
                    });
                }
            }

            int activeMins = (int)Math.Round(timer.TotalDuration.TotalMinutes);
            if (_lastRenderedActiveMins != activeMins)
            {
                _lastRenderedActiveMins = activeMins;
                Preset15Button.Style = Ui.S(activeMins == 15 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
                Preset25Button.Style = Ui.S(activeMins == 25 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
                Preset45Button.Style = Ui.S(activeMins == 45 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
                Preset60Button.Style = Ui.S(activeMins == 60 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
            }

            if (double.IsNaN(WorkMinutesBox.Value) || (int)WorkMinutesBox.Value != settings.WorkMinutes)
                WorkMinutesBox.Value = settings.WorkMinutes;
            if (double.IsNaN(ShortBreakMinutesBox.Value) || (int)ShortBreakMinutesBox.Value != settings.ShortBreakMinutes)
                ShortBreakMinutesBox.Value = settings.ShortBreakMinutes;
            if (double.IsNaN(LongBreakMinutesBox.Value) || (int)LongBreakMinutesBox.Value != settings.LongBreakMinutes)
                LongBreakMinutesBox.Value = settings.LongBreakMinutes;

            TopMostMiniToggle.IsOn = App.CurrentApp.IsMiniTimerVisible;
            ForcedFullscreenToggle.IsOn = settings.EnableForcedFullscreen;

            SyncFocusTaskSelection(timer.CurrentFocusTaskId);

            var currentTask = timer.CurrentFocusTask;
            string taskSig = currentTask is null
                ? string.Empty
                : $"{currentTask.Id}|{currentTask.Title}|{currentTask.FolderId}|{currentTask.Deadline?.UtcTicks}|{currentTask.IsCompleted}|{currentTask.Notes}";

            if (_lastRenderedTaskId != timer.CurrentFocusTaskId || !string.Equals(_lastRenderedTaskSignature, taskSig, StringComparison.Ordinal))
            {
                _lastRenderedTaskId = timer.CurrentFocusTaskId;
                _lastRenderedTaskSignature = taskSig;

                if (currentTask is not null)
                {
                    FocusTaskDetailPanel.Visibility = Visibility.Visible;

                    var folder = data.GetFolderById(currentTask.FolderId);
                    FocusTaskTitleText.Text = currentTask.Title;
                    if (folder is not null)
                    {
                        FocusTaskFolderDot.Background = Ui.Brush(Ui.FolderColor(folder));
                        FocusTaskFolderDot.Visibility = Visibility.Visible;
                        FocusTaskFolderText.Text = folder.Name;
                        FocusTaskFolderText.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        FocusTaskFolderDot.Visibility = Visibility.Collapsed;
                        FocusTaskFolderText.Visibility = Visibility.Collapsed;
                    }

                    if (currentTask.Deadline.HasValue)
                    {
                        var urgency = Ui.DeadlineUrgency(currentTask);
                        var rem = Ui.RemainingDescription(currentTask);
                        FocusTaskDdlText.Text = string.IsNullOrEmpty(rem)
                            ? Ui.RelativeDateTimeText(currentTask.Deadline.Value)
                            : $"{Ui.RelativeDateTimeText(currentTask.Deadline.Value)} · {rem}";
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
                    FocusTaskDetailPanel.Visibility = Visibility.Collapsed;
                }
            }

            if (settings.IsDefaultPin)
            {
                AuthStatusSummaryText.Text = "默认密码 123456";
                AuthStatusSummaryText.Visibility = Visibility.Visible;
            }
            else
            {
                AuthStatusSummaryText.Visibility = Visibility.Collapsed;
            }
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void FocusTaskCardBorder_Tapped(object sender, TappedRoutedEventArgs e)
    {
        var id = App.CurrentApp.FocusTimerService.CurrentFocusTaskId;
        if (id.HasValue)
        {
            App.CurrentApp.MainWindow?.OpenTaskDetail(id.Value);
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
        if (selectedId == App.CurrentApp.FocusTimerService.CurrentFocusTaskId) return;
        App.CurrentApp.FocusTimerService.SetFocusTask(selectedId);
    }

    private void FocusTaskCombo_DropDownClosed(object sender, object e)
    {
        if (!_pendingTaskComboRefresh) return;
        RebuildFocusTaskCombo();
        RefreshUi();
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
