using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using NanoNeuroSchedule.Controls;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;
using NanoNeuroSchedule.Services;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;

namespace NanoNeuroSchedule.Views;

public sealed partial class FocusPage : Page
{
    private sealed class PillSliderState
    {
        public Storyboard? Storyboard;
        public double LastX;
        public double LastW;
        public bool HasLastPos;
        public bool IsAnimating;
        public bool SuppressLayoutSync;
        public int AnimToken;
    }

    private bool _suppressUiEvents;

    private PomodoroPhase? _lastRenderedPhase;
    private TimerMode? _lastRenderedMode;
    private int _lastRenderedPomodoroCount = -1;
    private int _lastRenderedActiveMins = -1;
    private bool? _lastRenderedIsRunning;
    private bool? _lastRenderedLocked;
    private Guid? _lastRenderedTaskId;
    private string? _lastRenderedTaskSignature;
    private Guid? _lastRenderedPlanPresetId;
    private int? _lastRenderedPlanSegmentIndex;
    private bool? _lastRenderedShowTotalRemaining;
    private string _lastPlanListSig = string.Empty;
    private readonly PillSliderState _modePill = new();
    private readonly PillSliderState _phasePill = new();
    private bool _eventsSubscribed;
    private bool _motionAttached;
    private bool _isConfirmDialogOpen;
    private Storyboard? _pomodoroBreathSb;
    private Storyboard? _planBreathSb;
    private bool _isBreathingActive;
    private bool _recedeApplied;

    public FocusPage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;

        Loaded += (_, _) =>
        {
            if (!_eventsSubscribed)
            {
                _eventsSubscribed = true;
                App.CurrentApp.FocusTimerService.StateChanged += OnTimerStateChanged;
                App.CurrentApp.FocusTimerService.PhaseCompleted += OnFocusCelebrationTriggered;
                App.CurrentApp.FocusTimerService.PlanCompleted += OnFocusPlanCelebrationTriggered;
                App.CurrentApp.DataService.DataChanged += OnDataChanged;
                App.CurrentApp.SyncService.RemoteNotification += OnRemoteNotificationForChip;
                if (App.CurrentApp.MainWindow is not null)
                {
                    App.CurrentApp.MainWindow.CurrentDateChanged += OnCurrentDateChanged;
                }
            }
            if (!_motionAttached)
            {
                _motionAttached = true;
                SelectFocusTaskBorder.BackgroundTransition = MotionHelper.CreateBrushTransition(120);
                FocusTaskCardBorder.BackgroundTransition = MotionHelper.CreateBrushTransition(120);
                MotionHelper.AttachPressFeedback(FocusTaskCardBorder, 0.99f);
                MotionHelper.AttachButtonPressFeedbackToTree(this);
            }
            RefreshUi();
            UpdateModeSelectionPill(animate: false);
            UpdatePhaseSelectionPill(animate: false);
            FontHelper.ApplyCurrentFontTo(this);
        };
        Unloaded += (_, _) =>
        {
            if (_eventsSubscribed)
            {
                _eventsSubscribed = false;
                App.CurrentApp.FocusTimerService.StateChanged -= OnTimerStateChanged;
                App.CurrentApp.FocusTimerService.PhaseCompleted -= OnFocusCelebrationTriggered;
                App.CurrentApp.FocusTimerService.PlanCompleted -= OnFocusPlanCelebrationTriggered;
                App.CurrentApp.DataService.DataChanged -= OnDataChanged;
                App.CurrentApp.SyncService.RemoteNotification -= OnRemoteNotificationForChip;
                if (App.CurrentApp.MainWindow is not null)
                {
                    App.CurrentApp.MainWindow.CurrentDateChanged -= OnCurrentDateChanged;
                }
            }
            StopRingBreathing();
            StopPillState(_modePill);
            StopPillState(_phasePill);
            MotionHelper.StopAnimations(this);
            MotionHelper.StopAnimations(TimerProgressRing);
            MotionHelper.StopAnimations(StartPauseIcon);
            MotionHelper.StopAnimations(PlanStartPauseIcon);
            MotionHelper.StopAnimations(ResetIcon);
            MotionHelper.StopAnimations(PlanResetIcon);
            MotionHelper.StopAnimations(CountdownText);
            MotionHelper.StopAnimations(PhaseStatusText);
            MotionHelper.StopAnimations(PlanCountdownText);
            MotionHelper.StopAnimations(PlanSegmentSubtitleText);
            MotionHelper.StopAnimations(PomodoroStagePanel);
            MotionHelper.StopAnimations(CustomPlanStagePanel);
            MotionHelper.StopAnimations(FocusTaskCard);
            MotionHelper.StopAnimations(PlanManagerCard);
        };
    }

    private void OnTimerStateChanged(object? sender, EventArgs e) => RefreshUi();

    private void OnDataChanged(object? sender, EventArgs e) => RefreshUi();

    private void OnCurrentDateChanged(object? sender, DateOnly today) => RefreshUi();

    private void OnRemoteNotificationForChip(object? sender, (string Title, string Message, bool IsError) info)
    {
        if (info.IsError) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            RemoteControlChip.Visibility = Visibility.Visible;
            MotionHelper.PlayGentleSlideFadeIn(RemoteControlChip, offsetY: -4);
        });
    }

    private void OnFocusCelebrationTriggered(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(() => PlayCelebrationGlow(PomodoroCelebrationGlow));
    }

    private void OnFocusPlanCelebrationTriggered(object? sender, PlanCompletedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() => PlayCelebrationGlow(PlanCelebrationGlow));
    }

    private static void PlayCelebrationGlow(UIElement glow)
    {
        if (!Ui.AnimationsEnabled) return;
        if (glow.RenderTransform is not CompositeTransform ct)
        {
            glow.ScaleTransition = null;
            ct = new CompositeTransform();
            glow.RenderTransform = ct;
            glow.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        }

        ct.ScaleX = 1.0;
        ct.ScaleY = 1.0;
        glow.Opacity = 0.0;

        var sb = new Storyboard();
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(180), Value = 0.75, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        fade.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(900), Value = 0.0, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        Storyboard.SetTarget(fade, glow);
        Storyboard.SetTargetProperty(fade, "Opacity");
        sb.Children.Add(fade);

        foreach (var prop in new[] { "ScaleX", "ScaleY" })
        {
            var scale = new DoubleAnimation
            {
                From = 1.0,
                To = 1.14,
                Duration = TimeSpan.FromMilliseconds(900),
                EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 3.5 }
            };
            Storyboard.SetTarget(scale, glow);
            Storyboard.SetTargetProperty(scale, $"(UIElement.RenderTransform).(CompositeTransform.{prop})");
            sb.Children.Add(scale);
        }
        sb.Begin();
    }

    private void SyncFocusAtmosphere(bool isRunning, bool isPlan)
    {
        // 1. 「专注即退场」: gently recede secondary controls while running, restore on pause
        if (_recedeApplied != isRunning)
        {
            _recedeApplied = isRunning;
            double auxOpacity = isRunning ? 0.35 : 1.0;
            PhaseSwitcherBorder.Opacity = auxOpacity;
            DurationPresetsPanel.Opacity = auxOpacity;
            FocusAidsCard.Opacity = auxOpacity;
            PlanManagerCard.Opacity = isRunning ? 0.45 : 1.0;
        }

        // 2. Breathing ring (ONLY toggled when running state or mode changes, never on 1s tick)
        if (isRunning && Ui.AnimationsEnabled)
        {
            if (!_isBreathingActive)
            {
                _isBreathingActive = true;
                StopRingBreathing(keepFlag: true);
                if (isPlan)
                {
                    _planBreathSb = MotionHelper.StartBreathingRing(PlanRingContainer);
                }
                else
                {
                    _pomodoroBreathSb = MotionHelper.StartBreathingRing(PomodoroRingContainer);
                }
            }
        }
        else if (_isBreathingActive)
        {
            StopRingBreathing();
        }
    }

    private void StopRingBreathing(bool keepFlag = false)
    {
        if (!keepFlag) _isBreathingActive = false;
        MotionHelper.StopBreathingRing(PomodoroRingContainer, _pomodoroBreathSb);
        _pomodoroBreathSb = null;
        MotionHelper.StopBreathingRing(PlanRingContainer, _planBreathSb);
        _planBreathSb = null;
    }

    private void RefreshUi()
    {
        var timer = App.CurrentApp.FocusTimerService;
        var data = App.CurrentApp.DataService;
        var settings = data.Store.FocusSettings;

        _suppressUiEvents = true;
        try
        {
            bool isPlan = timer.Mode == TimerMode.CustomPlan;
            bool modeJustChanged = _lastRenderedMode != timer.Mode;
            if (modeJustChanged)
            {
                bool hadPrevMode = _lastRenderedMode.HasValue;
                var mode = timer.Mode;
                double prevModeX = ModePillTransform.X;
                double prevModeW = ModeSelectionPill.Width;

                ApplyModeSegmentStyles(mode, includeActive: !hadPrevMode || !Ui.AnimationsEnabled);
                _lastRenderedMode = mode;

                PomodoroStagePanel.Visibility = isPlan ? Visibility.Collapsed : Visibility.Visible;
                CustomPlanStagePanel.Visibility = isPlan ? Visibility.Visible : Visibility.Collapsed;
                FocusTaskCard.Visibility = isPlan ? Visibility.Collapsed : Visibility.Visible;
                PlanManagerCard.Visibility = isPlan ? Visibility.Visible : Visibility.Collapsed;

                _modePill.SuppressLayoutSync = true;
                ModeSwitcherHost.UpdateLayout();
                _modePill.SuppressLayoutSync = false;

                UpdateModeSelectionPill(animate: hadPrevMode, mode, prevModeX, prevModeW);

                if (hadPrevMode && IsLoaded)
                {
                    int dir = isPlan ? 1 : -1;
                    MotionHelper.PlaySlideFadeIn(
                        isPlan ? CustomPlanStagePanel : PomodoroStagePanel,
                        offsetX: dir * 16,
                        durationMs: 180,
                        fromOpacity: 0.0);
                    MotionHelper.PlaySlideFadeIn(
                        isPlan ? PlanManagerCard : FocusTaskCard,
                        offsetX: dir * 12,
                        durationMs: 180,
                        fromOpacity: 0.0);
                }

                if (!isPlan)
                {
                    _phasePill.AnimToken++;
                    _phasePill.Storyboard?.Stop();
                    _phasePill.Storyboard = null;
                    _phasePill.IsAnimating = false;
                    _phasePill.SuppressLayoutSync = true;
                    PhaseSwitcherHost.UpdateLayout();
                    _phasePill.SuppressLayoutSync = false;
                    UpdatePhaseSelectionPill(animate: false);
                }
            }

            ModePomodoroButton.IsEnabled = !timer.IsForcedFullscreenLocked;
            ModeCustomPlanButton.IsEnabled = !timer.IsForcedFullscreenLocked;

            if (isPlan)
            {
                var preset = timer.ActivePreset;
                Guid? presetId = preset?.Id;
                bool presetChanged = _lastRenderedPlanPresetId != presetId;
                bool segmentChanged = _lastRenderedPlanSegmentIndex != timer.CurrentSegmentIndex;
                bool showTotalChanged = _lastRenderedShowTotalRemaining != timer.ShowTotalRemaining;

                PlanTitleText.Text = preset?.Name ?? "暂无计时方案";
                PlanCountdownText.Text = timer.FormattedPrimaryCountdown;
                PlanSegmentSubtitleText.Text = timer.CurrentPlanSubtitle;
                FocusPlanRing.UpdateState(
                    preset?.Segments,
                    timer.CurrentSegmentIndex,
                    timer.CurrentSegmentProgress01,
                    timer.IsInSegmentWarningWindow);
                FocusPlanProgressBar.IsScrubEnabled = timer.CanAdjustPlanInitialProgress;
                FocusPlanProgressBar.UpdateState(
                    preset?.Segments,
                    timer.CurrentSegmentIndex,
                    timer.CurrentSegmentProgress01,
                    timer.IsInSegmentWarningWindow,
                    animate: !modeJustChanged && !presetChanged && !FocusPlanProgressBar.IsScrubbing);

                if (!modeJustChanged && !FocusPlanProgressBar.IsScrubbing && IsLoaded)
                {
                    if (presetChanged && _lastRenderedPlanPresetId.HasValue)
                    {
                        MotionHelper.PlaySlideFadeIn(CustomPlanStagePanel, offsetY: 6, durationMs: 160, fromOpacity: 0.35);
                    }
                    else if (segmentChanged && _lastRenderedPlanSegmentIndex.HasValue)
                    {
                        int segCount = preset?.Segments?.Count ?? 1;
                        int prevIdx = _lastRenderedPlanSegmentIndex.Value;
                        int curIdx = timer.CurrentSegmentIndex;
                        int dir = (curIdx == 0 && prevIdx == segCount - 1 && segCount > 1)
                            ? 1
                            : (curIdx > prevIdx ? 1 : -1);
                        MotionHelper.PlaySlideFadeIn(PlanCountdownText, offsetX: dir * 16, durationMs: 160, fromOpacity: 0.2);
                        MotionHelper.PlaySlideFadeIn(PlanSegmentSubtitleText, offsetX: dir * 16, durationMs: 160, fromOpacity: 0.2);
                    }
                    else if (showTotalChanged && _lastRenderedShowTotalRemaining.HasValue)
                    {
                        MotionHelper.PlaySlideFadeIn(PlanCountdownText, offsetY: 6, durationMs: 140, fromOpacity: 0.25);
                        MotionHelper.PlaySlideFadeIn(PlanSegmentSubtitleText, offsetY: 6, durationMs: 140, fromOpacity: 0.25);
                    }
                }

                _lastRenderedPlanPresetId = presetId;
                _lastRenderedPlanSegmentIndex = timer.CurrentSegmentIndex;
                _lastRenderedShowTotalRemaining = timer.ShowTotalRemaining;

                PlanPrevButton.IsEnabled = timer.CanGoPreviousSegment;
                PlanResetButton.IsEnabled = !timer.IsForcedFullscreenLocked;
                PlanNextButton.IsEnabled = timer.CanGoNextSegment;

                if (_lastRenderedIsRunning != timer.IsRunning || modeJustChanged)
                {
                    bool hadPrevRunning = _lastRenderedIsRunning.HasValue;
                    bool runningChanged = _lastRenderedIsRunning != timer.IsRunning;
                    string glyph = timer.IsRunning ? "\uE769" : "\uE768";
                    PlanStartPauseIcon.Glyph = glyph;
                    StartPauseIcon.Glyph = glyph;
                    ToolTipService.SetToolTip(PlanStartPauseButton, timer.IsRunning ? "暂停" : "开始");
                    ToolTipService.SetToolTip(StartPauseButton, timer.IsRunning ? "暂停" : "开始");
                    _lastRenderedIsRunning = timer.IsRunning;
                    if (modeJustChanged) StopRingBreathing();
                    SyncFocusAtmosphere(timer.IsRunning, isPlan: true);
                    if (runningChanged && hadPrevRunning && IsLoaded)
                    {
                        MotionHelper.PlayIconSwap(PlanStartPauseIcon);
                    }
                }

                TopMostMiniToggle.IsOn = App.CurrentApp.IsMiniTimerVisible;
                ForcedFullscreenToggle.IsOn = settings.EnableForcedFullscreen;
                UpdateAuthStatusSummary(settings);
                RefreshPlanPresetList();
                return;
            }

            bool phaseChanged = _lastRenderedPhase != timer.Phase;
            bool hadPrevPhase = _lastRenderedPhase.HasValue;
            if (phaseChanged)
            {
                var phase = timer.Phase;

                // Capture the pill geometry before the style swap + forced layout: those change
                // segment widths and raise SizeChanged, which used to snap the pill onto its new
                // slot and leave the following animation with From == To (no motion at all).
                double previousX = PhasePillTransform.X;
                double previousWidth = PhaseSelectionPill.Width;

                // While the pill travels, keep every segment on the inactive foreground so the
                // incoming label never sits unreadable on the plain background (dark theme uses
                // black text on accent). The active style is applied once the pill has landed.
                ApplyPhaseSegmentStyles(phase, includeActive: !hadPrevPhase || !Ui.AnimationsEnabled);

                PhaseStatusText.Text = phase switch
                {
                    PomodoroPhase.Work => "专注",
                    PomodoroPhase.ShortBreak => "短休息",
                    PomodoroPhase.LongBreak => "长休息",
                    _ => "专注"
                };

                TimerProgressRing.Style = Ui.S(phase == PomodoroPhase.Work
                    ? "FocusProgressRingStyle"
                    : "BreakProgressRingStyle");
                _lastRenderedPhase = phase;

                _phasePill.SuppressLayoutSync = true;
                PhaseSwitcherHost.UpdateLayout();
                _phasePill.SuppressLayoutSync = false;

                UpdatePhaseSelectionPill(animate: hadPrevPhase && !modeJustChanged, phase, previousX, previousWidth);

                if (hadPrevPhase && !modeJustChanged && IsLoaded)
                {
                    MotionHelper.PlaySlideFadeIn(CountdownText, offsetY: 6, durationMs: 140, fromOpacity: 0.25);
                    MotionHelper.PlaySlideFadeIn(PhaseStatusText, offsetY: 5, durationMs: 140, fromOpacity: 0.25);
                }
            }

            bool canChangePhase = !timer.IsForcedFullscreenLocked;
            if (_lastRenderedLocked != timer.IsForcedFullscreenLocked)
            {
                PhaseWorkButton.IsEnabled = canChangePhase;
                PhaseShortBreakButton.IsEnabled = canChangePhase;
                PhaseLongBreakButton.IsEnabled = canChangePhase;
                _lastRenderedLocked = timer.IsForcedFullscreenLocked;
            }

            if ((phaseChanged || Math.Abs(TimerProgressRing.Value - timer.ProgressPercent) > 2.5)
                && IsLoaded
                && hadPrevPhase
                && !modeJustChanged)
            {
                MotionHelper.AnimateProgressRingValue(TimerProgressRing, timer.ProgressPercent, 220);
            }
            else
            {
                MotionHelper.AnimateProgressRingValue(TimerProgressRing, timer.ProgressPercent, 0);
            }
            CountdownText.Text = timer.FormattedRemaining;
            TimerStateText.Text = timer.IsRunning
                ? (timer.Phase == PomodoroPhase.Work ? "专注中" : "休息中")
                : (timer.Remaining < timer.TotalDuration && timer.Remaining > TimeSpan.Zero ? "已暂停" : "就绪");

            if (_lastRenderedIsRunning != timer.IsRunning || modeJustChanged)
            {
                bool hadPrevRunning = _lastRenderedIsRunning.HasValue;
                bool runningChanged = _lastRenderedIsRunning != timer.IsRunning;
                string glyph = timer.IsRunning ? "\uE769" : "\uE768";
                StartPauseIcon.Glyph = glyph;
                PlanStartPauseIcon.Glyph = glyph;
                ToolTipService.SetToolTip(StartPauseButton, timer.IsRunning ? "暂停" : "开始");
                ToolTipService.SetToolTip(PlanStartPauseButton, timer.IsRunning ? "暂停" : "开始");
                _lastRenderedIsRunning = timer.IsRunning;
                if (modeJustChanged) StopRingBreathing();
                SyncFocusAtmosphere(timer.IsRunning, isPlan: false);
                if (runningChanged && hadPrevRunning && IsLoaded)
                {
                    MotionHelper.PlayIconSwap(StartPauseIcon);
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
                    MotionHelper.PlayPopIn(newlyFilledDot, overshoot: 1.22f, durationMs: 260, fromScale: 0.55f);
                }
            }

            int activeMins = (int)Math.Round(timer.TotalDuration.TotalMinutes);
            if (_lastRenderedActiveMins != activeMins)
            {
                bool hadPrevMins = _lastRenderedActiveMins >= 0;
                _lastRenderedActiveMins = activeMins;
                Preset15Button.Style = Ui.S(activeMins == 15 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
                Preset25Button.Style = Ui.S(activeMins == 25 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
                Preset45Button.Style = Ui.S(activeMins == 45 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
                Preset60Button.Style = Ui.S(activeMins == 60 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
                if (hadPrevMins && !phaseChanged && !modeJustChanged && IsLoaded)
                {
                    MotionHelper.PlaySlideFadeIn(CountdownText, offsetY: 5, durationMs: 140, fromOpacity: 0.35);
                }
            }

            if (double.IsNaN(WorkMinutesBox.Value) || (int)WorkMinutesBox.Value != settings.WorkMinutes)
                WorkMinutesBox.Value = settings.WorkMinutes;
            if (double.IsNaN(ShortBreakMinutesBox.Value) || (int)ShortBreakMinutesBox.Value != settings.ShortBreakMinutes)
                ShortBreakMinutesBox.Value = settings.ShortBreakMinutes;
            if (double.IsNaN(LongBreakMinutesBox.Value) || (int)LongBreakMinutesBox.Value != settings.LongBreakMinutes)
                LongBreakMinutesBox.Value = settings.LongBreakMinutes;

            TopMostMiniToggle.IsOn = App.CurrentApp.IsMiniTimerVisible;
            ForcedFullscreenToggle.IsOn = settings.EnableForcedFullscreen;
            UpdateAuthStatusSummary(settings);

            var currentTask = timer.CurrentFocusTask;
            string taskSig = currentTask is null
                ? string.Empty
                : $"{currentTask.Id}|{currentTask.Title}|{currentTask.FolderId}|{currentTask.Deadline?.UtcTicks}|{currentTask.IsCompleted}|{currentTask.Notes}|{currentTask.EstimatedDurationMinutes}|{currentTask.FocusedSeconds / 60}|{currentTask.IsFocusOvertime}";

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

                    if (currentTask.EstimatedDurationMinutes.HasValue || currentTask.FocusedSeconds >= 60)
                    {
                        var focusedText = Ui.FormatFocusedSeconds(currentTask.FocusedSeconds);
                        if (currentTask.EstimatedDurationMinutes is int estMins)
                        {
                            var estText = Ui.FormatDurationMinutes(estMins);
                            FocusTaskEstimateText.Text = currentTask.IsFocusOvertime
                                ? $"已专注 {focusedText} / 预期 {estText} · 已超预期 25%"
                                : $"已专注 {focusedText} / 预期 {estText}";
                        }
                        else
                        {
                            FocusTaskEstimateText.Text = $"已专注 {focusedText}";
                        }
                        FocusTaskEstimateText.Style = Ui.S(currentTask.IsFocusOvertime ? "MetaDangerTextStyle" : "MetaTextStyle");
                        FocusTaskEstimateText.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        FocusTaskEstimateText.Visibility = Visibility.Collapsed;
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

    private static void StopPillState(PillSliderState state)
    {
        state.AnimToken++;
        state.Storyboard?.Stop();
        state.Storyboard = null;
        state.IsAnimating = false;
        state.SuppressLayoutSync = false;
    }

    private void ApplyModeSegmentStyles(TimerMode mode, bool includeActive)
    {
        ModePomodoroButton.Style = Ui.S(includeActive && mode == TimerMode.Pomodoro
            ? "PhaseSegmentActiveButtonStyle"
            : "PhaseSegmentButtonStyle");
        ModeCustomPlanButton.Style = Ui.S(includeActive && mode == TimerMode.CustomPlan
            ? "PhaseSegmentActiveButtonStyle"
            : "PhaseSegmentButtonStyle");
    }

    private void ApplyPhaseSegmentStyles(PomodoroPhase phase, bool includeActive)
    {
        PhaseWorkButton.Style = Ui.S(includeActive && phase == PomodoroPhase.Work
            ? "PhaseSegmentActiveButtonStyle"
            : "PhaseSegmentButtonStyle");
        PhaseShortBreakButton.Style = Ui.S(includeActive && phase == PomodoroPhase.ShortBreak
            ? "PhaseSegmentActiveButtonStyle"
            : "PhaseSegmentButtonStyle");
        PhaseLongBreakButton.Style = Ui.S(includeActive && phase == PomodoroPhase.LongBreak
            ? "PhaseSegmentActiveButtonStyle"
            : "PhaseSegmentButtonStyle");
    }

    private void ModeSwitcherHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_modePill.IsAnimating || _modePill.SuppressLayoutSync) return;
        UpdateModeSelectionPill(animate: false);
    }

    private void PhaseSwitcherHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_phasePill.IsAnimating || _phasePill.SuppressLayoutSync) return;
        UpdatePhaseSelectionPill(animate: false);
    }

    private void UpdateModeSelectionPill(
        bool animate,
        TimerMode? modeOverride = null,
        double? fromXOverride = null,
        double? fromWidthOverride = null)
    {
        var mode = modeOverride ?? App.CurrentApp.FocusTimerService.Mode;
        var activeBtn = mode == TimerMode.CustomPlan ? ModeCustomPlanButton : ModePomodoroButton;
        UpdateSelectionPill(
            _modePill,
            ModeSwitcherHost,
            ModeSelectionPill,
            ModePillTransform,
            activeBtn,
            includeActive => ApplyModeSegmentStyles(mode, includeActive),
            () => UpdateModeSelectionPill(animate),
            animate,
            fromXOverride,
            fromWidthOverride);
    }

    private void UpdatePhaseSelectionPill(
        bool animate,
        PomodoroPhase? phaseOverride = null,
        double? fromXOverride = null,
        double? fromWidthOverride = null)
    {
        if (PomodoroStagePanel.Visibility != Visibility.Visible) return;
        var phase = phaseOverride ?? App.CurrentApp.FocusTimerService.Phase;
        var activeBtn = phase switch
        {
            PomodoroPhase.ShortBreak => PhaseShortBreakButton,
            PomodoroPhase.LongBreak => PhaseLongBreakButton,
            _ => PhaseWorkButton
        };
        UpdateSelectionPill(
            _phasePill,
            PhaseSwitcherHost,
            PhaseSelectionPill,
            PhasePillTransform,
            activeBtn,
            includeActive => ApplyPhaseSegmentStyles(phase, includeActive),
            () => UpdatePhaseSelectionPill(animate),
            animate,
            fromXOverride,
            fromWidthOverride);
    }

    private void UpdateSelectionPill(
        PillSliderState state,
        Grid host,
        Border pill,
        TranslateTransform transform,
        Button activeBtn,
        Action<bool> applyStyles,
        Action retryDeferred,
        bool animate,
        double? fromXOverride = null,
        double? fromWidthOverride = null)
    {
        if (host.ActualWidth <= 0 || activeBtn.ActualWidth <= 0)
        {
            if (IsLoaded && host.Visibility == Visibility.Visible)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (IsLoaded && host.Visibility == Visibility.Visible)
                    {
                        retryDeferred();
                    }
                });
            }
            return;
        }

        var pt = activeBtn.TransformToVisual(host).TransformPoint(new Windows.Foundation.Point(0, 0));
        double targetX = pt.X;
        double targetW = activeBtn.ActualWidth;
        bool wasCollapsed = pill.Visibility != Visibility.Visible;
        pill.Visibility = Visibility.Visible;

        double fromX = fromXOverride
            ?? (state.IsAnimating ? transform.X : (state.HasLastPos ? state.LastX : transform.X));
        double fromW = fromWidthOverride
            ?? (state.IsAnimating && !double.IsNaN(pill.Width) && pill.Width > 0
                ? pill.Width
                : (state.HasLastPos && state.LastW > 0 ? state.LastW : targetW));

        state.AnimToken++;
        state.Storyboard?.Stop();
        transform.X = targetX;
        pill.Width = targetW;
        state.LastX = targetX;
        state.LastW = targetW;
        state.HasLastPos = true;

        bool moved = Math.Abs(fromX - targetX) > 0.5 || Math.Abs(fromW - targetW) > 0.5;
        if (!animate || wasCollapsed || !Ui.AnimationsEnabled || !moved)
        {
            state.IsAnimating = false;
            applyStyles(true);
            return;
        }

        state.IsAnimating = true;
        int token = state.AnimToken;

        var slide = new DoubleAnimation
        {
            From = fromX,
            To = targetX,
            Duration = TimeSpan.FromMilliseconds(220),
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 }
        };
        Storyboard.SetTarget(slide, transform);
        Storyboard.SetTargetProperty(slide, "X");

        var resize = new DoubleAnimation
        {
            From = fromW,
            To = targetW,
            Duration = TimeSpan.FromMilliseconds(220),
            EnableDependentAnimation = true,
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 }
        };
        Storyboard.SetTarget(resize, pill);
        Storyboard.SetTargetProperty(resize, "Width");

        var sb = new Storyboard();
        sb.Children.Add(slide);
        sb.Children.Add(resize);
        sb.Completed += (_, _) =>
        {
            if (token != state.AnimToken) return;
            state.IsAnimating = false;
            // Land the active foreground only after the pill covers the segment.
            applyStyles(true);
        };
        state.Storyboard = sb;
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

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        MotionHelper.PlaySpinOnce(ResetIcon, 360.0, 320);
        MotionHelper.PlaySlideFadeIn(CountdownText, offsetY: -5, durationMs: 140, fromOpacity: 0.35);
        App.CurrentApp.FocusTimerService.Reset();
    }

    private async void PlanResetButton_Click(object sender, RoutedEventArgs e)
    {
        var timer = App.CurrentApp.FocusTimerService;
        if (timer.IsForcedFullscreenLocked || _isConfirmDialogOpen) return;

        var root = XamlRoot ?? App.CurrentApp.MainWindow?.Content?.XamlRoot;
        if (root is null) return;

        _isConfirmDialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                RequestedTheme = ActualTheme,
                Title = "重置计时方案",
                Content = new TextBlock
                {
                    Text = "确定要重置当前计时方案吗？进度将回到第一个板块的初始状态。",
                    TextWrapping = TextWrapping.Wrap
                },
                PrimaryButtonText = "重置",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                MotionHelper.PlaySpinOnce(PlanResetIcon, 360.0, 320);
                MotionHelper.PlaySlideFadeIn(PlanCountdownText, offsetY: -5, durationMs: 140, fromOpacity: 0.35);
                timer.Reset();
            }
        }
        finally
        {
            _isConfirmDialogOpen = false;
        }
    }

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

    private void UpdateAuthStatusSummary(FocusSettings settings)
    {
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

    // -------------------------------------------------------------------------
    // Custom Plan Mode & Presets CRUD / JSON Import & Export
    // -------------------------------------------------------------------------

    private void ModePomodoroButton_Click(object sender, RoutedEventArgs e) =>
        _ = RequestTimerModeSwitchAsync(TimerMode.Pomodoro);

    private void ModeCustomPlanButton_Click(object sender, RoutedEventArgs e) =>
        _ = RequestTimerModeSwitchAsync(TimerMode.CustomPlan);

    private async Task RequestTimerModeSwitchAsync(TimerMode targetMode)
    {
        var timer = App.CurrentApp.FocusTimerService;
        if (timer.IsForcedFullscreenLocked || timer.Mode == targetMode) return;

        if (!timer.IsFocusSessionInProgress)
        {
            timer.SetTimerMode(targetMode);
            return;
        }

        if (_isConfirmDialogOpen) return;
        var root = XamlRoot ?? App.CurrentApp.MainWindow?.Content?.XamlRoot;
        if (root is null) return;

        _isConfirmDialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                RequestedTheme = ActualTheme,
                Title = targetMode == TimerMode.CustomPlan ? "切换到方案计时" : "切换到番茄专注",
                Content = new TextBlock
                {
                    Text = "当前正在进行专注，切换模式会导致计时重置。确定要切换吗？",
                    TextWrapping = TextWrapping.Wrap
                },
                PrimaryButtonText = "确认切换",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                timer.SetTimerMode(targetMode);
            }
        }
        finally
        {
            _isConfirmDialogOpen = false;
        }
    }

    private void FocusPlanProgressBar_ProgressScrubbed(object? sender, PlanProgressScrubEventArgs e)
    {
        App.CurrentApp.FocusTimerService.SeekPlanInitialProgress(e.SegmentIndex, e.Progress01, persist: e.IsFinal);
    }

    private void TogglePlanCountdownDisplay_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.ToggleCountdownDisplayMode();

    private void PlanPrevButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.PreviousSegment();

    private void PlanNextButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.NextSegment(skippedEarly: true);

    private void RefreshPlanPresetList()
    {
        var data = App.CurrentApp.DataService;
        var timer = App.CurrentApp.FocusTimerService;
        var presets = data.Store.TimerPresets.OrderBy(p => p.SortOrder).ThenBy(p => p.CreatedAt).ToList();
        var activeId = timer.ActivePreset?.Id;
        string sig = $"{data.DataVersion}|{activeId}|{timer.IsForcedFullscreenLocked}|{presets.Count}";
        if (string.Equals(sig, _lastPlanListSig, StringComparison.Ordinal)) return;
        _lastPlanListSig = sig;

        PlanPresetListPanel.Children.Clear();
        if (presets.Count == 0)
        {
            PlanPresetListPanel.Children.Add(new TextBlock
            {
                Text = "暂无计时方案，请点击「+ 新建」或「导入」。",
                Style = Ui.S("MetaTextStyle"),
                Margin = new Thickness(4, 12, 4, 12)
            });
            return;
        }

        foreach (var preset in presets)
        {
            bool isSelected = activeId == preset.Id;
            var miniBar = new SegmentedPlanProgressBar
            {
                ShowLegend = false,
                BarHeight = 6
            };
            miniBar.UpdateState(preset.Segments, -1, 0.0, false);

            int totalMins = Math.Max(1, (int)Math.Round(preset.TotalDurationSeconds / 60.0));
            string meta = $"{preset.Segments.Count} 板块 · 总计 {totalMins} 分钟";
            if (preset.LoopEnabled) meta += " · 循环";
            if (preset.WarningBeforeEndSeconds > 0)
            {
                meta += $" · 提前{Math.Max(1, preset.WarningBeforeEndSeconds / 60)}分提醒";
            }

            var infoStack = new StackPanel { Spacing = 5 };
            infoStack.Children.Add(new TextBlock
            {
                Text = preset.Name,
                Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            infoStack.Children.Add(miniBar);
            infoStack.Children.Add(new TextBlock
            {
                Text = meta,
                Style = Ui.S("MetaTextStyle"),
                FontSize = 11.5
            });

            var captured = preset;
            var editBtn = Ui.IconButton("\uE70F", "编辑方案", () => _ = ShowPresetEditorDialogAsync(captured), "IconSecondaryStyle", 13);
            var exportBtn = Ui.IconButton("\uEDE1", "导出方案 (.json)", () => _ = ExportPresetsAsync(new[] { captured }, $"{captured.Name}"), "IconSecondaryStyle", 13);
            var delBtn = Ui.IconButton("\uE74D", "删除方案", () => _ = ConfirmDeletePresetAsync(captured), "IconDangerStyle", 13);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center
            };
            actions.Children.Add(editBtn);
            actions.Children.Add(exportBtn);
            actions.Children.Add(delBtn);

            var rowGrid = new Grid { ColumnSpacing = 8 };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(infoStack, 0);
            Grid.SetColumn(actions, 1);
            rowGrid.Children.Add(infoStack);
            rowGrid.Children.Add(actions);

            var card = new Border
            {
                Style = Ui.S(isSelected ? "TaskRowSelectedStyle" : "TaskRowStyle"),
                Padding = new Thickness(12, 10, 8, 10),
                BackgroundTransition = MotionHelper.CreateBrushTransition(120),
                Child = rowGrid
            };
            MotionHelper.AttachPressFeedback(card, 0.99f);
            card.PointerEntered += (_, _) =>
            {
                if (!isSelected) card.Style = Ui.S("TaskRowHoverStyle");
            };
            card.PointerExited += (_, _) =>
            {
                if (!isSelected) card.Style = Ui.S("TaskRowStyle");
            };
            card.Tapped += (_, e) =>
            {
                if (TaskRowFactory.IsInsideButtonBase(e.OriginalSource as DependencyObject, card)) return;
                if (App.CurrentApp.FocusTimerService.IsForcedFullscreenLocked)
                {
                    App.CurrentApp.MainWindow?.ShowBanner("锁屏中", "请先解锁后再切换计时方案。", InfoBarSeverity.Warning);
                    return;
                }
                App.CurrentApp.FocusTimerService.SelectPreset(captured.Id);
            };

            PlanPresetListPanel.Children.Add(card);
        }

        FontHelper.ApplyCurrentFontTo(PlanPresetListPanel);
    }

    private void NewPlanButton_Click(object sender, RoutedEventArgs e) =>
        _ = ShowPresetEditorDialogAsync(null);

    private void ExportAllPlansButton_Click(object sender, RoutedEventArgs e)
    {
        var presets = App.CurrentApp.DataService.Store.TimerPresets.OrderBy(p => p.SortOrder).ToList();
        if (presets.Count == 0)
        {
            App.CurrentApp.MainWindow?.ShowBanner("暂无可导出的方案", "请先创建一个计时方案。", InfoBarSeverity.Informational);
            return;
        }
        _ = ExportPresetsAsync(presets, $"nanoneuro_timer_presets_{DateTime.Now:yyyyMMdd_HHmm}");
    }

    private async Task ExportPresetsAsync(IEnumerable<TimerPreset> presets, string suggestedName)
    {
        var mainWindow = App.CurrentApp.MainWindow;
        if (mainWindow is null) return;

        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = suggestedName
            };
            picker.FileTypeChoices.Add("计时方案预设 (JSON)", [".json"]);
            InitializeWithWindow.Initialize(picker, WindowHelper.GetWindowHandle(mainWindow));

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            var json = App.CurrentApp.DataService.ExportTimerPresetsJson(presets);
            await File.WriteAllTextAsync(file.Path, json);
            mainWindow.ShowBanner("已导出计时方案", file.Name, InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            mainWindow.ShowBanner("导出方案失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void ImportPlansButton_Click(object sender, RoutedEventArgs e)
    {
        var mainWindow = App.CurrentApp.MainWindow;
        if (mainWindow is null) return;

        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary
            };
            picker.FileTypeFilter.Add(".json");
            InitializeWithWindow.Initialize(picker, WindowHelper.GetWindowHandle(mainWindow));

            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            var json = await File.ReadAllTextAsync(file.Path);
            int count = App.CurrentApp.DataService.ImportTimerPresetsJson(json);
            mainWindow.ShowBanner("已导入计时方案", $"成功导入 {count} 个方案预设。", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            mainWindow.ShowBanner("导入方案失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async Task ConfirmDeletePresetAsync(TimerPreset preset)
    {
        var root = XamlRoot ?? App.CurrentApp.MainWindow?.Content?.XamlRoot;
        if (root is null) return;

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = ActualTheme,
            Title = "删除计时方案",
            Content = new TextBlock
            {
                Text = $"确定要删除方案「{preset.Name}」吗？此操作无法撤销。",
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            App.CurrentApp.DataService.DeleteTimerPreset(preset.Id);
            App.CurrentApp.FocusTimerService.RefreshFromSyncedSettings();
        }
    }

    private async Task ShowPresetEditorDialogAsync(TimerPreset? existing)
    {
        var root = XamlRoot ?? App.CurrentApp.MainWindow?.Content?.XamlRoot;
        if (root is null) return;

        var draftSegments = existing?.Segments?
            .Select(s => new TimerSegment
            {
                Id = s.Id,
                Name = s.Name,
                Kind = s.Kind,
                DurationSeconds = s.DurationSeconds,
                ColorHex = s.ColorHex
            })
            .ToList() ??
        [
            new TimerSegment { Name = "板块 1", Kind = "Focus", DurationSeconds = 1500, ColorHex = Ui.ColorToHex(Ui.FolderPalette[0]) },
            new TimerSegment { Name = "短休息", Kind = "Break", DurationSeconds = 300, ColorHex = Ui.ColorToHex(Ui.FolderPalette[6]) },
            new TimerSegment { Name = "板块 2", Kind = "Focus", DurationSeconds = 1500, ColorHex = Ui.ColorToHex(Ui.FolderPalette[1]) }
        ];

        var nameBox = new TextBox
        {
            Header = "方案名称",
            PlaceholderText = "例如：理综模考控时",
            Text = existing?.Name ?? string.Empty
        };

        var loopToggle = new ToggleSwitch
        {
            Header = "全部结束后循环",
            OnContent = "开启",
            OffContent = "单次",
            IsOn = existing?.LoopEnabled ?? false
        };

        var warningCombo = new ComboBox
        {
            Header = "板块结束前提醒",
            MinWidth = 150
        };
        var optOff = new ComboBoxItem { Content = "关闭", Tag = 0 };
        var opt1m = new ComboBoxItem { Content = "提前 1 分钟", Tag = 60 };
        var opt5m = new ComboBoxItem { Content = "提前 5 分钟", Tag = 300 };
        warningCombo.Items.Add(optOff);
        warningCombo.Items.Add(opt1m);
        warningCombo.Items.Add(opt5m);
        int initWarn = existing?.WarningBeforeEndSeconds ?? 60;
        warningCombo.SelectedItem = initWarn switch
        {
            <= 0 => optOff,
            >= 300 => opt5m,
            _ => opt1m
        };

        var optionsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 20
        };
        optionsRow.Children.Add(loopToggle);
        optionsRow.Children.Add(warningCombo);

        var segmentsHost = new StackPanel { Spacing = 8 };
        var totalSummaryText = new TextBlock { Style = Ui.S("MetaTextStyle") };

        void UpdateSummary()
        {
            int totalSec = draftSegments.Sum(s => Math.Max(5, s.DurationSeconds));
            int mins = totalSec / 60;
            int remSec = totalSec % 60;
            string totalStr = remSec == 0
                ? $"{mins} 分钟"
                : (mins == 0 ? $"{remSec} 秒" : $"{mins} 分 {remSec} 秒");
            totalSummaryText.Text = $"共 {draftSegments.Count} 个板块 · 总时长 {totalStr}";
        }

        void RebuildSegmentRows()
        {
            segmentsHost.Children.Clear();
            for (int i = 0; i < draftSegments.Count; i++)
            {
                int idx = i;
                var seg = draftSegments[idx];
                Color segColor = Ui.TryParseHexColor(seg.ColorHex, out var parsed)
                    ? parsed
                    : Ui.FolderPalette[idx % Ui.FolderPalette.Length];

                var colorDot = Ui.Dot(segColor, 14);
                var colorFlyoutPanel = new StackPanel { Spacing = 8, Width = 220 };
                var swatchWrap = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                var hexInput = new TextBox
                {
                    PlaceholderText = "#RRGGBB",
                    Text = seg.ColorHex,
                    MaxLength = 9
                };

                var colorBtn = new Button
                {
                    Style = Ui.S("GhostButtonStyle"),
                    Padding = new Thickness(4),
                    Content = colorDot
                };
                ToolTipService.SetToolTip(colorBtn, "选择颜色");

                var pickerFlyout = new Flyout { Content = colorFlyoutPanel };
                for (int cIdx = 0; cIdx < Ui.FolderPalette.Length; cIdx++)
                {
                    var paletteColor = Ui.FolderPalette[cIdx];
                    var cHex = Ui.ColorToHex(paletteColor);
                    var swatchBtn = new Button
                    {
                        Style = Ui.S("GhostButtonStyle"),
                        Padding = new Thickness(2),
                        Content = Ui.Dot(paletteColor, 18)
                    };
                    swatchBtn.Click += (_, _) =>
                    {
                        seg.ColorHex = cHex;
                        colorDot.Background = Ui.Brush(paletteColor);
                        hexInput.Text = cHex;
                        pickerFlyout.Hide();
                    };
                    swatchWrap.Children.Add(swatchBtn);
                }
                hexInput.TextChanged += (_, _) =>
                {
                    if (Ui.TryParseHexColor(hexInput.Text, out var customColor))
                    {
                        var normHex = Ui.ColorToHex(customColor);
                        seg.ColorHex = normHex;
                        colorDot.Background = Ui.Brush(customColor);
                    }
                };
                colorFlyoutPanel.Children.Add(swatchWrap);
                colorFlyoutPanel.Children.Add(hexInput);
                colorBtn.Flyout = pickerFlyout;

                var segNameBox = new TextBox
                {
                    Text = seg.Name,
                    PlaceholderText = "板块名称",
                    Width = 116
                };
                segNameBox.TextChanged += (_, _) => seg.Name = segNameBox.Text;

                var kindBtn = new Button
                {
                    Style = Ui.S(seg.IsBreak ? "ChipButtonStyle" : "ChipAccentButtonStyle"),
                    Content = seg.IsBreak ? "休息" : "专注",
                    MinWidth = 54
                };
                kindBtn.Click += (_, _) =>
                {
                    seg.Kind = seg.IsBreak ? "Focus" : "Break";
                    kindBtn.Content = seg.IsBreak ? "休息" : "专注";
                    kindBtn.Style = Ui.S(seg.IsBreak ? "ChipButtonStyle" : "ChipAccentButtonStyle");
                };

                var minBox = new NumberBox
                {
                    Value = seg.DurationSeconds / 60,
                    Minimum = 0,
                    Maximum = 1440,
                    Width = 68,
                    SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden
                };
                ToolTipService.SetToolTip(minBox, "分钟");

                var secBox = new NumberBox
                {
                    Value = seg.DurationSeconds % 60,
                    Minimum = 0,
                    Maximum = 59,
                    Width = 58,
                    SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden
                };
                ToolTipService.SetToolTip(secBox, "秒");

                void SyncDuration()
                {
                    int m = double.IsNaN(minBox.Value) ? 0 : Math.Max(0, (int)Math.Round(minBox.Value));
                    int s = double.IsNaN(secBox.Value) ? 0 : Math.Clamp((int)Math.Round(secBox.Value), 0, 59);
                    seg.DurationSeconds = Math.Clamp(m * 60 + s, 5, 86400);
                    UpdateSummary();
                }
                minBox.ValueChanged += (_, _) => SyncDuration();
                secBox.ValueChanged += (_, _) => SyncDuration();

                var upBtn = Ui.IconButton("\uE70E", "上移", () =>
                {
                    if (idx <= 0) return;
                    (draftSegments[idx - 1], draftSegments[idx]) = (draftSegments[idx], draftSegments[idx - 1]);
                    RebuildSegmentRows();
                }, "IconSecondaryStyle", 11);
                upBtn.IsEnabled = idx > 0;

                var downBtn = Ui.IconButton("\uE70D", "下移", () =>
                {
                    if (idx >= draftSegments.Count - 1) return;
                    (draftSegments[idx + 1], draftSegments[idx]) = (draftSegments[idx], draftSegments[idx + 1]);
                    RebuildSegmentRows();
                }, "IconSecondaryStyle", 11);
                downBtn.IsEnabled = idx < draftSegments.Count - 1;

                var delSegBtn = Ui.IconButton("\uE711", "删除板块", () =>
                {
                    if (draftSegments.Count <= 1) return;
                    draftSegments.RemoveAt(idx);
                    RebuildSegmentRows();
                    UpdateSummary();
                }, "IconDangerStyle", 11);
                delSegBtn.IsEnabled = draftSegments.Count > 1;

                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(colorBtn);
                row.Children.Add(segNameBox);
                row.Children.Add(kindBtn);
                row.Children.Add(minBox);
                row.Children.Add(new TextBlock { Text = "分", VerticalAlignment = VerticalAlignment.Center, Style = Ui.S("MetaTextStyle") });
                row.Children.Add(secBox);
                row.Children.Add(new TextBlock { Text = "秒", VerticalAlignment = VerticalAlignment.Center, Style = Ui.S("MetaTextStyle") });
                row.Children.Add(upBtn);
                row.Children.Add(downBtn);
                row.Children.Add(delSegBtn);

                segmentsHost.Children.Add(new Border
                {
                    Style = Ui.S("CardStyle"),
                    Padding = new Thickness(8, 6, 6, 6),
                    Child = row
                });
            }
            UpdateSummary();
        }

        RebuildSegmentRows();

        var addSegBtn = new Button
        {
            Style = Ui.S("ChipButtonStyle"),
            Content = "+ 添加板块",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        addSegBtn.Click += (_, _) =>
        {
            int nextIdx = draftSegments.Count;
            draftSegments.Add(new TimerSegment
            {
                Name = $"板块 {nextIdx + 1}",
                Kind = "Focus",
                DurationSeconds = 1500,
                ColorHex = Ui.ColorToHex(Ui.FolderPalette[nextIdx % Ui.FolderPalette.Length])
            });
            RebuildSegmentRows();
        };

        var segScroll = new ScrollViewer
        {
            MaxHeight = 280,
            Content = segmentsHost,
            Padding = new Thickness(0, 0, 6, 0)
        };

        var body = new StackPanel { Spacing = 12, MinWidth = 540 };
        body.Children.Add(nameBox);
        body.Children.Add(optionsRow);
        body.Children.Add(totalSummaryText);
        body.Children.Add(segScroll);
        body.Children.Add(addSegBtn);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = ActualTheme,
            Title = existing is null ? "新建计时方案" : "编辑计时方案",
            Content = body,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            int warnSec = (warningCombo.SelectedItem as ComboBoxItem)?.Tag is int tagSec ? tagSec : 60;
            var preset = new TimerPreset
            {
                Id = existing?.Id ?? Guid.NewGuid(),
                Name = string.IsNullOrWhiteSpace(nameBox.Text) ? "自定义方案" : nameBox.Text.Trim(),
                SortOrder = existing?.SortOrder ?? App.CurrentApp.DataService.Store.TimerPresets.Count,
                LoopEnabled = loopToggle.IsOn,
                WarningBeforeEndSeconds = warnSec,
                Segments = draftSegments,
                CreatedAt = existing?.CreatedAt ?? DateTimeOffset.Now
            };
            var saved = App.CurrentApp.DataService.UpsertTimerPreset(preset);
            var timer = App.CurrentApp.FocusTimerService;
            if (!timer.IsForcedFullscreenLocked && (existing is null || timer.ActivePreset?.Id == saved.Id))
            {
                timer.SelectPreset(saved.Id);
            }
            else
            {
                timer.RefreshFromSyncedSettings();
            }
        }
    }
}
