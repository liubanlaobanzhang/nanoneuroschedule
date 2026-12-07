using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;
using NanoNeuroSchedule.Services;
using NanoNeuroSchedule.Views;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;

namespace NanoNeuroSchedule;

public sealed partial class MainWindow : Window
{
    private bool _allowForcedClose;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _toastTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _lockClockTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _imminentDdlTimer;
    private readonly FocusKeyboardBlocker _keyboardBlocker = new();
    private readonly SemaphoreSlim _uriDialogGate = new(1, 1);
    private DateOnly _lastKnownDate = DateOnly.FromDateTime(DateTime.Now);
    private bool _resourcesCleanedUp;
    private string _lastOverdueText = string.Empty;
    private string _lastImminentText = string.Empty;
    private bool? _lastCapsuleIsWork;
    private int _currentNavIndex;
    private bool _hasNavigatedPage;
    private bool _firstPageEntrancePending;
    private Storyboard? _toastStoryboard;
    private int _toastAnimToken;
    private Action? _toastUndoAction;
    private bool _overdueCapsuleShown;
    private bool _imminentCapsuleShown;
    private bool _timerCapsuleShown;
    private Storyboard? _timerIconBreathSb;
    private bool _isTimerIconBreathing;
    private Storyboard? _lockRingBreathSb;
    private bool _isLockRingBreathing;
    private int _lockPinFailedAttempts;
    private const int MaxPinAttemptsBeforeHint = 5;
    private Storyboard? _lockOverlayStoryboard;
    private int _lockOverlayToken;
    private bool? _lastLockIsRunning;
    private int? _lastLockSegmentIndex;
    private bool? _lastLockShowTotalRemaining;
    private Guid? _lastLockPresetId;
    private readonly Dictionary<Type, long> _pageFontGen = new();
    private long _fontGeneration = 1;
    private bool _navRailExpanded;
    private string _currentNavTag = "tasks";
    private sealed record SearchSuggestion(Guid TaskId, string Title, string Subtitle)
    {
        public override string ToString() => Title;
    }

    public Guid? ActiveDetailTaskId => GlobalDetailOverlay.Visibility == Visibility.Visible
        ? GlobalDetailDrawer.CurrentTaskId
        : null;

    public event EventHandler<Guid?>? ActiveDetailTaskChanged;
    public event EventHandler<DateOnly>? CurrentDateChanged;

    public MainWindow()
    {
        InitializeComponent();

        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        // Default 1100x800 logical DIPs adapted to current DPI and clamped to display work area
        WindowHelper.ResizeAndCenter(this, 1100, 800);
        WindowHelper.TrySetAppIcon(this);

        var appWindow = WindowHelper.GetAppWindow(this);
        appWindow.Closing += OnAppWindowClosing;

        _toastTimer = DispatcherQueue.CreateTimer();
        _toastTimer.Interval = TimeSpan.FromSeconds(4);
        _toastTimer.IsRepeating = false;
        _toastTimer.Tick += (_, _) => HideToast();

        _lockClockTimer = DispatcherQueue.CreateTimer();
        _lockClockTimer.Interval = TimeSpan.FromSeconds(1);
        _lockClockTimer.IsRepeating = true;
        _lockClockTimer.Tick += (_, _) => UpdateLockClock();

        _imminentDdlTimer = DispatcherQueue.CreateTimer();
        _imminentDdlTimer.Interval = TimeSpan.FromSeconds(15);
        _imminentDdlTimer.IsRepeating = true;
        _imminentDdlTimer.Tick += (_, _) =>
        {
            CheckDateRollover();
            UpdateDeadlineCapsules();
        };

        Activated += (_, _) => CheckDateRollover();

        Closed += (_, _) => CleanupResources();

        RootContainer.Loaded += (_, _) =>
        {
            ApplyTheme(App.CurrentApp.DataService.Store.AppTheme);
            ApplyFont(App.CurrentApp.DataService.Store.CustomFontFamily);
            MotionHelper.AttachButtonPressFeedbackToTree(RootContainer);
            UpdateTitleBarMetrics();
            UpdateNavRailLayout();
            UpdatePresenceIndicator();
            UpdateTimerCapsule();
            UpdateDeadlineCapsules();
            _imminentDdlTimer.Start();

            if (_firstPageEntrancePending)
            {
                _firstPageEntrancePending = false;
                if (ContentFrame.Content is FrameworkElement firstPage)
                {
                    MotionHelper.PlayOpacityFadeIn(firstPage, 120);
                }
            }
        };
        RootContainer.SizeChanged += (_, _) => UpdateNavRailLayout();
        ContentFrame.Navigated += (_, _) =>
        {
            ApplyCurrentFontToFrame();
        };
        RootContainer.ActualThemeChanged += (_, _) =>
        {
            WindowHelper.ApplyTitleBarColors(this, RootContainer.ActualTheme);
        };
        AppTitleBar.SizeChanged += (_, _) => UpdateTitleBarMetrics();
        TitleSearchBox.SizeChanged += (_, _) => UpdateTitleBarPassthrough();
        TitlePresenceButton.SizeChanged += (_, _) => UpdateTitleBarPassthrough();
        TitleTimerCapsuleButton.SizeChanged += (_, _) => UpdateTitleBarPassthrough();
        TitleOverdueDdlButton.SizeChanged += (_, _) => UpdateTitleBarPassthrough();
        TitleImminentDdlButton.SizeChanged += (_, _) => UpdateTitleBarPassthrough();
        App.CurrentApp.DataService.DataChanged += OnDataServiceChangedForTitleBar;

        TaskCompletionAnimator.TaskCompletedForUndo += OnTaskCompletedForUndo;
        TaskRowFactory.TaskDeletedForUndo += OnTaskDeletedForUndo;

        var timer = App.CurrentApp.FocusTimerService;
        timer.StateChanged += OnFocusTimerStateChanged;
        timer.ForcedFullscreenLockChanged += OnForcedFullscreenLockChanged;
        timer.PhaseCompleted += OnFocusPhaseCompleted;
        timer.TaskOvertimeReached += OnTaskOvertimeReached;
        timer.SegmentWarningReached += OnSegmentWarningReached;
        timer.PlanSegmentTransitioned += OnPlanSegmentTransitioned;
        timer.PlanCompleted += OnPlanCompleted;
        App.CurrentApp.SyncService.StatusChanged += OnSyncStatusChangedForLock;

        NavigateToTag("tasks");
    }

    private Storyboard? _detailDrawerStoryboard;
    private int _detailAnimToken;
    private bool _isClosingDetail;

    public void OpenTaskDetail(Guid taskId)
    {
        bool isVisible = GlobalDetailOverlay.Visibility == Visibility.Visible;
        double startX = isVisible ? GlobalDetailSlideTransform.X : 380;
        double startOpacity = isVisible ? GlobalDetailScrim.Opacity : 0;

        _detailAnimToken++;
        _isClosingDetail = false;
        _detailDrawerStoryboard?.Stop();

        GlobalDetailDrawer.LoadTask(taskId);
        FontHelper.ApplyCurrentFontTo(GlobalDetailDrawer);

        GlobalDetailOverlay.Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() => MotionHelper.AttachButtonPressFeedbackToTree(GlobalDetailDrawer));

        if (Ui.AnimationsEnabled && (!isVisible || startX > 1))
        {
            int token = _detailAnimToken;
            GlobalDetailSlideTransform.X = startX;
            GlobalDetailScrim.Opacity = startOpacity;

            var slide = new DoubleAnimation
            {
                From = startX,
                To = 0,
                Duration = TimeSpan.FromMilliseconds(280),
                EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 }
            };
            Storyboard.SetTarget(slide, GlobalDetailSlideTransform);
            Storyboard.SetTargetProperty(slide, "X");

            var fade = new DoubleAnimation
            {
                From = startOpacity,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(200),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(fade, GlobalDetailScrim);
            Storyboard.SetTargetProperty(fade, "Opacity");

            var sb = new Storyboard();
            sb.Children.Add(slide);
            sb.Children.Add(fade);
            sb.Completed += (_, _) =>
            {
                if (token != _detailAnimToken) return;
                GlobalDetailSlideTransform.X = 0;
                GlobalDetailScrim.Opacity = 1;
            };
            _detailDrawerStoryboard = sb;
            if (!isVisible)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token == _detailAnimToken) sb.Begin();
                });
            }
            else
            {
                sb.Begin();
            }
        }
        else
        {
            GlobalDetailSlideTransform.X = 0;
            GlobalDetailScrim.Opacity = 1;
        }

        ActiveDetailTaskChanged?.Invoke(this, taskId);
    }

    public void CloseTaskDetail()
    {
        if (GlobalDetailOverlay.Visibility != Visibility.Visible || _isClosingDetail) return;

        double startX = GlobalDetailSlideTransform.X;
        double startOpacity = GlobalDetailScrim.Opacity;

        _isClosingDetail = true;
        int token = ++_detailAnimToken;
        _detailDrawerStoryboard?.Stop();

        GlobalDetailSlideTransform.X = 380;
        GlobalDetailScrim.Opacity = 0;

        if (!Ui.AnimationsEnabled)
        {
            _isClosingDetail = false;
            GlobalDetailDrawer.ClearTask();
            GlobalDetailOverlay.Visibility = Visibility.Collapsed;
            ActiveDetailTaskChanged?.Invoke(this, null);
            return;
        }

        var slide = new DoubleAnimation
        {
            From = startX,
            To = 380,
            Duration = TimeSpan.FromMilliseconds(240),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(slide, GlobalDetailSlideTransform);
        Storyboard.SetTargetProperty(slide, "X");

        var fade = new DoubleAnimation
        {
            From = startOpacity,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(200),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(fade, GlobalDetailScrim);
        Storyboard.SetTargetProperty(fade, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(slide);
        sb.Children.Add(fade);
        sb.Completed += (_, _) =>
        {
            if (token != _detailAnimToken) return;
            _isClosingDetail = false;
            GlobalDetailDrawer.ClearTask();
            GlobalDetailOverlay.Visibility = Visibility.Collapsed;
            ActiveDetailTaskChanged?.Invoke(this, null);
        };
        _detailDrawerStoryboard = sb;
        sb.Begin();
    }

    private void GlobalDetailScrim_Tapped(object sender, TappedRoutedEventArgs e) => CloseTaskDetail();

    private void GlobalDetailDrawer_CloseRequested(object? sender, EventArgs e) => CloseTaskDetail();

    private void RootContainer_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && GlobalDetailOverlay.Visibility == Visibility.Visible)
        {
            CloseTaskDetail();
            e.Handled = true;
        }
    }

    public void ApplyTheme(string theme)
    {
        RootContainer.RequestedTheme = Ui.ParseTheme(theme);
        WindowHelper.ApplyTitleBarColors(this, RootContainer.ActualTheme);
        App.CurrentApp.SyncMiniTimerTheme();
    }

    public void ApplyFont(string? fontFamilyName)
    {
        _fontGeneration++;
        var uiFont = FontHelper.CreateSafeFontFamily(fontFamilyName, FontHelper.DefaultUiFontSource);
        var displayFont = FontHelper.CreateSafeFontFamily(fontFamilyName, FontHelper.DefaultDisplayFontSource);

        Application.Current.Resources["ContentControlThemeFontFamily"] = uiFont;
        Application.Current.Resources["DisplayFontFamily"] = displayFont;

        GlobalDetailDrawer.FontFamily = uiFont;
        if (ContentFrame.Content is Control pageCtrl)
        {
            pageCtrl.FontFamily = uiFont;
        }

        FontHelper.ApplyFontToTree(RootContainer, uiFont, displayFont);
        FontHelper.NotifyFontChanged();
        if (ContentFrame.Content is FrameworkElement curFe)
        {
            _pageFontGen[curFe.GetType()] = _fontGeneration;
        }
        App.CurrentApp.SyncMiniTimerFont();
    }

    private void ApplyCurrentFontToFrame()
    {
        if (ContentFrame.Content is not FrameworkElement fe) return;

        var pageType = fe.GetType();
        if (_pageFontGen.TryGetValue(pageType, out var gen) && gen == _fontGeneration)
        {
            return;
        }
        _pageFontGen[pageType] = _fontGeneration;

        if (fe.IsLoaded)
        {
            DispatcherQueue.TryEnqueue(() => FontHelper.ApplyCurrentFontTo(fe));
            return;
        }

        void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            fe.Loaded -= OnPageLoaded;
            FontHelper.ApplyCurrentFontTo(fe);
        }
        fe.Loaded += OnPageLoaded;
    }

    private void UpdateTitleBarMetrics()
    {
        if (RootContainer.XamlRoot is null) return;
        var scale = RootContainer.XamlRoot.RasterizationScale;
        if (scale <= 0) scale = 1.0;

        var titleBar = WindowHelper.GetAppWindow(this).TitleBar;
        if (titleBar.RightInset > 0)
        {
            RightPaddingColumn.Width = new GridLength(titleBar.RightInset / scale);
        }
        UpdateTitleBarPassthrough();
    }

    private void UpdateTitleBarPassthrough()
    {
        try
        {
            if (RootContainer.XamlRoot is null) return;
            var appWindow = WindowHelper.GetAppWindow(this);
            var nonClient = InputNonClientPointerSource.GetForWindowId(appWindow.Id);
            var scale = RootContainer.XamlRoot.RasterizationScale;
            var rects = new List<RectInt32>();

            void AddElementRect(FrameworkElement el)
            {
                if (el.Visibility != Visibility.Visible || el.ActualWidth <= 0) return;
                var transform = el.TransformToVisual(null);
                var bounds = transform.TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
                rects.Add(new RectInt32(
                    (int)Math.Floor(bounds.X * scale),
                    (int)Math.Floor(bounds.Y * scale),
                    (int)Math.Ceiling(bounds.Width * scale),
                    (int)Math.Ceiling(bounds.Height * scale)));
            }

            AddElementRect(TitleSearchBox);
            AddElementRect(TitleOverdueDdlButton);
            AddElementRect(TitleImminentDdlButton);
            AddElementRect(TitleTimerCapsuleButton);
            AddElementRect(TitlePresenceButton);

            if (rects.Count == 0)
            {
                nonClient.ClearRegionRects(NonClientRegionKind.Passthrough);
                return;
            }
            nonClient.SetRegionRects(NonClientRegionKind.Passthrough, [.. rects]);
        }
        catch
        {
            // Ignore on unsupported configurations.
        }
    }

    public void ForceClose()
    {
        _allowForcedClose = true;
        Close();
    }

    private void CleanupResources()
    {
        if (_resourcesCleanedUp) return;
        _resourcesCleanedUp = true;

        _toastTimer.Stop();
        _lockClockTimer.Stop();
        _imminentDdlTimer.Stop();
        StopTimerIconBreathing();
        StopLockRingBreathing();
        _toastStoryboard?.Stop();
        _lockOverlayStoryboard?.Stop();

        App.CurrentApp.DataService.DataChanged -= OnDataServiceChangedForTitleBar;
        TaskCompletionAnimator.TaskCompletedForUndo -= OnTaskCompletedForUndo;
        TaskRowFactory.TaskDeletedForUndo -= OnTaskDeletedForUndo;

        var timer = App.CurrentApp.FocusTimerService;
        timer.StateChanged -= OnFocusTimerStateChanged;
        timer.ForcedFullscreenLockChanged -= OnForcedFullscreenLockChanged;
        timer.PhaseCompleted -= OnFocusPhaseCompleted;
        timer.TaskOvertimeReached -= OnTaskOvertimeReached;
        timer.SegmentWarningReached -= OnSegmentWarningReached;
        timer.PlanSegmentTransitioned -= OnPlanSegmentTransitioned;
        timer.PlanCompleted -= OnPlanCompleted;
        App.CurrentApp.SyncService.StatusChanged -= OnSyncStatusChangedForLock;

        _keyboardBlocker.Dispose();
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_allowForcedClose)
        {
            args.Cancel = true;
            if (App.CurrentApp.FocusTimerService.IsForcedFullscreenLocked)
            {
                SetUnlockFeedback("请先验证解锁。", isError: true);
                return;
            }

            App.CurrentApp.MinimizeToTray();
            return;
        }

        App.CurrentApp.FocusTimerService.PersistSessionState(immediate: true);
        App.CurrentApp.DataService.FlushPendingSaves();
        CleanupResources();
        App.CurrentApp.TrayIconService.Dispose();
        App.CurrentApp.SoundService.Dispose();
    }

    public void SyncMotionPreference()
    {
        SyncTimerIconBreathing();
        MotionHelper.AttachButtonPressFeedbackToTree(RootContainer, forceRefreshTransitions: true);
    }

    public void HandleRemoteNotification(string title, string message, bool isError)
    {
        if (isError)
        {
            ShowPersistentBanner(title, message, InfoBarSeverity.Error);
        }
        else
        {
            var text = string.IsNullOrWhiteSpace(message) ? "来自手机的操作" : $"来自手机：{message}";
            ShowToast(text, durationMs: 3000);
        }
    }

    public void ShowPersistentBanner(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Warning)
    {
        PersistentBanner.Title = title;
        PersistentBanner.Message = message;
        PersistentBanner.Severity = severity;
        PersistentBanner.IsOpen = true;
    }

    public void HidePersistentBanner()
    {
        PersistentBanner.IsOpen = false;
    }

    public void ShowBanner(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        if (severity == InfoBarSeverity.Error)
        {
            ShowPersistentBanner(title, message, InfoBarSeverity.Error);
            return;
        }
        var combined = string.IsNullOrWhiteSpace(message)
            ? title
            : (string.IsNullOrWhiteSpace(title) ? message : $"{title}：{message}");
        ShowToast(combined, durationMs: 3000);
    }

    public void ShowUndoToast(string message, Action undoAction, int durationMs = 5000) =>
        ShowToast(message, undoAction, durationMs);

    public void ShowToast(string message, Action? undoAction = null, int durationMs = 3000)
    {
        _toastTimer.Stop();
        int token = ++_toastAnimToken;
        _toastStoryboard?.Stop();

        bool wasVisible = ToastContainer.Visibility == Visibility.Visible && ToastContainer.Opacity > 0.05;

        void PresentNewToast()
        {
            if (token != _toastAnimToken) return;
            _toastUndoAction = undoAction;
            ToastMessageText.Text = message;
            ToastUndoButton.Visibility = undoAction is not null ? Visibility.Visible : Visibility.Collapsed;
            ToastIcon.Glyph = undoAction is not null ? "\uE73E" : "\uE946";
            ToastContainer.Visibility = Visibility.Visible;

            if (!Ui.AnimationsEnabled)
            {
                ToastSlideTransform.Y = 0;
                ToastContainer.Opacity = 1.0;
            }
            else
            {
                ToastSlideTransform.Y = 16;
                ToastContainer.Opacity = 0.0;

                var slide = new DoubleAnimation
                {
                    From = 16,
                    To = 0,
                    Duration = TimeSpan.FromMilliseconds(260),
                    EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.2 }
                };
                Storyboard.SetTarget(slide, ToastSlideTransform);
                Storyboard.SetTargetProperty(slide, "Y");

                var fade = new DoubleAnimation
                {
                    From = 0.0,
                    To = 1.0,
                    Duration = TimeSpan.FromMilliseconds(200),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                Storyboard.SetTarget(fade, ToastContainer);
                Storyboard.SetTargetProperty(fade, "Opacity");

                var sb = new Storyboard();
                sb.Children.Add(slide);
                sb.Children.Add(fade);
                sb.Completed += (_, _) =>
                {
                    if (token != _toastAnimToken) return;
                    ToastSlideTransform.Y = 0;
                    ToastContainer.Opacity = 1.0;
                };
                _toastStoryboard = sb;
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token == _toastAnimToken) sb.Begin();
                });
            }

            _toastTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1000, durationMs));
            _toastTimer.Start();
        }

        // Single-instance rule: new replaces old with 120ms exit
        if (wasVisible && Ui.AnimationsEnabled)
        {
            var outAnim = new DoubleAnimation
            {
                From = ToastContainer.Opacity,
                To = 0.0,
                Duration = TimeSpan.FromMilliseconds(120),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            Storyboard.SetTarget(outAnim, ToastContainer);
            Storyboard.SetTargetProperty(outAnim, "Opacity");

            var outSb = new Storyboard();
            outSb.Children.Add(outAnim);
            outSb.Completed += (_, _) => PresentNewToast();
            _toastStoryboard = outSb;
            outSb.Begin();
        }
        else
        {
            PresentNewToast();
        }
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        if (ToastContainer.Visibility != Visibility.Visible) return;

        int token = ++_toastAnimToken;
        _toastStoryboard?.Stop();
        _toastUndoAction = null;

        if (!Ui.AnimationsEnabled)
        {
            ToastSlideTransform.Y = 0;
            ToastContainer.Opacity = 1.0;
            ToastContainer.Visibility = Visibility.Collapsed;
            return;
        }

        var slide = new DoubleAnimation
        {
            From = ToastSlideTransform.Y,
            To = 12,
            Duration = TimeSpan.FromMilliseconds(120),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Storyboard.SetTarget(slide, ToastSlideTransform);
        Storyboard.SetTargetProperty(slide, "Y");

        var fade = new DoubleAnimation
        {
            From = ToastContainer.Opacity,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(120),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Storyboard.SetTarget(fade, ToastContainer);
        Storyboard.SetTargetProperty(fade, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(slide);
        sb.Children.Add(fade);
        sb.Completed += (_, _) =>
        {
            if (token != _toastAnimToken) return;
            ToastContainer.Visibility = Visibility.Collapsed;
            ToastSlideTransform.Y = 0;
            ToastContainer.Opacity = 1.0;
        };
        _toastStoryboard = sb;
        sb.Begin();
    }

    private void ToastUndoButton_Click(object sender, RoutedEventArgs e)
    {
        var action = _toastUndoAction;
        HideToast();
        action?.Invoke();
    }

    private void ToastCloseButton_Click(object sender, RoutedEventArgs e) => HideToast();

    private void OnTaskCompletedForUndo(Guid taskId, string taskTitle)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ShowUndoToast(
                $"已完成「{taskTitle}」",
                () => App.CurrentApp.DataService.ToggleTaskCompleted(taskId, forceValue: false),
                durationMs: 5000);
        });
    }

    private void OnTaskDeletedForUndo(TaskItem snapshot)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ShowUndoToast(
                $"已删除「{snapshot.Title}」",
                () => App.CurrentApp.DataService.RestoreTaskSnapshot(snapshot),
                durationMs: 5000);
        });
    }

    private static int GetNavIndex(string tag) => tag switch
    {
        "tasks" => 0,
        "schedule" => 1,
        "focus" => 2,
        "deadline" => 3,
        "settings" => 4,
        _ => 0
    };

    private void NavigateFrameTo(Type targetType, string tag, object? parameter)
    {
        if (ContentFrame.CurrentSourcePageType == targetType && parameter is null)
        {
            return;
        }

        int nextIdx = GetNavIndex(tag);
        bool isFirstNavigation = !_hasNavigatedPage;
        _currentNavIndex = nextIdx;
        _hasNavigatedPage = true;

        if (isFirstNavigation || ContentFrame.Content is null)
        {
            ContentFrame.Navigate(targetType, parameter, new SuppressNavigationTransitionInfo());
            ContentFrame.BackStack.Clear();
            _firstPageEntrancePending = true;
            return;
        }

        if (ContentFrame.Content is FrameworkElement prevFe)
        {
            MotionHelper.StopAnimations(prevFe);
        }

        // Calm v2 tab switch: fade-through (90ms fade out + 210ms fade in, pure opacity)
        MotionHelper.PlayFadeThrough(ContentFrame, () =>
        {
            ContentFrame.Navigate(targetType, parameter, new SuppressNavigationTransitionInfo());
            ContentFrame.BackStack.Clear();
        });
    }

    public void NavigateToTag(string tag, object? parameter = null)
    {
        Type? targetType = tag switch
        {
            "tasks" => typeof(TasksPage),
            "schedule" => typeof(SchedulePage),
            "focus" => typeof(FocusPage),
            "deadline" => typeof(DeadlinePage),
            "settings" => typeof(SettingsUriPage),
            _ => null
        };

        if (targetType is null) return;

        CloseTaskDetail();
        _currentNavTag = tag.ToLowerInvariant();
        UpdateNavRailSelection();
        NavigateFrameTo(targetType, _currentNavTag, parameter);
    }

    private void NavRailToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _navRailExpanded = !_navRailExpanded;
        UpdateNavRailLayout();
    }

    private void NavRailItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            NavigateToTag(tag);
        }
    }

    private void UpdateNavRailSelection()
    {
        void Apply(Button btn, Border indicator, bool selected)
        {
            btn.Style = Ui.S(selected ? "NavRailSelectedButtonStyle" : "NavRailButtonStyle");
            indicator.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        }

        Apply(NavTasksBtn, NavTasksIndicator, _currentNavTag == "tasks");
        Apply(NavScheduleBtn, NavScheduleIndicator, _currentNavTag == "schedule");
        Apply(NavFocusBtn, NavFocusIndicator, _currentNavTag == "focus");
        Apply(NavDeadlineBtn, NavDeadlineIndicator, _currentNavTag == "deadline");
        Apply(NavSettingsBtn, NavSettingsIndicator, _currentNavTag == "settings");
    }

    private void UpdateNavRailLayout()
    {
        double winW = RootContainer.ActualWidth;
        bool autoCompact = winW > 0 && winW < 720;
        bool expanded = !autoCompact && _navRailExpanded;

        NavRailColumn.Width = new GridLength(autoCompact ? 48 : (expanded ? 220 : 72));
        NavRailToggleButton.HorizontalAlignment = expanded ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        ToolTipService.SetToolTip(NavRailToggleButton, expanded ? "收起导航栏" : "展开导航栏");

        void ConfigureItem(StackPanel content, TextBlock label, string shortText, string fullText)
        {
            if (autoCompact)
            {
                content.Orientation = Orientation.Vertical;
                content.HorizontalAlignment = HorizontalAlignment.Center;
                content.Margin = new Thickness(0);
                label.Visibility = Visibility.Collapsed;
            }
            else if (expanded)
            {
                content.Orientation = Orientation.Horizontal;
                content.Spacing = 12;
                content.HorizontalAlignment = HorizontalAlignment.Left;
                content.Margin = new Thickness(12, 0, 0, 0);
                label.Text = fullText;
                label.FontSize = 14;
                label.Visibility = Visibility.Visible;
            }
            else
            {
                content.Orientation = Orientation.Vertical;
                content.Spacing = 3;
                content.HorizontalAlignment = HorizontalAlignment.Center;
                content.Margin = new Thickness(0);
                label.Text = shortText;
                label.FontSize = 11;
                label.Visibility = Visibility.Visible;
            }
        }

        ConfigureItem(NavTasksContent, NavTasksLabel, "清单", "项目清单");
        ConfigureItem(NavScheduleContent, NavScheduleLabel, "日程", "时间安排");
        ConfigureItem(NavFocusContent, NavFocusLabel, "专注", "专注模式");
        ConfigureItem(NavDeadlineContent, NavDeadlineLabel, "截止", "Deadline");
        ConfigureItem(NavSettingsContent, NavSettingsLabel, "设置", "设置");
    }

    // ---- Title Bar Search ----
    private void TitleSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var q = sender.Text?.Trim();
        if (string.IsNullOrWhiteSpace(q))
        {
            sender.ItemsSource = null;
            return;
        }

        var data = App.CurrentApp.DataService;
        var matches = data.Store.Tasks
            .Where(t =>
                t.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(t.Notes) && t.Notes.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(t => t.IsCompleted)
            .ThenByDescending(t => t.UpdatedAtUtc)
            .Take(8)
            .Select(t =>
            {
                var folderName = data.GetFolderName(t.FolderId);
                var sub = string.IsNullOrEmpty(folderName) ? (t.IsCompleted ? "已完成" : "任务") : folderName;
                return new SearchSuggestion(t.Id, t.Title, sub);
            })
            .ToList();

        sender.ItemsSource = matches;
    }

    private void TitleSearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is SearchSuggestion s)
        {
            sender.Text = string.Empty;
            sender.ItemsSource = null;
            OpenTaskDetail(s.TaskId);
        }
    }

    private void TitleSearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is SearchSuggestion s)
        {
            sender.Text = string.Empty;
            sender.ItemsSource = null;
            OpenTaskDetail(s.TaskId);
            return;
        }

        var q = args.QueryText?.Trim();
        if (string.IsNullOrWhiteSpace(q)) return;
        var first = App.CurrentApp.DataService.Store.Tasks
            .FirstOrDefault(t => t.Title.Contains(q, StringComparison.OrdinalIgnoreCase));
        if (first is not null)
        {
            sender.Text = string.Empty;
            sender.ItemsSource = null;
            OpenTaskDetail(first.Id);
        }
    }

    // ---- Title Bar Device Presence Dot ----
    private void UpdatePresenceIndicator()
    {
        var sync = App.CurrentApp.SyncService;
        string styleKey;
        string tip;
        if (sync.ConnectionState == SyncConnectionState.Error)
        {
            styleKey = "StatusDotErrorStyle";
            tip = string.IsNullOrWhiteSpace(sync.StatusMessage) ? "同步出错" : $"同步出错：{sync.StatusMessage}";
            ShowPersistentBanner("同步异常", sync.StatusMessage, InfoBarSeverity.Error);
        }
        else if (sync.ConnectionState == SyncConnectionState.Connected)
        {
            styleKey = "StatusDotOnlineStyle";
            int peerCount = sync.OnlinePeers.Count;
            tip = peerCount > 0 ? $"同步在线（{peerCount} 台设备）" : "同步已连接";
            if (PersistentBanner.IsOpen && PersistentBanner.Title == "同步异常")
            {
                HidePersistentBanner();
            }
        }
        else
        {
            styleKey = "StatusDotOfflineStyle";
            tip = !sync.IsConfigured ? "同步未启用" : "同步离线";
        }

        TitlePresenceDot.Style = Ui.S(styleKey);
        ToolTipService.SetToolTip(TitlePresenceButton, tip);
    }

    private void PresenceFlyout_Opening(object? sender, object e)
    {
        var sync = App.CurrentApp.SyncService;
        string styleKey = sync.ConnectionState switch
        {
            SyncConnectionState.Connected => "StatusDotOnlineStyle",
            SyncConnectionState.Error => "StatusDotErrorStyle",
            _ => "StatusDotOfflineStyle"
        };
        PresenceFlyoutDot.Style = Ui.S(styleKey);
        PresenceFlyoutStatusText.Text = sync.ConnectionState switch
        {
            SyncConnectionState.Connected => "已连接同步",
            SyncConnectionState.Connecting => "连接中...",
            SyncConnectionState.Error => "同步出错",
            _ => sync.IsConfigured ? "未连接" : "同步未启用"
        };
        PresenceFlyoutDetailText.Text = string.IsNullOrWhiteSpace(sync.StatusMessage) ? "静默同步中" : sync.StatusMessage;

        PresencePeersPanel.Children.Clear();
        if (sync.OnlinePeers.Count > 0)
        {
            foreach (var peer in sync.OnlinePeers)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(new Border { Style = Ui.S("StatusDotOnlineStyle") });
                row.Children.Add(new TextBlock { Text = $"{peer.DeviceName} ({peer.Platform})", Style = Ui.S("MetaTextStyle") });
                PresencePeersPanel.Children.Add(row);
            }
            PresencePeersPanel.Visibility = Visibility.Visible;
        }
        else
        {
            PresencePeersPanel.Visibility = Visibility.Collapsed;
        }

        PresenceSyncNowButton.IsEnabled = sync.IsConfigured;
    }

    private async void PresenceSyncNowButton_Click(object sender, RoutedEventArgs e)
    {
        PresenceFlyout.Hide();
        await App.CurrentApp.SyncService.SyncNowAsync();
        UpdatePresenceIndicator();
    }

    private void PresenceOpenSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        PresenceFlyout.Hide();
        NavigateToTag("settings");
    }

    public void NavigateToFocusWithTask(Guid taskId)
    {
        App.CurrentApp.FocusTimerService.SetFocusTask(taskId);
        NavigateToTag("focus");
    }

    public void ExecuteUri(string rawUri) => _ = ExecuteUriAsync(rawUri);

    private Task EnsureRootLoadedAsync()
    {
        if (RootContainer.XamlRoot is not null) return Task.CompletedTask;
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnLoaded(object sender, RoutedEventArgs args)
        {
            RootContainer.Loaded -= OnLoaded;
            tcs.TrySetResult();
        }
        RootContainer.Loaded += OnLoaded;
        return tcs.Task;
    }

    private async Task ExecuteUriAsync(string rawUri)
    {
        try
        {
            await EnsureRootLoadedAsync();
        }
        catch
        {
            return;
        }

        await _uriDialogGate.WaitAsync();
        try
        {
            UriRouteCommand cmd;
            try
            {
                cmd = UriNavigationService.Parse(rawUri);
            }
            catch (Exception ex)
            {
                await ShowUriErrorDialogAsync($"URI 解析失败：{ex.Message}", rawUri);
                ShowBanner("URI 解析失败", ex.Message, InfoBarSeverity.Error);
                return;
            }

            if (!TryValidateUriCommand(cmd, out var actionTitle, out var details, out var validationError))
            {
                var err = validationError ?? "无效的 URI 请求。";
                await ShowUriErrorDialogAsync(err, rawUri);
                ShowBanner("URI 执行失败", err, InfoBarSeverity.Error);
                return;
            }

            // Only task creation mutates the store with brand-new content, so it is the single
            // route that opens an editable confirmation dialog before writing to the store.
            // Navigation / completion / focus routes execute immediately and report via toast.
            if (cmd.Action == UriRouteAction.CreateTask)
            {
                var draft = await ShowUriCreateTaskDialogAsync(cmd);
                if (draft is null) return;

                try
                {
                    ExecuteCreateTaskDraft(draft);
                }
                catch (Exception ex)
                {
                    await ShowUriErrorDialogAsync($"创建任务时出错：{ex.Message}", rawUri);
                    ShowBanner("URI 执行失败", ex.Message, InfoBarSeverity.Error);
                }
                return;
            }

            try
            {
                ExecuteValidatedUri(cmd);
            }
            catch (Exception ex)
            {
                await ShowUriErrorDialogAsync($"执行 URI 时出错：{ex.Message}", rawUri);
                ShowBanner("URI 执行失败", ex.Message, InfoBarSeverity.Error);
            }
        }
        finally
        {
            _uriDialogGate.Release();
        }
    }

    private static bool TryValidateUriCommand(
        UriRouteCommand cmd,
        out string actionTitle,
        out List<(string Label, string Value)> details,
        out string? errorMessage)
    {
        actionTitle = string.Empty;
        details = [];
        errorMessage = null;
        var data = App.CurrentApp.DataService;

        switch (cmd.Action)
        {
            case UriRouteAction.OpenTasks:
            {
                actionTitle = "打开项目清单";
                var folderParam = cmd.GetParam("folder") ?? cmd.GetParam("tag");
                if (!string.IsNullOrWhiteSpace(folderParam))
                {
                    var trimmed = folderParam.Trim();
                    var resolved = data.FindFolderForUri(trimmed);
                    if (resolved is not null)
                    {
                        details.Add(("目标列表", resolved.Name));
                    }
                    else if (IsReservedTasksViewName(trimmed))
                    {
                        details.Add(("目标视图", trimmed));
                    }
                    else
                    {
                        details.Add(("目标列表", $"{trimmed}（未匹配，将打开全部任务）"));
                    }
                }
                else
                {
                    details.Add(("视图", "默认 / 全部任务"));
                }
                return true;
            }

            case UriRouteAction.CreateTask:
            {
                actionTitle = "创建新任务";
                var title = cmd.GetParam("title");
                if (string.IsNullOrWhiteSpace(title))
                {
                    errorMessage = "创建任务缺少必需的 title 参数。";
                    return false;
                }

                if (!ValidateOptionalDateTime(cmd, "start", out var startDt, out errorMessage) ||
                    !ValidateOptionalDateTime(cmd, "planned", out var plannedDt, out errorMessage) ||
                    !ValidateOptionalDateTime(cmd, "ddl", out var ddlDt, out errorMessage) ||
                    !ValidateOptionalBool(cmd, "important", out var isImportant, out errorMessage))
                {
                    return false;
                }

                details.Add(("标题", title.Trim()));
                var folderParam = cmd.GetParam("folder") ?? cmd.GetParam("tag");
                if (!string.IsNullOrWhiteSpace(folderParam))
                {
                    details.Add(("标签/列表", folderParam.Trim()));
                }
                if (isImportant == true) details.Add(("重要", "是"));
                if (startDt.HasValue) details.Add(("开始时间", startDt.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm")));
                if (plannedDt.HasValue) details.Add(("计划日期", plannedDt.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm")));
                if (ddlDt.HasValue) details.Add(("截止时间", ddlDt.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm")));
                var rawEstimate = cmd.GetParam("estimate") ?? cmd.GetParam("duration");
                if (int.TryParse(rawEstimate, out var estMins) && estMins > 0)
                {
                    details.Add(("预期用时", Ui.FormatDurationMinutes(Math.Clamp(estMins, 1, 10080))));
                }
                var steps = cmd.GetStepsParam("steps");
                if (steps.Count > 0) details.Add(("子步骤", $"{steps.Count} 项"));
                var notes = cmd.GetParam("notes");
                if (!string.IsNullOrWhiteSpace(notes)) details.Add(("备注", notes.Trim()));
                return true;
            }

            case UriRouteAction.CompleteTask:
            {
                actionTitle = "标记任务完成";
                var rawId = cmd.GetParam("id");
                if (string.IsNullOrWhiteSpace(rawId) || !Guid.TryParse(rawId, out var taskId))
                {
                    errorMessage = "完成任务需要有效的任务 GUID（id 参数）。";
                    return false;
                }

                var task = data.GetTaskById(taskId);
                if (task is null)
                {
                    errorMessage = $"未找到 ID 为 {taskId} 的任务。";
                    return false;
                }

                details.Add(("任务", task.Title));
                details.Add(("任务 ID", taskId.ToString()));
                return true;
            }

            case UriRouteAction.OpenSchedule:
            {
                actionTitle = "打开时间安排";
                var rawDate = cmd.GetParam("date");
                if (!string.IsNullOrWhiteSpace(rawDate))
                {
                    if (!DateOnly.TryParse(rawDate, out var dOnly) && !DateTimeOffset.TryParse(rawDate, out _))
                    {
                        errorMessage = $"date 参数「{rawDate}」不是有效的日期格式。";
                        return false;
                    }
                    details.Add(("日期", cmd.GetDateTimeOffsetParam("date")?.LocalDateTime.ToString("yyyy-MM-dd") ?? dOnly.ToString("yyyy-MM-dd")));
                }
                else
                {
                    details.Add(("日期", "今天"));
                }
                return true;
            }

            case UriRouteAction.OpenDeadline:
            {
                actionTitle = "打开 Deadline 视图";
                var rawWeek = cmd.GetParam("week");
                if (!string.IsNullOrWhiteSpace(rawWeek))
                {
                    if (!DateOnly.TryParse(rawWeek, out var dOnly) && !DateTimeOffset.TryParse(rawWeek, out _))
                    {
                        errorMessage = $"week 参数「{rawWeek}」不是有效的日期格式。";
                        return false;
                    }
                    details.Add(("目标周", cmd.GetDateTimeOffsetParam("week")?.LocalDateTime.ToString("yyyy-MM-dd") ?? dOnly.ToString("yyyy-MM-dd")));
                }
                else
                {
                    details.Add(("目标周", "本周"));
                }
                return true;
            }

            case UriRouteAction.OpenFocus:
            {
                actionTitle = "打开番茄专注";
                var rawTaskId = cmd.GetParam("taskId");
                if (!string.IsNullOrWhiteSpace(rawTaskId))
                {
                    if (!Guid.TryParse(rawTaskId, out var tid))
                    {
                        errorMessage = $"taskId 参数「{rawTaskId}」不是有效的 GUID。";
                        return false;
                    }
                    var task = data.GetTaskById(tid);
                    if (task is null)
                    {
                        errorMessage = $"未找到 ID 为 {tid} 的专注任务。";
                        return false;
                    }
                    details.Add(("专注任务", task.Title));
                }

                var rawMinutes = cmd.GetParam("minutes");
                if (!string.IsNullOrWhiteSpace(rawMinutes))
                {
                    if (!int.TryParse(rawMinutes, out var mins) || mins < 1 || mins > 240)
                    {
                        errorMessage = $"minutes 参数「{rawMinutes}」必须是 1 到 240 之间的整数。";
                        return false;
                    }
                    details.Add(("时长", $"{mins} 分钟"));
                }

                if (cmd.Parameters.ContainsKey("topmost"))
                {
                    details.Add(("置顶小窗", cmd.GetBoolParam("topmost") ? "开启" : "关闭"));
                }
                if (cmd.Parameters.ContainsKey("autostart"))
                {
                    details.Add(("自动开始", cmd.GetBoolParam("autostart") ? "是" : "否"));
                }
                if (cmd.Parameters.ContainsKey("fullscreen"))
                {
                    details.Add(("强制全屏", cmd.GetBoolParam("fullscreen") ? "是" : "否"));
                }
                if (details.Count == 0)
                {
                    details.Add(("模式", "切换到专注页面"));
                }
                return true;
            }

            case UriRouteAction.OpenSettings:
                actionTitle = "打开设置与 URI 指南";
                details.Add(("目标页面", "设置"));
                return true;

            default:
                errorMessage = "无效的 URI 协议、格式或不支持的路由命令。";
                return false;
        }
    }

    private static bool ValidateOptionalDateTime(
        UriRouteCommand cmd,
        string key,
        out DateTimeOffset? parsed,
        out string? errorMessage)
    {
        parsed = null;
        errorMessage = null;
        var raw = cmd.GetParam(key);
        if (string.IsNullOrWhiteSpace(raw)) return true;
        if (!DateTimeOffset.TryParse(raw, out var value))
        {
            errorMessage = $"{key} 参数「{raw}」不是有效的日期/时间格式。";
            return false;
        }
        parsed = value;
        return true;
    }

    private static bool ValidateOptionalBool(
        UriRouteCommand cmd,
        string key,
        out bool? parsed,
        out string? errorMessage)
    {
        parsed = null;
        errorMessage = null;
        var raw = cmd.GetParam(key);
        if (string.IsNullOrWhiteSpace(raw)) return true;
        var trimmed = raw.Trim();
        if (trimmed.Equals("true", StringComparison.OrdinalIgnoreCase) || trimmed == "1")
        {
            parsed = true;
            return true;
        }
        if (trimmed.Equals("false", StringComparison.OrdinalIgnoreCase) || trimmed == "0")
        {
            parsed = false;
            return true;
        }
        errorMessage = $"{key} 参数「{raw}」必须是 true/false 或 1/0。";
        return false;
    }

    private static bool IsReservedTasksViewName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        return trimmed.Equals("all", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("completed", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("myday", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("important", StringComparison.OrdinalIgnoreCase) ||
               trimmed is "全部" or "全部任务" or "已完成" or "我的一天" or "重要";
    }

    private sealed class UriCreateTaskDraft
    {
        public string Title { get; init; } = string.Empty;
        public bool IsImportant { get; init; }
        public Guid? FolderId { get; init; }
        public string? NewFolderName { get; init; }
        public string? AliasToSave { get; init; }
        public DateTimeOffset? StartDate { get; init; }
        public DateTimeOffset? PlannedDate { get; init; }
        public DateTimeOffset? Deadline { get; init; }
        public List<string> Steps { get; init; } = [];
        public string Notes { get; init; } = string.Empty;
    }

    private async Task<UriCreateTaskDraft?> ShowUriCreateTaskDialogAsync(UriRouteCommand cmd)
    {
        if (RootContainer.XamlRoot is null) return null;

        var data = App.CurrentApp.DataService;
        var incomingTag = (cmd.GetParam("folder") ?? cmd.GetParam("tag"))?.Trim();
        var aliasTarget = !string.IsNullOrWhiteSpace(incomingTag) ? data.FindFolderByUriAlias(incomingTag) : null;
        var directTarget = aliasTarget is null && !string.IsNullOrWhiteSpace(incomingTag)
            ? data.FindFolderByNameOrId(incomingTag)
            : null;
        bool canCreateNew = !string.IsNullOrWhiteSpace(incomingTag) &&
                            aliasTarget is null &&
                            directTarget is null &&
                            !Guid.TryParse(incomingTag, out _) &&
                            !IsReservedTasksViewName(incomingTag);

        const string createNewTagSentinel = "__create_new__";

        static TextBox MakeBorderlessBox(string text, string placeholder, double fontSize = 14)
        {
            var box = new TextBox
            {
                Style = Ui.S("BorderlessTextBoxStyle"),
                Text = text,
                PlaceholderText = placeholder,
                FontSize = fontSize
            };
            box.Resources["TextControlBackground"] = Ui.TransparentBrush;
            box.Resources["TextControlBackgroundPointerOver"] = Ui.TransparentBrush;
            box.Resources["TextControlBackgroundFocused"] = Ui.TransparentBrush;
            box.Resources["TextControlBorderThemeThickness"] = new Thickness(0);
            box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
            return box;
        }

        // --- Section 1: Title + Important Star ---
        bool isImportant = cmd.GetBoolParam("important");
        var titleBox = MakeBorderlessBox(cmd.GetParam("title")?.Trim() ?? string.Empty, "任务标题", 16);
        titleBox.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        titleBox.TextWrapping = TextWrapping.Wrap;

        var starIcon = Ui.Icon(isImportant ? "\uE735" : "\uE734", isImportant ? "IconStarStyle" : "IconSecondaryStyle", 15);
        var starButton = new Button
        {
            Style = Ui.S("IconButtonStyle"),
            VerticalAlignment = VerticalAlignment.Top,
            Content = starIcon
        };
        ToolTipService.SetToolTip(starButton, "重要");
        void UpdateStarVisual()
        {
            starIcon.Glyph = isImportant ? "\uE735" : "\uE734";
            starIcon.Style = Ui.S(isImportant ? "IconStarStyle" : "IconSecondaryStyle");
        }
        starButton.Click += (_, _) =>
        {
            isImportant = !isImportant;
            UpdateStarVisual();
        };

        var titleErrorText = new TextBlock
        {
            Style = Ui.S("MetaDangerTextStyle"),
            Text = "请输入任务标题",
            Visibility = Visibility.Collapsed
        };
        titleBox.TextChanged += (_, _) =>
        {
            if (titleErrorText.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(titleBox.Text))
            {
                titleErrorText.Visibility = Visibility.Collapsed;
            }
        };

        var titleGrid = new Grid { ColumnSpacing = 8 };
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(titleBox, 0);
        Grid.SetColumn(starButton, 1);
        titleGrid.Children.Add(titleBox);
        titleGrid.Children.Add(starButton);

        var titleCard = new Border
        {
            Style = Ui.S("CardStyle"),
            Padding = new Thickness(12, 10, 10, 10),
            Child = new StackPanel
            {
                Spacing = 6,
                Children = { titleGrid, titleErrorText }
            }
        };

        // --- Section 2: Folder & URI Tag Mapping ---
        var folderCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var noneItem = new ComboBoxItem
        {
            Content = new TextBlock { Text = "无列表", VerticalAlignment = VerticalAlignment.Center },
            Tag = Guid.Empty
        };
        folderCombo.Items.Add(noneItem);

        ComboBoxItem? initialFolderSelection = noneItem;
        var resolvedInitialFolder = aliasTarget ?? directTarget;
        var folders = data.Store.Folders.OrderBy(f => f.SortOrder).ToList();
        foreach (var f in folders)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(Ui.Dot(Ui.FolderColor(f), 8));
            row.Children.Add(new TextBlock { Text = f.Name, VerticalAlignment = VerticalAlignment.Center });
            var item = new ComboBoxItem { Content = row, Tag = f.Id };
            folderCombo.Items.Add(item);
            if (resolvedInitialFolder is not null && f.Id == resolvedInitialFolder.Id)
            {
                initialFolderSelection = item;
            }
        }

        if (canCreateNew)
        {
            var newRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            newRow.Children.Add(Ui.Icon("\uE710", "IconAccentStyle", 12));
            newRow.Children.Add(new TextBlock { Text = $"新建列表「{incomingTag}」", VerticalAlignment = VerticalAlignment.Center });
            folderCombo.Items.Add(new ComboBoxItem { Content = newRow, Tag = createNewTagSentinel });
        }

        folderCombo.SelectedItem = initialFolderSelection;

        TextBlock? folderHintText = null;
        if (aliasTarget is not null && !string.IsNullOrWhiteSpace(incomingTag))
        {
            folderHintText = new TextBlock
            {
                Text = $"由标签「{incomingTag}」自动映射",
                Style = Ui.S("MetaTextStyle"),
                TextWrapping = TextWrapping.Wrap
            };
        }
        else if (directTarget is not null && !string.IsNullOrWhiteSpace(incomingTag))
        {
            folderHintText = new TextBlock
            {
                Text = $"匹配已有列表「{directTarget.Name}」",
                Style = Ui.S("MetaTextStyle"),
                TextWrapping = TextWrapping.Wrap
            };
        }
        else if (canCreateNew)
        {
            folderHintText = new TextBlock
            {
                Text = $"未匹配到标签「{incomingTag}」的映射（默认无列表）",
                Style = Ui.S("MetaTextStyle"),
                TextWrapping = TextWrapping.Wrap
            };
        }

        CheckBox? rememberAliasCheck = null;
        bool hasAutoCheckedRemember = false;
        if (canCreateNew)
        {
            rememberAliasCheck = new CheckBox
            {
                Content = $"记住映射：以后标签「{incomingTag}」自动归入所选列表",
                FontSize = 12.5,
                Visibility = Visibility.Collapsed,
                IsChecked = false
            };

            folderCombo.SelectionChanged += (_, _) =>
            {
                if (folderCombo.SelectedItem is ComboBoxItem ci && ci.Tag is Guid selectedGuid && selectedGuid != Guid.Empty)
                {
                    rememberAliasCheck.Visibility = Visibility.Visible;
                    if (!hasAutoCheckedRemember)
                    {
                        hasAutoCheckedRemember = true;
                        rememberAliasCheck.IsChecked = true;
                    }
                }
                else
                {
                    rememberAliasCheck.Visibility = Visibility.Collapsed;
                }
            };
        }

        var folderRow = new Grid { ColumnSpacing = 10 };
        folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var folderIcon = Ui.Icon("\uE8FD", "IconSecondaryStyle", 14);
        var folderLabel = new TextBlock
        {
            Text = "列表",
            Width = 34,
            FontSize = 13,
            Foreground = Application.Current.Resources["TextFillColorSecondaryBrush"] as Brush,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(folderIcon, 0);
        Grid.SetColumn(folderLabel, 1);
        Grid.SetColumn(folderCombo, 2);
        folderRow.Children.Add(folderIcon);
        folderRow.Children.Add(folderLabel);
        folderRow.Children.Add(folderCombo);

        var folderCardStack = new StackPanel { Spacing = 8 };
        folderCardStack.Children.Add(folderRow);
        if (folderHintText is not null) folderCardStack.Children.Add(folderHintText);
        if (rememberAliasCheck is not null) folderCardStack.Children.Add(rememberAliasCheck);
        var folderCard = new Border
        {
            Style = Ui.S("CardStyle"),
            Padding = new Thickness(12, 10, 12, 10),
            Child = folderCardStack
        };

        // --- Section 3: Schedule & Dates ---
        var initStart = cmd.GetDateTimeOffsetParam("start");
        var initPlanned = cmd.GetDateTimeOffsetParam("planned");
        var initDdl = cmd.GetDateTimeOffsetParam("ddl");

        bool suppressDateEvents = false;
        var todayLocalDate = DateOnly.FromDateTime(DateTime.Now);
        bool initInMyDay = initPlanned.HasValue &&
                           DateOnly.FromDateTime(initPlanned.Value.LocalDateTime) == todayLocalDate;

        var myDayToggle = new ToggleSwitch
        {
            MinWidth = 0,
            OnContent = string.Empty,
            OffContent = string.Empty,
            IsOn = initInMyDay
        };
        var myDayRow = new Grid { ColumnSpacing = 10, Padding = new Thickness(12, 8, 12, 8) };
        myDayRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        myDayRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        myDayRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sunIcon = new FontIcon
        {
            FontFamily = Application.Current.Resources["SymbolThemeFontFamily"] as FontFamily,
            Glyph = "\uE706",
            FontSize = 15,
            Foreground = Ui.Brush(Windows.UI.Color.FromArgb(255, 0xE3, 0x9A, 0x0B)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var myDayText = new TextBlock { Text = "我的一天", VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(sunIcon, 0);
        Grid.SetColumn(myDayText, 1);
        Grid.SetColumn(myDayToggle, 2);
        myDayRow.Children.Add(sunIcon);
        myDayRow.Children.Add(myDayText);
        myDayRow.Children.Add(myDayToggle);

        // Start Date + Time
        var startDatePicker = new CalendarDatePicker
        {
            PlaceholderText = "开始日期（默认今天）",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Date = initStart
        };
        var startTimePicker = new TimePicker
        {
            Margin = new Thickness(64, 0, 0, 0),
            ClockIdentifier = "24HourClock",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Time = initStart?.LocalDateTime.TimeOfDay ?? TimeSpan.Zero,
            Visibility = initStart.HasValue ? Visibility.Visible : Visibility.Collapsed
        };
        startDatePicker.DateChanged += (_, args) =>
        {
            startTimePicker.Visibility = args.NewDate.HasValue ? Visibility.Visible : Visibility.Collapsed;
        };
        var clearStartBtn = Ui.IconButton("\uE894", "清除", () =>
        {
            startDatePicker.Date = null;
            startTimePicker.Visibility = Visibility.Collapsed;
        }, "IconSecondaryStyle", 12);

        var startDateGrid = new Grid { ColumnSpacing = 8 };
        startDateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        startDateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        startDateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        startDateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var startIcon = Ui.Icon("\uE823", "IconSecondaryStyle", 14);
        var startLabel = new TextBlock
        {
            Text = "开始",
            Width = 34,
            FontSize = 13,
            Foreground = Application.Current.Resources["TextFillColorSecondaryBrush"] as Brush,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(startIcon, 0);
        Grid.SetColumn(startLabel, 1);
        Grid.SetColumn(startDatePicker, 2);
        Grid.SetColumn(clearStartBtn, 3);
        startDateGrid.Children.Add(startIcon);
        startDateGrid.Children.Add(startLabel);
        startDateGrid.Children.Add(startDatePicker);
        startDateGrid.Children.Add(clearStartBtn);

        var startSection = new StackPanel
        {
            Padding = new Thickness(12, 10, 12, 10),
            Spacing = 8,
            Children = { startDateGrid, startTimePicker }
        };

        // Planned Date
        var plannedDatePicker = new CalendarDatePicker
        {
            PlaceholderText = "排期日期（留空进入待排期）",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Date = initPlanned
        };
        var clearPlannedBtn = Ui.IconButton("\uE894", "清除", () =>
        {
            plannedDatePicker.Date = null;
        }, "IconSecondaryStyle", 12);

        myDayToggle.Toggled += (_, _) =>
        {
            if (suppressDateEvents) return;
            suppressDateEvents = true;
            try
            {
                plannedDatePicker.Date = myDayToggle.IsOn
                    ? new DateTimeOffset(DateTime.Now.Date)
                    : null;
            }
            finally
            {
                suppressDateEvents = false;
            }
        };
        plannedDatePicker.DateChanged += (_, args) =>
        {
            if (suppressDateEvents) return;
            suppressDateEvents = true;
            try
            {
                myDayToggle.IsOn = args.NewDate.HasValue &&
                                   DateOnly.FromDateTime(args.NewDate.Value.LocalDateTime) == DateOnly.FromDateTime(DateTime.Now);
            }
            finally
            {
                suppressDateEvents = false;
            }
        };

        var plannedRow = new Grid { ColumnSpacing = 8, Padding = new Thickness(12, 10, 12, 10) };
        plannedRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        plannedRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        plannedRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        plannedRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var plannedIcon = Ui.Icon("\uE8BF", "IconSecondaryStyle", 14);
        var plannedLabel = new TextBlock
        {
            Text = "排期",
            Width = 34,
            FontSize = 13,
            Foreground = Application.Current.Resources["TextFillColorSecondaryBrush"] as Brush,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(plannedIcon, 0);
        Grid.SetColumn(plannedLabel, 1);
        Grid.SetColumn(plannedDatePicker, 2);
        Grid.SetColumn(clearPlannedBtn, 3);
        plannedRow.Children.Add(plannedIcon);
        plannedRow.Children.Add(plannedLabel);
        plannedRow.Children.Add(plannedDatePicker);
        plannedRow.Children.Add(clearPlannedBtn);

        // Deadline Date + Time
        var ddlDatePicker = new CalendarDatePicker
        {
            PlaceholderText = "截止日期",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Date = initDdl
        };
        var ddlTimePicker = new TimePicker
        {
            Margin = new Thickness(64, 0, 0, 0),
            ClockIdentifier = "24HourClock",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Time = initDdl?.LocalDateTime.TimeOfDay ?? new TimeSpan(23, 59, 0),
            Visibility = initDdl.HasValue ? Visibility.Visible : Visibility.Collapsed
        };
        ddlDatePicker.DateChanged += (_, args) =>
        {
            ddlTimePicker.Visibility = args.NewDate.HasValue ? Visibility.Visible : Visibility.Collapsed;
        };
        var clearDdlBtn = Ui.IconButton("\uE894", "清除", () =>
        {
            ddlDatePicker.Date = null;
            ddlTimePicker.Visibility = Visibility.Collapsed;
        }, "IconSecondaryStyle", 12);

        var ddlDateGrid = new Grid { ColumnSpacing = 8 };
        ddlDateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ddlDateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ddlDateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ddlDateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var ddlIcon = Ui.Icon("\uE787", "IconSecondaryStyle", 14);
        var ddlLabel = new TextBlock
        {
            Text = "截止",
            Width = 34,
            FontSize = 13,
            Foreground = Application.Current.Resources["TextFillColorSecondaryBrush"] as Brush,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(ddlIcon, 0);
        Grid.SetColumn(ddlLabel, 1);
        Grid.SetColumn(ddlDatePicker, 2);
        Grid.SetColumn(clearDdlBtn, 3);
        ddlDateGrid.Children.Add(ddlIcon);
        ddlDateGrid.Children.Add(ddlLabel);
        ddlDateGrid.Children.Add(ddlDatePicker);
        ddlDateGrid.Children.Add(clearDdlBtn);

        var ddlSection = new StackPanel
        {
            Padding = new Thickness(12, 10, 12, 10),
            Spacing = 8,
            Children = { ddlDateGrid, ddlTimePicker }
        };

        var datesCard = new Border
        {
            Style = Ui.S("CardStyle"),
            Padding = new Thickness(0),
            Child = new StackPanel
            {
                Children =
                {
                    myDayRow,
                    new Border { Style = Ui.S("DividerStyle") },
                    startSection,
                    new Border { Style = Ui.S("DividerStyle") },
                    plannedRow,
                    new Border { Style = Ui.S("DividerStyle") },
                    ddlSection
                }
            }
        };

        // --- Section 4: Steps ---
        var stepList = cmd.GetStepsParam("steps");
        var stepsPanel = new StackPanel { Spacing = 4 };
        var stepsCountText = new TextBlock { Style = Ui.S("CountTextStyle") };

        void RebuildStepsUi()
        {
            stepsPanel.Children.Clear();
            stepsCountText.Text = stepList.Count > 0 ? $"{stepList.Count} 项" : string.Empty;

            for (int i = 0; i < stepList.Count; i++)
            {
                int idx = i;
                var bullet = Ui.Dot(Ui.UnassignedDotColor, 6);
                var stepBox = MakeBorderlessBox(stepList[idx], "步骤内容", 13);
                stepBox.Padding = new Thickness(4, 3, 4, 3);
                stepBox.VerticalAlignment = VerticalAlignment.Center;
                stepBox.TextChanged += (_, _) =>
                {
                    if (idx < stepList.Count) stepList[idx] = stepBox.Text;
                };
                stepBox.KeyDown += (_, args) =>
                {
                    if (args.Key == VirtualKey.Enter)
                    {
                        args.Handled = true;
                    }
                };

                var removeBtn = Ui.IconButton("\uE711", "删除步骤", () =>
                {
                    if (idx < stepList.Count)
                    {
                        stepList.RemoveAt(idx);
                        RebuildStepsUi();
                    }
                }, "IconSecondaryStyle", 11);
                removeBtn.Width = 24;
                removeBtn.Height = 24;
                removeBtn.Opacity = 0.7;

                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(bullet, 0);
                Grid.SetColumn(stepBox, 1);
                Grid.SetColumn(removeBtn, 2);
                row.Children.Add(bullet);
                row.Children.Add(stepBox);
                row.Children.Add(removeBtn);

                stepsPanel.Children.Add(row);
            }
        }
        RebuildStepsUi();

        var addStepBox = MakeBorderlessBox(string.Empty, "添加步骤", 13);
        void CommitNewStep()
        {
            var val = addStepBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(val)) return;
            stepList.Add(val);
            addStepBox.Text = string.Empty;
            RebuildStepsUi();
            addStepBox.Focus(FocusState.Programmatic);
        }
        addStepBox.KeyDown += (_, args) =>
        {
            if (args.Key == VirtualKey.Enter)
            {
                args.Handled = true;
                CommitNewStep();
            }
        };
        var addStepBtn = Ui.IconButton("\uE73E", "添加步骤", CommitNewStep, "IconAccentStyle", 12);
        addStepBtn.Width = 26;
        addStepBtn.Height = 26;

        var addStepRow = new Grid { ColumnSpacing = 8 };
        addStepRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        addStepRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        addStepRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var addStepIcon = Ui.Icon("\uE710", "IconAccentStyle", 13);
        Grid.SetColumn(addStepIcon, 0);
        Grid.SetColumn(addStepBox, 1);
        Grid.SetColumn(addStepBtn, 2);
        addStepRow.Children.Add(addStepIcon);
        addStepRow.Children.Add(addStepBox);
        addStepRow.Children.Add(addStepBtn);

        var stepsHeader = new Grid();
        stepsHeader.Children.Add(new TextBlock
        {
            Text = "步骤",
            FontSize = 12.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Application.Current.Resources["TextFillColorSecondaryBrush"] as Brush,
            VerticalAlignment = VerticalAlignment.Center
        });
        stepsCountText.HorizontalAlignment = HorizontalAlignment.Right;
        stepsCountText.VerticalAlignment = VerticalAlignment.Center;
        stepsHeader.Children.Add(stepsCountText);

        var stepsCard = new Border
        {
            Style = Ui.S("CardStyle"),
            Padding = new Thickness(12, 10, 12, 10),
            Child = new StackPanel
            {
                Spacing = 8,
                Children = { stepsHeader, stepsPanel, addStepRow }
            }
        };

        // --- Section 5: Notes ---
        var notesBox = MakeBorderlessBox(cmd.GetParam("notes")?.Trim() ?? string.Empty, "备注", 13.5);
        notesBox.AcceptsReturn = true;
        notesBox.TextWrapping = TextWrapping.Wrap;
        notesBox.MinHeight = 84;
        notesBox.MaxHeight = 160;
        var notesCard = new Border
        {
            Style = Ui.S("CardStyle"),
            Padding = new Thickness(10),
            Child = notesBox
        };

        // --- Section 6: Collapsible Raw URI ---
        var rawUriExpander = new Expander
        {
            Header = "查看原始 URI",
            IsExpanded = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = BuildRawUriBox(cmd.RawUri)
        };

        var formStack = new StackPanel
        {
            Spacing = 10,
            MinWidth = 420,
            MaxWidth = 480,
            Children =
            {
                titleCard,
                folderCard,
                datesCard,
                stepsCard,
                notesCard,
                rawUriExpander
            }
        };
        FontHelper.ApplyCurrentFontTo(formStack);

        var scroll = new ScrollViewer
        {
            MaxHeight = 520,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 12, 0),
            Content = formStack
        };

        var dialog = new ContentDialog
        {
            XamlRoot = RootContainer.XamlRoot,
            RequestedTheme = RootContainer.ActualTheme,
            Title = "新建任务",
            Content = scroll,
            PrimaryButtonText = "添加任务",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        UriCreateTaskDraft? draft = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var title = titleBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                titleErrorText.Visibility = Visibility.Visible;
                args.Cancel = true;
                titleBox.Focus(FocusState.Programmatic);
                return;
            }

            // Include any pending step typed in the input box
            var pendingStep = addStepBox.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(pendingStep))
            {
                stepList.Add(pendingStep);
            }

            Guid? selectedFolderId = null;
            string? newFolderName = null;
            string? aliasToSave = null;
            if (folderCombo.SelectedItem is ComboBoxItem ci)
            {
                if (ci.Tag is Guid gid && gid != Guid.Empty)
                {
                    selectedFolderId = gid;
                    if (canCreateNew && rememberAliasCheck?.IsChecked == true && !string.IsNullOrWhiteSpace(incomingTag))
                    {
                        aliasToSave = incomingTag;
                    }
                }
                else if (ci.Tag is string s && s == createNewTagSentinel && !string.IsNullOrWhiteSpace(incomingTag))
                {
                    newFolderName = incomingTag;
                }
            }

            DateTimeOffset? finalStart = startDatePicker.Date.HasValue
                ? new DateTimeOffset(startDatePicker.Date.Value.Date + startTimePicker.Time)
                : null;
            DateTimeOffset? finalPlanned = plannedDatePicker.Date;
            DateTimeOffset? finalDdl = ddlDatePicker.Date.HasValue
                ? new DateTimeOffset(ddlDatePicker.Date.Value.Date + ddlTimePicker.Time)
                : null;

            draft = new UriCreateTaskDraft
            {
                Title = title,
                IsImportant = isImportant,
                FolderId = selectedFolderId,
                NewFolderName = newFolderName,
                AliasToSave = aliasToSave,
                StartDate = finalStart,
                PlannedDate = finalPlanned,
                Deadline = finalDdl,
                Steps = stepList
                    .Select(s => s?.Trim() ?? string.Empty)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .ToList(),
                Notes = notesBox.Text?.Trim() ?? string.Empty
            };
        };

        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary ? draft : null;
    }

    private void ExecuteCreateTaskDraft(UriCreateTaskDraft draft)
    {
        var data = App.CurrentApp.DataService;
        Guid? finalFolderId = draft.FolderId;

        if (!string.IsNullOrWhiteSpace(draft.NewFolderName))
        {
            var createdFolder = data.AddFolder(draft.NewFolderName);
            finalFolderId = createdFolder.Id;
        }
        else if (finalFolderId.HasValue && !string.IsNullOrWhiteSpace(draft.AliasToSave))
        {
            data.UpsertUriFolderAlias(draft.AliasToSave, finalFolderId.Value);
        }

        var created = data.AddTask(
            title: draft.Title,
            folderId: finalFolderId,
            startDate: draft.StartDate,
            plannedDate: draft.PlannedDate,
            deadline: draft.Deadline,
            notes: draft.Notes,
            isImportant: draft.IsImportant,
            steps: draft.Steps);

        var targetFolderName = finalFolderId.HasValue ? data.GetFolderName(finalFolderId.Value) : null;
        NavigateToTag("tasks", string.IsNullOrWhiteSpace(targetFolderName) ? "all" : targetFolderName);
        ShowBanner("已创建任务", created.Title, InfoBarSeverity.Success);
    }

    private async Task ShowUriErrorDialogAsync(string reason, string rawUri)
    {
        if (RootContainer.XamlRoot is null) return;

        var content = new StackPanel { Spacing = 10, MinWidth = 360, MaxWidth = 460 };
        content.Children.Add(new TextBlock
        {
            Text = reason,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 21
        });
        content.Children.Add(BuildRawUriBox(rawUri));

        var dialog = new ContentDialog
        {
            XamlRoot = RootContainer.XamlRoot,
            RequestedTheme = RootContainer.ActualTheme,
            Title = "URI 执行失败",
            Content = WrapUriDialogScroll(content),
            CloseButtonText = "确定",
            DefaultButton = ContentDialogButton.Close
        };

        await dialog.ShowAsync();
    }

    private static ScrollViewer WrapUriDialogScroll(UIElement content) => new()
    {
        MaxHeight = 420,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Padding = new Thickness(0, 0, 12, 0),
        Content = content
    };

    private static Border BuildRawUriBox(string rawUri) => new()
    {
        Style = Ui.S("ChipBorderStyle"),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(10, 8, 10, 8),
        Child = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(rawUri) ? "(空 URI)" : rawUri.Trim(),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            LineHeight = 18,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        }
    };

    private void ExecuteValidatedUri(UriRouteCommand cmd)
    {
        var data = App.CurrentApp.DataService;
        var timer = App.CurrentApp.FocusTimerService;

        switch (cmd.Action)
        {
            case UriRouteAction.OpenTasks:
            {
                var folderParam = cmd.GetParam("folder") ?? cmd.GetParam("tag");
                if (string.IsNullOrWhiteSpace(folderParam))
                {
                    NavigateToTag("tasks");
                    ShowBanner("项目清单", "已打开项目清单", InfoBarSeverity.Success);
                    break;
                }

                var folder = data.FindFolderForUri(folderParam);
                if (folder is not null)
                {
                    NavigateToTag("tasks", folder.Name);
                    ShowBanner("项目清单", folder.Name, InfoBarSeverity.Success);
                }
                else if (IsReservedTasksViewName(folderParam))
                {
                    NavigateToTag("tasks", folderParam.Trim());
                    ShowBanner("项目清单", folderParam.Trim(), InfoBarSeverity.Success);
                }
                else
                {
                    NavigateToTag("tasks", "all");
                    ShowBanner("项目清单", $"未找到标签「{folderParam.Trim()}」的映射，已打开全部任务", InfoBarSeverity.Informational);
                }
                break;
            }

            case UriRouteAction.CreateTask:
            {
                var title = cmd.GetParam("title")!;
                var folderParam = cmd.GetParam("folder") ?? cmd.GetParam("tag");
                var folder = data.FindOrCreateFolderForUri(folderParam);
                var rawEstimate = cmd.GetParam("estimate") ?? cmd.GetParam("duration");
                int? estMins = int.TryParse(rawEstimate, out var parsedEst) && parsedEst > 0 ? parsedEst : null;
                var created = data.AddTask(
                    title: title,
                    folderId: folder?.Id,
                    startDate: cmd.GetDateTimeOffsetParam("start"),
                    plannedDate: cmd.GetDateTimeOffsetParam("planned"),
                    deadline: cmd.GetDateTimeOffsetParam("ddl"),
                    notes: cmd.GetParam("notes"),
                    isImportant: cmd.GetBoolParam("important"),
                    steps: cmd.GetStepsParam("steps"),
                    estimatedDurationMinutes: estMins);

                NavigateToTag("tasks", folder?.Name ?? "all");
                ShowBanner("已创建任务", created.Title, InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.CompleteTask:
            {
                var taskId = cmd.GetGuidParam("id")!.Value;
                if (data.ToggleTaskCompleted(taskId, forceValue: true))
                {
                    ShowBanner("已完成", taskId.ToString(), InfoBarSeverity.Success);
                }
                else
                {
                    throw new InvalidOperationException($"未能完成任务 {taskId}。");
                }
                break;
            }

            case UriRouteAction.OpenSchedule:
            {
                var dt = cmd.GetDateTimeOffsetParam("date");
                DateOnly? targetDate = dt.HasValue ? DateOnly.FromDateTime(dt.Value.LocalDateTime) : null;
                NavigateToTag("schedule", targetDate);
                ShowBanner("时间安排", targetDate?.ToString("yyyy-MM-dd") ?? "今天", InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.OpenFocus:
            {
                var taskId = cmd.GetGuidParam("taskId");
                if (taskId.HasValue)
                {
                    timer.SetFocusTask(taskId.Value);
                }

                var minutes = cmd.GetIntParam("minutes");
                if (minutes.HasValue)
                {
                    timer.SetCustomMinutesForCurrentPhase(minutes.Value);
                }

                if (cmd.Parameters.ContainsKey("topmost"))
                {
                    App.CurrentApp.SetMiniTimerVisible(cmd.GetBoolParam("topmost"));
                }

                NavigateToTag("focus");

                if (cmd.GetBoolParam("autostart"))
                {
                    bool? fullscreenOverride = cmd.Parameters.ContainsKey("fullscreen")
                        ? cmd.GetBoolParam("fullscreen")
                        : null;
                    timer.Start(fullscreenOverride);
                }

                ShowBanner("专注模式", cmd.RawUri, InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.OpenDeadline:
            {
                var dt = cmd.GetDateTimeOffsetParam("week");
                DateOnly? weekDate = dt.HasValue ? DateOnly.FromDateTime(dt.Value.LocalDateTime) : null;
                NavigateToTag("deadline", weekDate);
                ShowBanner("Deadline", cmd.RawUri, InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.OpenSettings:
                NavigateToTag("settings");
                ShowBanner("设置", "已打开设置页面", InfoBarSeverity.Success);
                break;
        }
    }

    private void TitleTimerCapsuleButton_Click(object sender, RoutedEventArgs e)
    {
        NavigateToTag("focus");
    }

    public void CheckDateRollover()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (today == _lastKnownDate) return;

        _lastKnownDate = today;
        App.CurrentApp.FocusTimerService.CheckDateRollover();
        UpdateDeadlineCapsules();

        if (GlobalDetailOverlay.Visibility == Visibility.Visible && ActiveDetailTaskId.HasValue)
        {
            GlobalDetailDrawer.LoadTask(ActiveDetailTaskId.Value);
        }

        CurrentDateChanged?.Invoke(this, today);
    }

    private void UpdateTimerCapsule()
    {
        var timer = App.CurrentApp.FocusTimerService;
        bool midSession = timer.IsRunning ||
                          (timer.Remaining < timer.TotalDuration && timer.Remaining > TimeSpan.Zero) ||
                          (timer.Mode == TimerMode.CustomPlan && timer.CurrentSegmentIndex > 0);
        bool show = midSession && !timer.IsForcedFullscreenLocked;

        bool wasShown = _timerCapsuleShown;
        _timerCapsuleShown = show;

        if (show)
        {
            bool isWork = !timer.IsCurrentSegmentBreak;
            if (_lastCapsuleIsWork != isWork)
            {
                TitleTimerCapsuleBorder.Style = Ui.S(isWork ? "FocusCapsuleStyle" : "BreakCapsuleStyle");
                TitleTimerIcon.Style = Ui.S(isWork ? "IconFocusStyle" : "IconSuccessStyle");
                TitleTimerText.Style = Ui.S(isWork ? "TitleTimerFocusTextStyle" : "TitleTimerBreakTextStyle");
                _lastCapsuleIsWork = isWork;
            }

            TitleTimerText.Text = timer.FormattedPrimaryCountdown;
            TitleTimerStateText.Text = "已暂停";
            TitleTimerStateText.Visibility = timer.IsRunning ? Visibility.Collapsed : Visibility.Visible;

            if (!wasShown || TitleTimerCapsuleButton.Visibility != Visibility.Visible)
            {
                TitleTimerCapsuleButton.Visibility = Visibility.Visible;
                MotionHelper.PlaySlideFadeIn(
                    TitleTimerCapsuleButton,
                    offsetY: -4,
                    durationMs: 160,
                    fromOpacity: 0.0,
                    fromScale: 0.94f,
                    onCompleted: UpdateTitleBarPassthrough);
                DispatcherQueue.TryEnqueue(UpdateTitleBarPassthrough);
            }
        }
        else if (wasShown && TitleTimerCapsuleButton.Visibility == Visibility.Visible)
        {
            MotionHelper.PlaySlideFadeOut(
                TitleTimerCapsuleButton,
                offsetY: -4,
                durationMs: 140,
                toScale: 0.94f,
                onCompleted: () =>
                {
                    if (!_timerCapsuleShown)
                    {
                        TitleTimerCapsuleButton.Visibility = Visibility.Collapsed;
                        UpdateTitleBarPassthrough();
                    }
                });
        }
        else if (TitleTimerCapsuleButton.Visibility != Visibility.Collapsed)
        {
            TitleTimerCapsuleButton.Visibility = Visibility.Collapsed;
            DispatcherQueue.TryEnqueue(UpdateTitleBarPassthrough);
        }

        SyncTimerIconBreathing();
    }

    private void SyncTimerIconBreathing()
    {
        var timer = App.CurrentApp.FocusTimerService;
        bool shouldBreathe = TitleTimerCapsuleButton.Visibility == Visibility.Visible &&
                             timer.IsRunning &&
                             Ui.AnimationsEnabled;
        if (shouldBreathe == _isTimerIconBreathing) return;
        _isTimerIconBreathing = shouldBreathe;

        if (shouldBreathe)
        {
            _timerIconBreathSb?.Stop();
            _timerIconBreathSb = MotionHelper.StartBreathingOpacity(TitleTimerIcon, minOpacity: 0.42, halfCycleMs: 950);
        }
        else
        {
            StopTimerIconBreathing();
        }
    }

    private void StopTimerIconBreathing()
    {
        _isTimerIconBreathing = false;
        _timerIconBreathSb?.Stop();
        _timerIconBreathSb = null;
        TitleTimerIcon.Opacity = 1.0;
    }

    private void OnDataServiceChangedForTitleBar(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(UpdateDeadlineCapsules);
    }

    private static (List<TaskItem> Overdue, List<TaskItem> Imminent) GetDeadlineAlertTasks()
    {
        var now = DateTimeOffset.Now;
        var threshold = TimeSpan.FromHours(2.5);
        var overdue = new List<TaskItem>();
        var imminent = new List<TaskItem>();

        foreach (var task in App.CurrentApp.DataService.Store.Tasks)
        {
            if (task.IsCompleted || !task.Deadline.HasValue) continue;
            var rem = task.Deadline.Value - now;
            if (rem <= TimeSpan.Zero)
            {
                overdue.Add(task);
            }
            else if (rem <= threshold)
            {
                imminent.Add(task);
            }
        }

        overdue.Sort((a, b) => a.Deadline!.Value.CompareTo(b.Deadline!.Value));
        imminent.Sort((a, b) => a.Deadline!.Value.CompareTo(b.Deadline!.Value));
        return (overdue, imminent);
    }

    private void UpdateDeadlineCapsules()
    {
        var (overdue, imminent) = GetDeadlineAlertTasks();
        bool locked = App.CurrentApp.FocusTimerService.IsForcedFullscreenLocked;

        bool showOverdue = overdue.Count > 0 && !locked;
        bool showImminent = imminent.Count > 0 && !locked;

        bool wasOverdue = _overdueCapsuleShown;
        bool wasImminent = _imminentCapsuleShown;
        _overdueCapsuleShown = showOverdue;
        _imminentCapsuleShown = showImminent;

        var overdueText = showOverdue ? $"{overdue.Count} 个任务已逾期" : string.Empty;
        var imminentText = showImminent ? $"{imminent.Count} 个任务即将截止" : string.Empty;

        bool textChanged = !string.Equals(_lastOverdueText, overdueText, StringComparison.Ordinal) ||
                           !string.Equals(_lastImminentText, imminentText, StringComparison.Ordinal);

        if (showOverdue)
        {
            TitleOverdueDdlText.Text = overdueText;
            if (!wasOverdue || TitleOverdueDdlButton.Visibility != Visibility.Visible)
            {
                TitleOverdueDdlButton.Visibility = Visibility.Visible;
                MotionHelper.PlaySlideFadeIn(
                    TitleOverdueDdlButton,
                    offsetY: -4,
                    durationMs: 160,
                    fromOpacity: 0.0,
                    fromScale: 0.94f,
                    onCompleted: UpdateTitleBarPassthrough);
                DispatcherQueue.TryEnqueue(UpdateTitleBarPassthrough);
            }
        }
        else if (wasOverdue && TitleOverdueDdlButton.Visibility == Visibility.Visible)
        {
            MotionHelper.PlaySlideFadeOut(
                TitleOverdueDdlButton,
                offsetY: -4,
                durationMs: 140,
                toScale: 0.94f,
                onCompleted: () =>
                {
                    if (!_overdueCapsuleShown)
                    {
                        TitleOverdueDdlButton.Visibility = Visibility.Collapsed;
                        UpdateTitleBarPassthrough();
                    }
                });
        }
        else if (TitleOverdueDdlButton.Visibility != Visibility.Collapsed)
        {
            TitleOverdueDdlButton.Visibility = Visibility.Collapsed;
            DispatcherQueue.TryEnqueue(UpdateTitleBarPassthrough);
        }

        if (showImminent)
        {
            TitleImminentDdlText.Text = imminentText;
            if (!wasImminent || TitleImminentDdlButton.Visibility != Visibility.Visible)
            {
                TitleImminentDdlButton.Visibility = Visibility.Visible;
                MotionHelper.PlaySlideFadeIn(
                    TitleImminentDdlButton,
                    offsetY: -4,
                    durationMs: 160,
                    fromOpacity: 0.0,
                    fromScale: 0.94f,
                    onCompleted: UpdateTitleBarPassthrough);
                DispatcherQueue.TryEnqueue(UpdateTitleBarPassthrough);
            }
        }
        else if (wasImminent && TitleImminentDdlButton.Visibility == Visibility.Visible)
        {
            MotionHelper.PlaySlideFadeOut(
                TitleImminentDdlButton,
                offsetY: -4,
                durationMs: 140,
                toScale: 0.94f,
                onCompleted: () =>
                {
                    if (!_imminentCapsuleShown)
                    {
                        TitleImminentDdlButton.Visibility = Visibility.Collapsed;
                        UpdateTitleBarPassthrough();
                    }
                });
        }
        else if (TitleImminentDdlButton.Visibility != Visibility.Collapsed)
        {
            TitleImminentDdlButton.Visibility = Visibility.Collapsed;
            DispatcherQueue.TryEnqueue(UpdateTitleBarPassthrough);
        }

        _lastOverdueText = overdueText;
        _lastImminentText = imminentText;

        if (textChanged)
        {
            DispatcherQueue.TryEnqueue(UpdateTitleBarPassthrough);
        }
    }

    private void OverdueDdlFlyout_Opening(object? sender, object e)
    {
        var (overdue, _) = GetDeadlineAlertTasks();
        PopulateDeadlineAlertFlyout(
            OverdueDdlListPanel,
            OverdueDdlFlyout,
            overdue,
            "当前没有已逾期的任务",
            isOverdue: true);
    }

    private void ImminentDdlFlyout_Opening(object? sender, object e)
    {
        var (_, imminent) = GetDeadlineAlertTasks();
        PopulateDeadlineAlertFlyout(
            ImminentDdlListPanel,
            ImminentDdlFlyout,
            imminent,
            "当前没有 2.5 小时内截止的任务",
            isOverdue: false);
    }

    private void PopulateDeadlineAlertFlyout(
        StackPanel listPanel,
        Flyout flyout,
        List<TaskItem> tasks,
        string emptyText,
        bool isOverdue)
    {
        listPanel.Children.Clear();
        var data = App.CurrentApp.DataService;
        if (tasks.Count == 0)
        {
            listPanel.Children.Add(new TextBlock
            {
                Text = emptyText,
                Style = Ui.S("MetaTextStyle")
            });
            UpdateDeadlineCapsules();
            return;
        }

        string metaStyle = isOverdue ? "MetaDangerTextStyle" : "MetaWarningTextStyle";
        foreach (var task in tasks)
        {
            var capturedId = task.Id;
            var folder = data.GetFolderById(task.FolderId);
            var ddl = task.Deadline!.Value;

            var rowGrid = new Grid { ColumnSpacing = 8 };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = Ui.Dot(folder is not null ? Ui.FolderColor(folder) : Ui.UnassignedDotColor, 8);
            var textStack = new StackPanel { Spacing = 2 };
            textStack.Children.Add(new TextBlock
            {
                Text = task.Title,
                Style = Ui.S("TaskTitleStyle"),
                FontSize = 13
            });

            var timeText = isOverdue
                ? $"截止 {Ui.RelativeDateTimeText(ddl)}"
                : $"截止 {ddl.ToLocalTime():HH:mm}";
            var metaLine = folder is not null
                ? $"{folder.Name} · {timeText} · {Ui.RemainingDescription(task)}"
                : $"{timeText} · {Ui.RemainingDescription(task)}";
            textStack.Children.Add(new TextBlock
            {
                Text = metaLine,
                Style = Ui.S(metaStyle),
                FontSize = 11.5
            });

            var chevron = Ui.Icon("\uE76C", "IconSecondaryStyle", 11);
            chevron.VerticalAlignment = VerticalAlignment.Center;

            Grid.SetColumn(dot, 0);
            Grid.SetColumn(textStack, 1);
            Grid.SetColumn(chevron, 2);
            rowGrid.Children.Add(dot);
            rowGrid.Children.Add(textStack);
            rowGrid.Children.Add(chevron);

            var itemBtn = new Button
            {
                Style = Ui.S("GhostButtonStyle"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(8, 6, 8, 6),
                Content = rowGrid
            };
            MotionHelper.AttachPressFeedback(itemBtn, 0.98f);
            itemBtn.Click += (_, _) =>
            {
                flyout.Hide();
                OpenTaskDetail(capturedId);
            };
            listPanel.Children.Add(itemBtn);
        }

        FontHelper.ApplyCurrentFontTo(listPanel);
    }

    private void OnSyncStatusChangedForLock(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdatePresenceIndicator();
            if (ForcedFullscreenOverlay.Visibility == Visibility.Visible)
            {
                UpdateLockMobileHint();
            }
        });
    }

    private void OnFocusTimerStateChanged(object? sender, EventArgs e)
    {
        UpdateTimerCapsule();
        if (ForcedFullscreenOverlay.Visibility == Visibility.Visible)
        {
            RefreshLockOverlayUi();
        }
    }

    private void OnForcedFullscreenLockChanged(object? sender, bool isLocked)
    {
        if (isLocked) CloseTaskDetail();

        int token = ++_lockOverlayToken;
        _lockOverlayStoryboard?.Stop();

        if (isLocked)
        {
            WindowHelper.SetFullScreen(this, true);
            ForcedFullscreenOverlay.Opacity = 1.0;
            MotionHelper.AnimateScale(ForcedFullscreenOverlay, 1.0f, 0);
            ForcedFullscreenOverlay.Visibility = Visibility.Visible;
            UpdateTimerCapsule();
            UpdateDeadlineCapsules();

            _keyboardBlocker.Enable();
            UpdateLockClock();
            _lockClockTimer.Start();
            _lockPinFailedAttempts = 0;
            LockUnlockCardHost.Visibility = Visibility.Collapsed;
            UnlockPinInput.Clear();
            SetUnlockFeedback(string.Empty, isError: false);
            UpdateLockMobileHint();
            _lastLockIsRunning = null;
            _lastLockSegmentIndex = null;
            _lastLockShowTotalRemaining = null;
            _lastLockPresetId = null;
            RefreshLockOverlayUi();
            SyncLockRingBreathing();
            DispatcherQueue.TryEnqueue(() =>
            {
                FontHelper.ApplyCurrentFontTo(ForcedFullscreenOverlay);
                MotionHelper.AttachButtonPressFeedbackToTree(ForcedFullscreenOverlay);
            });

            if (Ui.AnimationsEnabled)
            {
                MotionHelper.PlaySlideFadeIn(
                    ForcedFullscreenOverlay,
                    durationMs: 220,
                    fromOpacity: 0.0,
                    fromScale: 1.03f,
                    onCompleted: () =>
                    {
                        if (token != _lockOverlayToken) return;
                        MainShellGrid.Visibility = Visibility.Collapsed;
                        AppTitleBar.Visibility = Visibility.Collapsed;
                    });
            }
            else
            {
                MainShellGrid.Visibility = Visibility.Collapsed;
                AppTitleBar.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            _lastLockIsRunning = null;
            _lastLockSegmentIndex = null;
            _lastLockShowTotalRemaining = null;
            _lastLockPresetId = null;
            StopLockRingBreathing();
            LockUnlockCardHost.Visibility = Visibility.Collapsed;
            MotionHelper.StopAnimations(LockTogglePauseIcon);
            MotionHelper.StopAnimations(LockPlanTogglePauseIcon);
            MotionHelper.StopAnimations(LockPlanCountdownDigits);
            MotionHelper.StopAnimations(LockPlanSegmentText);

            _lockClockTimer.Stop();
            _keyboardBlocker.Disable();
            MainShellGrid.Visibility = Visibility.Visible;
            AppTitleBar.Visibility = Visibility.Visible;
            UpdateTimerCapsule();
            UpdateDeadlineCapsules();

            if (!Ui.AnimationsEnabled || ForcedFullscreenOverlay.Visibility != Visibility.Visible)
            {
                ForcedFullscreenOverlay.Visibility = Visibility.Collapsed;
                ForcedFullscreenOverlay.Opacity = 1.0;
                MotionHelper.AnimateScale(ForcedFullscreenOverlay, 1.0f, 0);
                WindowHelper.SetFullScreen(this, false);
                return;
            }

            MotionHelper.AnimateScale(ForcedFullscreenOverlay, 1.03f, 180);
            var fadeOut = new DoubleAnimation
            {
                From = ForcedFullscreenOverlay.Opacity,
                To = 0.0,
                Duration = TimeSpan.FromMilliseconds(180),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(fadeOut, ForcedFullscreenOverlay);
            Storyboard.SetTargetProperty(fadeOut, "Opacity");

            var sb = new Storyboard();
            sb.Children.Add(fadeOut);
            sb.Completed += (_, _) =>
            {
                if (token != _lockOverlayToken) return;
                ForcedFullscreenOverlay.Visibility = Visibility.Collapsed;
                ForcedFullscreenOverlay.Opacity = 1.0;
                MotionHelper.AnimateScale(ForcedFullscreenOverlay, 1.0f, 0);
                WindowHelper.SetFullScreen(this, false);
            };
            _lockOverlayStoryboard = sb;
            sb.Begin();
        }
    }

    private void SyncLockRingBreathing()
    {
        var timer = App.CurrentApp.FocusTimerService;
        bool shouldBreathe = ForcedFullscreenOverlay.Visibility == Visibility.Visible &&
                             timer.Mode != TimerMode.CustomPlan &&
                             timer.IsRunning &&
                             Ui.AnimationsEnabled;
        if (shouldBreathe == _isLockRingBreathing) return;
        _isLockRingBreathing = shouldBreathe;

        if (shouldBreathe)
        {
            _lockRingBreathSb?.Stop();
            _lockRingBreathSb = MotionHelper.StartBreathingRing(LockRingContainer);
        }
        else
        {
            StopLockRingBreathing();
        }
    }

    private void StopLockRingBreathing()
    {
        _isLockRingBreathing = false;
        MotionHelper.StopBreathingRing(LockRingContainer, _lockRingBreathSb);
        _lockRingBreathSb = null;
    }

    private void LockShowUnlockButton_Click(object sender, RoutedEventArgs e)
    {
        LockUnlockCardHost.Visibility = Visibility.Visible;
        UnlockPinInput.Clear();
        MotionHelper.PlaySoftSlideFadeIn(LockUnlockCard, offsetY: 24);
        DispatcherQueue.TryEnqueue(() => UnlockPinInput.FocusInput());
    }

    private void LockCloseUnlockCard_Click(object sender, RoutedEventArgs e)
    {
        LockUnlockCardHost.Visibility = Visibility.Collapsed;
    }

    private void LockUnlockScrim_Tapped(object sender, TappedRoutedEventArgs e)
    {
        LockUnlockCardHost.Visibility = Visibility.Collapsed;
    }

    private void UpdateLockClock()
    {
        var now = DateTime.Now;
        LockClockTimeText.Text = now.ToString("HH:mm");
        LockClockDateText.Text = $"{now:M月d日} {Ui.FullWeekdayCn(now.DayOfWeek)}";
    }

    private void OnFocusPhaseCompleted(object? sender, EventArgs e)
    {
        var timer = App.CurrentApp.FocusTimerService;
        var (title, message) = timer.LastCompletedPhase switch
        {
            PomodoroPhase.Work => ("专注完成", timer.Phase == PomodoroPhase.LongBreak ? "已自动开始长休息" : "已自动开始短休息"),
            _ => timer.IsPendingBreakEndPrompt
                ? ("休息结束", "5 秒后将自动进入强制专注")
                : ("休息结束", "已自动开始专注")
        };
        if (timer.IsForcedFullscreenLocked)
        {
            SetUnlockFeedback($"{title}，{message}", isError: false);
        }
        ShowToast($"{title} · {message}", durationMs: 3000);
    }

    private void OnTaskOvertimeReached(object? sender, FocusOvertimeEventArgs e)
    {
        var actualText = Ui.FormatFocusedSeconds(e.FocusedSeconds);
        var expectedText = Ui.FormatDurationMinutes(e.EstimatedMinutes);
        var msg = $"「{e.TaskTitle}」已专注 {actualText}（预期 {expectedText}）";

        ShowPersistentBanner("专注超时提醒", msg, InfoBarSeverity.Warning);
        if (App.CurrentApp.FocusTimerService.IsForcedFullscreenLocked)
        {
            SetUnlockFeedback(msg, isError: true);
        }
        App.CurrentApp.TrayIconService.ShowBalloonTip("专注超时提醒", msg, isWarning: true);
    }

    private void OnSegmentWarningReached(object? sender, string message)
    {
        if (App.CurrentApp.FocusTimerService.IsForcedFullscreenLocked)
        {
            SetUnlockFeedback($"临近切换：{message}", isError: true);
        }
        ShowToast($"临近切换：{message}", durationMs: 3000);
    }

    private void OnPlanSegmentTransitioned(object? sender, string nextSubtitle)
    {
        if (App.CurrentApp.FocusTimerService.IsForcedFullscreenLocked)
        {
            SetUnlockFeedback($"已进入：{nextSubtitle}", isError: false);
        }
        ShowToast($"已进入 {nextSubtitle}", durationMs: 3000);
    }

    private async void OnPlanCompleted(object? sender, PlanCompletedEventArgs e)
    {
        ShowToast($"已完成「{e.PresetName}」", durationMs: 3000);

        var root = Content?.XamlRoot;
        if (root is null || e.Records.Count == 0) return;

        int totalPlanned = e.Records.Sum(r => r.PlannedSeconds);
        int totalActual = e.Records.Sum(r => r.ActualSeconds);

        var panel = new StackPanel { Spacing = 8, MinWidth = 400 };
        panel.Children.Add(new TextBlock
        {
            Text = $"总计划 {FocusTimerService.FormatTimeSpan(TimeSpan.FromSeconds(totalPlanned))} · 实际用时 {FocusTimerService.FormatTimeSpan(TimeSpan.FromSeconds(totalActual))}",
            Style = Ui.S("MetaTextStyle")
        });

        foreach (var rec in e.Records)
        {
            var segColor = Ui.TryParseHexColor(rec.ColorHex, out var c) ? c : Ui.FolderPalette[0];
            string plannedStr = FocusTimerService.FormatTimeSpan(TimeSpan.FromSeconds(rec.PlannedSeconds));
            string actualStr = FocusTimerService.FormatTimeSpan(TimeSpan.FromSeconds(rec.ActualSeconds));
            int savedSec = Math.Max(0, rec.PlannedSeconds - rec.ActualSeconds);
            string detail = rec.SkippedEarly && savedSec > 0
                ? $"计划 {plannedStr} · 实际 {actualStr}（提前 {Ui.FormatFocusedSeconds(savedSec)} 完成）"
                : $"计划 {plannedStr} · 实际 {actualStr}";

            var row = new StackPanel { Spacing = 2 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            head.Children.Add(Ui.Dot(segColor, 9));
            head.Children.Add(new TextBlock
            {
                Text = rec.SegmentName,
                Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"]
            });
            row.Children.Add(head);
            row.Children.Add(new TextBlock
            {
                Text = detail,
                Style = Ui.S(rec.SkippedEarly ? "MetaAccentTextStyle" : "MetaTextStyle"),
                Margin = new Thickness(17, 0, 0, 0)
            });

            panel.Children.Add(new Border
            {
                Style = Ui.S("CardStyle"),
                Padding = new Thickness(10, 8, 10, 8),
                Child = row
            });
        }

        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                RequestedTheme = (Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
                Title = $"用时小结 · {e.PresetName}",
                Content = new ScrollViewer { MaxHeight = 360, Content = panel },
                CloseButtonText = "完成"
            };
            await dialog.ShowAsync();
        }
        catch
        {
            // Ignore dialog contention if another ContentDialog is active.
        }
    }

    private void SetUnlockFeedback(string text, bool isError)
    {
        UnlockFeedbackText.Text = text;
        UnlockFeedbackText.Style = Ui.S(isError ? "MetaDangerTextStyle" : "MetaTextStyle");
        UnlockFeedbackText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateLockMobileHint()
    {
        var sync = App.CurrentApp.SyncService;
        var androidPeers = sync.OnlinePeers.Where(p => string.Equals(p.Platform, "android", StringComparison.OrdinalIgnoreCase)).ToList();
        if (sync.ConnectionState == SyncConnectionState.Connected && androidPeers.Count > 0)
        {
            var names = string.Join("、", androidPeers.Select(p => p.DeviceName));
            UnlockMobileHintText.Text = $"已连接手机（{names}），可通过手机生物识别或 PIN 远程解锁。";
            UnlockMobileHintText.Visibility = Visibility.Visible;
        }
        else
        {
            UnlockMobileHintText.Text = string.Empty;
            UnlockMobileHintText.Visibility = Visibility.Collapsed;
        }
    }

    private void RefreshLockOverlayUi()
    {
        var timer = App.CurrentApp.FocusTimerService;
        bool isPlan = timer.Mode == TimerMode.CustomPlan;
        bool canAnimate = ForcedFullscreenOverlay.Visibility == Visibility.Visible;

        LockPomodoroStagePanel.Visibility = isPlan ? Visibility.Collapsed : Visibility.Visible;
        LockCustomPlanStagePanel.Visibility = isPlan ? Visibility.Visible : Visibility.Collapsed;

        if (isPlan)
        {
            var preset = timer.ActivePreset;
            Guid? presetId = preset?.Id;
            bool presetChanged = _lastLockPresetId != presetId;
            bool segmentChanged = _lastLockSegmentIndex != timer.CurrentSegmentIndex;
            bool showTotalChanged = _lastLockShowTotalRemaining != timer.ShowTotalRemaining;

            LockPlanPresetNameText.Text = preset?.Name ?? "方案计时";
            LockPlanCountdownDigits.Text = timer.FormattedPrimaryCountdown;
            LockPlanSegmentText.Text = timer.CurrentPlanSubtitle;
            LockPlanProgressBar.UpdateState(
                preset?.Segments,
                timer.CurrentSegmentIndex,
                timer.CurrentSegmentProgress01,
                timer.IsInSegmentWarningWindow,
                animate: canAnimate && _lastLockPresetId.HasValue && !presetChanged);

            if (canAnimate)
            {
                if (!presetChanged && segmentChanged && _lastLockSegmentIndex.HasValue)
                {
                    int segCount = preset?.Segments?.Count ?? 1;
                    int prevIdx = _lastLockSegmentIndex.Value;
                    int curIdx = timer.CurrentSegmentIndex;
                    int dir = (curIdx == 0 && prevIdx == segCount - 1 && segCount > 1)
                        ? 1
                        : (curIdx > prevIdx ? 1 : -1);
                    MotionHelper.PlaySlideFadeIn(LockPlanCountdownDigits, offsetX: dir * 18, durationMs: 160, fromOpacity: 0.2);
                    MotionHelper.PlaySlideFadeIn(LockPlanSegmentText, offsetX: dir * 18, durationMs: 160, fromOpacity: 0.2);
                }
                else if (showTotalChanged && _lastLockShowTotalRemaining.HasValue)
                {
                    MotionHelper.PlaySlideFadeIn(LockPlanCountdownDigits, offsetY: 6, durationMs: 140, fromOpacity: 0.25);
                    MotionHelper.PlaySlideFadeIn(LockPlanSegmentText, offsetY: 6, durationMs: 140, fromOpacity: 0.25);
                }
            }

            _lastLockPresetId = presetId;
            _lastLockSegmentIndex = timer.CurrentSegmentIndex;
            _lastLockShowTotalRemaining = timer.ShowTotalRemaining;

            LockPlanPrevButton.IsEnabled = timer.CanGoPreviousSegment;
            LockPlanNextButton.IsEnabled = timer.CanGoNextSegment;
            LockPlanTogglePauseIcon.Glyph = timer.IsRunning ? "\uE769" : "\uE768";
            ToolTipService.SetToolTip(LockPlanTogglePauseButton, timer.IsRunning ? "暂停" : "继续");
            if (canAnimate && _lastLockIsRunning.HasValue && _lastLockIsRunning.Value != timer.IsRunning)
            {
                MotionHelper.PlayIconSwap(LockPlanTogglePauseIcon);
            }
            _lastLockIsRunning = timer.IsRunning;
            return;
        }

        _lastLockPresetId = null;
        _lastLockSegmentIndex = null;
        _lastLockShowTotalRemaining = null;

        LockCountdownDigits.Text = timer.FormattedRemaining;
        LockProgressRing.Value = timer.ProgressPercent;
        SyncLockRingBreathing();
        LockPhaseText.Text = timer.Phase switch
        {
            PomodoroPhase.Work => timer.IsRunning ? "专注中" : "已暂停",
            PomodoroPhase.ShortBreak => "短休息",
            PomodoroPhase.LongBreak => "长休息",
            _ => "专注"
        };

        LockTogglePauseIcon.Glyph = timer.IsRunning ? "\uE769" : "\uE768";
        ToolTipService.SetToolTip(LockTogglePauseButton, timer.IsRunning ? "暂停" : "继续");
        if (canAnimate && _lastLockIsRunning.HasValue && _lastLockIsRunning.Value != timer.IsRunning)
        {
            MotionHelper.PlayIconSwap(LockTogglePauseIcon);
        }
        _lastLockIsRunning = timer.IsRunning;

        var task = timer.CurrentFocusTask;
        if (task is not null)
        {
            var folder = App.CurrentApp.DataService.GetFolderById(task.FolderId);
            if (folder is not null)
            {
                LockFocusTaskDot.Background = Ui.Brush(Ui.FolderColor(folder));
                LockFocusTaskDot.Visibility = Visibility.Visible;
            }
            else
            {
                LockFocusTaskDot.Visibility = Visibility.Collapsed;
            }
            LockFocusTaskTitleText.Text = task.Title;

            var metaParts = new List<string>();
            if (task.Deadline.HasValue)
            {
                var rem = Ui.RemainingDescription(task);
                metaParts.Add(string.IsNullOrEmpty(rem)
                    ? $"截止 {Ui.RelativeDateTimeText(task.Deadline.Value)}"
                    : $"截止 {Ui.RelativeDateTimeText(task.Deadline.Value)} · {rem}");
            }
            if (task.EstimatedDurationMinutes.HasValue)
            {
                var estText = Ui.FormatDurationMinutes(task.EstimatedDurationMinutes.Value);
                if (task.FocusedSeconds >= 60)
                {
                    var focusedText = Ui.FormatFocusedSeconds(task.FocusedSeconds);
                    metaParts.Add(task.IsFocusOvertime
                        ? $"已专注 {focusedText} / 预期 {estText}（已超 25%）"
                        : $"已专注 {focusedText} / 预期 {estText}");
                }
                else
                {
                    metaParts.Add($"预期 {estText}");
                }
            }

            if (metaParts.Count > 0)
            {
                LockFocusTaskMetaText.Text = string.Join("  |  ", metaParts);
                var urgency = task.IsFocusOvertime ? "overdue" : Ui.DeadlineUrgency(task);
                LockFocusTaskMetaText.Style = Ui.S(urgency switch
                {
                    "overdue" => "MetaDangerTextStyle",
                    "soon" => "MetaWarningTextStyle",
                    "done" => "MetaSuccessTextStyle",
                    _ => "MetaTextStyle"
                });
                LockFocusTaskMetaText.Visibility = Visibility.Visible;
            }
            else
            {
                LockFocusTaskMetaText.Text = string.Empty;
                LockFocusTaskMetaText.Visibility = Visibility.Collapsed;
            }
            LockCompleteTaskButton.IsEnabled = !task.IsCompleted;
        }
        else
        {
            LockFocusTaskDot.Visibility = Visibility.Collapsed;
            LockFocusTaskTitleText.Text = "未选择任务";
            LockFocusTaskMetaText.Visibility = Visibility.Collapsed;
            LockCompleteTaskButton.IsEnabled = false;
        }
    }

    private void LockTogglePauseButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.FocusTimerService.ToggleStartPause();
    }

    private void LockPlanCountdownButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.FocusTimerService.ToggleCountdownDisplayMode();
        RefreshLockOverlayUi();
    }

    private void LockPlanPrevButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.FocusTimerService.PreviousSegment();
    }

    private void LockPlanNextButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.FocusTimerService.NextSegment(skippedEarly: true);
    }

    private void LockFocusTaskFlyout_Opening(object? sender, object e)
    {
        LockFocusTaskPicker.Prepare(App.CurrentApp.FocusTimerService.CurrentFocusTaskId);
    }

    private void LockFocusTaskFlyout_Opened(object? sender, object e)
    {
        LockFocusTaskPicker.FocusSearchBox();
    }

    private void LockFocusTaskPicker_TaskSelected(object? sender, Guid? taskId)
    {
        LockFocusTaskFlyout.Hide();
        App.CurrentApp.FocusTimerService.SetFocusTask(taskId);
        RefreshLockOverlayUi();
    }

    private void LockFocusTaskPicker_CloseRequested(object? sender, EventArgs e)
    {
        LockFocusTaskFlyout.Hide();
    }

    private void LockCompleteTaskButton_Click(object sender, RoutedEventArgs e)
    {
        var task = App.CurrentApp.FocusTimerService.CurrentFocusTask;
        if (task is null) return;
        var completedTitle = task.Title;
        App.CurrentApp.DataService.ToggleTaskCompleted(task.Id, forceValue: true);
        App.CurrentApp.FocusTimerService.SetFocusTask(null);
        RefreshLockOverlayUi();
        SetUnlockFeedback($"已完成「{completedTitle}」，可切换下一项任务", isError: false);
    }

    private async void UnlockWithPasskeyButton_Click(object sender, RoutedEventArgs e)
    {
        UnlockWithPasskeyButton.IsEnabled = false;
        SetUnlockFeedback("验证中...", isError: false);
        try
        {
            var hwnd = WindowHelper.GetWindowHandle(this);
            var result = await App.CurrentApp.SecurityAuthService.VerifyPasskeyAsync(hwnd);
            if (result.Success)
            {
                App.CurrentApp.FocusTimerService.UnlockForcedFullscreen();
                ShowBanner("已解锁", "Passkey 验证通过", InfoBarSeverity.Success);
            }
            else
            {
                SetUnlockFeedback(result.Message, isError: true);
            }
        }
        finally
        {
            UnlockWithPasskeyButton.IsEnabled = true;
        }
    }

    private void UnlockPinInput_PinCompleted(object? sender, string pin) => TryUnlockWithPin();

    private void UnlockPinInput_EnterPressed(object? sender, EventArgs e) => TryUnlockWithPin();

    private void UnlockWithPinButton_Click(object sender, RoutedEventArgs e) => TryUnlockWithPin();

    private void TryUnlockWithPin()
    {
        var pin = UnlockPinInput.Pin;
        if (App.CurrentApp.SecurityAuthService.VerifyPin(pin))
        {
            _lockPinFailedAttempts = 0;
            UnlockPinInput.Clear();
            LockUnlockCardHost.Visibility = Visibility.Collapsed;
            App.CurrentApp.FocusTimerService.UnlockForcedFullscreen();
            ShowToast("已解锁", durationMs: 3000);
        }
        else
        {
            _lockPinFailedAttempts++;
            App.CurrentApp.SoundService.PlayError();
            MotionHelper.PlayErrorShake(LockUnlockCard);
            UnlockPinInput.Clear();
            UnlockPinInput.FocusInput();
            int remaining = Math.Max(0, MaxPinAttemptsBeforeHint - _lockPinFailedAttempts);
            var msg = remaining > 0
                ? $"密码不正确，还可尝试 {remaining} 次"
                : "密码不正确，请检查 PIN 或使用 Windows Hello";
            SetUnlockFeedback(msg, isError: true);
        }
    }
}
