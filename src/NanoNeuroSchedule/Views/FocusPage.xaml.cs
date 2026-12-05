using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Services;

namespace NanoNeuroSchedule.Views;

public sealed partial class FocusPage : Page
{
    private bool _suppressUiEvents;

    private PomodoroPhase? _lastRenderedPhase;
    private int _lastRenderedPomodoroCount = -1;
    private int _lastRenderedActiveMins = -1;
    private bool? _lastRenderedIsRunning;
    private bool? _lastRenderedLocked;
    private Guid? _lastRenderedTaskId;
    private string? _lastRenderedTaskSignature;
    private Storyboard? _phasePillStoryboard;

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
            _lastRenderedPhase = null;
            _lastRenderedPomodoroCount = -1;
            _lastRenderedActiveMins = -1;
            _lastRenderedIsRunning = null;
            _lastRenderedLocked = null;
            _lastRenderedTaskId = null;
            _lastRenderedTaskSignature = null;
            SelectFocusTaskBorder.BackgroundTransition = MotionHelper.CreateBrushTransition(120);
            MotionHelper.AttachPressFeedback(SelectFocusTaskBorder, 0.99f);
            FocusTaskCardBorder.BackgroundTransition = MotionHelper.CreateBrushTransition(120);
            MotionHelper.AttachPressFeedback(FocusTaskCardBorder, 0.99f);
            MotionHelper.AttachButtonPressFeedbackToTree(this);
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

    private void OnDataChanged(object? sender, EventArgs e) => RefreshUi();

    private void OnCurrentDateChanged(object? sender, DateOnly today) => RefreshUi();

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
                bool hadPrevPhase = _lastRenderedPhase.HasValue;
                PhaseWorkButton.Style = Ui.S(timer.Phase == PomodoroPhase.Work ? "PhaseSegmentActiveButtonStyle" : "PhaseSegmentButtonStyle");
                PhaseShortBreakButton.Style = Ui.S(timer.Phase == PomodoroPhase.ShortBreak ? "PhaseSegmentActiveButtonStyle" : "PhaseSegmentButtonStyle");
                PhaseLongBreakButton.Style = Ui.S(timer.Phase == PomodoroPhase.LongBreak ? "PhaseSegmentActiveButtonStyle" : "PhaseSegmentButtonStyle");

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
                UpdatePhaseSelectionPill(animate: hadPrevPhase);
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
                bool hadPrevRunning = _lastRenderedIsRunning.HasValue;
                StartPauseIcon.Glyph = timer.IsRunning ? "\uE769" : "\uE768";
                ToolTipService.SetToolTip(StartPauseButton, timer.IsRunning ? "暂停" : "开始");
                _lastRenderedIsRunning = timer.IsRunning;
                if (hadPrevRunning)
                {
                    MotionHelper.PlayPopIn(StartPauseIcon, overshoot: 1.2f, durationMs: 190);
                }
            }

            int doneCount = timer.CompletedPomodorosToday;
            if (_lastRenderedPomodoroCount != doneCount)
            {
                int prevCount = _lastRenderedPomodoroCount;
                _lastRenderedPomodoroCount = doneCount;
                CompletedCountText.Text = $"今日 {doneCount}";
                ToolTipService.SetToolTip(CompletedCountText, $"今日已完成 {doneCount} 个番茄");

                PomodoroDotsPanel.Children.Clear();
                int totalDots = Math.Max(4, Math.Min(8, doneCount));
                int filledDots = Math.Min(doneCount, totalDots);
                Border? newlyFilledDot = null;
                for (int i = 0; i < totalDots; i++)
                {
                    var dot = new Border
                    {
                        Style = Ui.S(i < filledDots ? "PomodoroDotFilledStyle" : "PomodoroDotEmptyStyle")
                    };
                    if (prevCount >= 0 && doneCount > prevCount && i == filledDots - 1)
                    {
                        newlyFilledDot = dot;
                    }
                    PomodoroDotsPanel.Children.Add(dot);
                }
                if (newlyFilledDot is not null)
                {
                    MotionHelper.PlayPopIn(newlyFilledDot, overshoot: 1.3f, durationMs: 280);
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

            var currentTask = timer.CurrentFocusTask;
            string taskSig = currentTask is null
                ? string.Empty
                : $"{currentTask.Id}|{currentTask.Title}|{currentTask.FolderId}|{currentTask.Deadline?.UtcTicks}|{currentTask.IsCompleted}|{currentTask.Notes}";

            if (currentTask is null)
            {
                var today = DateOnly.FromDateTime(DateTime.Now);
                int todayPending = data.Store.Tasks.Count(t => !t.IsCompleted && t.IsAssignedToDate(today));
                SelectFocusTaskHintText.Text = todayPending > 0
                    ? $"今日 {todayPending} 项待办"
                    : "点击搜索并绑定";
            }

            if (_lastRenderedTaskId != timer.CurrentFocusTaskId || !string.Equals(_lastRenderedTaskSignature, taskSig, StringComparison.Ordinal))
            {
                _lastRenderedTaskId = timer.CurrentFocusTaskId;
                _lastRenderedTaskSignature = taskSig;

                if (currentTask is not null)
                {
                    SelectFocusTaskButton.Visibility = Visibility.Collapsed;
                    SwitchFocusTaskButton.Visibility = Visibility.Visible;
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
                    SwitchFocusTaskButton.Visibility = Visibility.Collapsed;
                    SelectFocusTaskButton.Visibility = Visibility.Visible;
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

    private void PhaseSwitcherHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdatePhaseSelectionPill(animate: false);
    }

    private void UpdatePhaseSelectionPill(bool animate)
    {
        var activeBtn = App.CurrentApp.FocusTimerService.Phase switch
        {
            PomodoroPhase.ShortBreak => PhaseShortBreakButton,
            PomodoroPhase.LongBreak => PhaseLongBreakButton,
            _ => PhaseWorkButton
        };

        if (PhaseSwitcherHost.ActualWidth <= 0 || activeBtn.ActualWidth <= 0)
        {
            DispatcherQueue.TryEnqueue(() => UpdatePhaseSelectionPill(animate: false));
            return;
        }

        var pt = activeBtn.TransformToVisual(PhaseSwitcherHost).TransformPoint(new Windows.Foundation.Point(0, 0));
        double targetX = pt.X;
        double targetW = activeBtn.ActualWidth;
        bool wasCollapsed = PhaseSelectionPill.Visibility != Visibility.Visible;
        PhaseSelectionPill.Visibility = Visibility.Visible;

        if (!animate || wasCollapsed || !Ui.AnimationsEnabled)
        {
            _phasePillStoryboard?.Stop();
            PhasePillTransform.X = targetX;
            PhaseSelectionPill.Width = targetW;
            return;
        }

        double fromX = PhasePillTransform.X;
        double fromW = double.IsNaN(PhaseSelectionPill.Width) || PhaseSelectionPill.Width <= 0
            ? targetW
            : PhaseSelectionPill.Width;

        _phasePillStoryboard?.Stop();

        var slide = new DoubleAnimation
        {
            From = fromX,
            To = targetX,
            Duration = TimeSpan.FromMilliseconds(220),
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 }
        };
        Storyboard.SetTarget(slide, PhasePillTransform);
        Storyboard.SetTargetProperty(slide, "X");

        var resize = new DoubleAnimation
        {
            From = fromW,
            To = targetW,
            Duration = TimeSpan.FromMilliseconds(220),
            EnableDependentAnimation = true,
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 }
        };
        Storyboard.SetTarget(resize, PhaseSelectionPill);
        Storyboard.SetTargetProperty(resize, "Width");

        var sb = new Storyboard();
        sb.Children.Add(slide);
        sb.Children.Add(resize);
        _phasePillStoryboard = sb;
        sb.Begin();
    }

    private void FocusTaskCardBorder_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        FocusTaskCardBorder.Style = Ui.S("TaskRowHoverStyle");
    }

    private void FocusTaskCardBorder_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        FocusTaskCardBorder.Style = Ui.S("TaskRowStyle");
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

    private void OpenTaskPicker_Click(object sender, RoutedEventArgs e)
    {
        FocusTaskPicker.Prepare(App.CurrentApp.FocusTimerService.CurrentFocusTaskId);
        FocusTaskPickerFlyout.ShowAt(sender as FrameworkElement ?? FocusTaskCard);
    }

    private void FocusTaskPickerFlyout_Opened(object? sender, object e)
    {
        FocusTaskPicker.FocusSearchBox();
    }

    private void FocusTaskPicker_TaskSelected(object? sender, Guid? taskId)
    {
        FocusTaskPickerFlyout.Hide();
        App.CurrentApp.FocusTimerService.SetFocusTask(taskId);
    }

    private void FocusTaskPicker_CloseRequested(object? sender, EventArgs e)
    {
        FocusTaskPickerFlyout.Hide();
    }

    private void SelectFocusTaskBorder_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        SelectFocusTaskBorder.Style = Ui.S("TaskRowHoverStyle");
    }

    private void SelectFocusTaskBorder_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        SelectFocusTaskBorder.Style = Ui.S("TaskRowStyle");
    }

    private void CompleteFocusTaskButton_Click(object sender, RoutedEventArgs e)
    {
        var task = App.CurrentApp.FocusTimerService.CurrentFocusTask;
        if (task is null) return;
        App.CurrentApp.DataService.ToggleTaskCompleted(task.Id, forceValue: true);
        App.CurrentApp.FocusTimerService.SetFocusTask(null);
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
