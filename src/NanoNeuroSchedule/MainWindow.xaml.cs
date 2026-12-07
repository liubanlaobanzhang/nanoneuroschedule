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
    private int _currentNavIndex;
    private string _currentNavTag = "tasks";
    private bool _hasNavigatedPage;
    private bool _firstPageEntrancePending;
    private Storyboard? _toastStoryboard;
    private int _toastAnimToken;
    private Action? _toastActionCallback;
    private Storyboard? _lockOverlayStoryboard;
    private int _lockOverlayToken;
    private bool? _lastLockIsRunning;
    private int? _lastLockSegmentIndex;
    private bool? _lastLockShowTotalRemaining;
    private Guid? _lastLockPresetId;
    private readonly Dictionary<Type, long> _pageFontGen = new();
    private long _fontGeneration = 1;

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
            UpdateRailIndicators();
        };

        Activated += (_, _) => CheckDateRollover();
        Closed += (_, _) => CleanupResources();

        RootContainer.Loaded += (_, _) =>
        {
            ApplyTheme(App.CurrentApp.DataService.Store.AppTheme);
            ApplyFont(App.CurrentApp.DataService.Store.CustomFontFamily);
            MotionHelper.AttachButtonPressFeedbackToTree(RootContainer);
            UpdateTitleBarMetrics();
            UpdateRailSelectionVisuals(animate: false);
            UpdateRailIndicators();
            _imminentDdlTimer.Start();

            if (_firstPageEntrancePending)
            {
                _firstPageEntrancePending = false;
                if (ContentFrame.Content is FrameworkElement firstPage)
                {
                    MotionHelper.PlaySlideFadeIn(firstPage, offsetY: 12, durationMs: 200, fromOpacity: 0.0);
                }
            }
        };
        ContentFrame.Navigated += (_, _) => ApplyCurrentFontToFrame();
        RootContainer.ActualThemeChanged += (_, _) =>
        {
            WindowHelper.ApplyTitleBarColors(this, RootContainer.ActualTheme);
            UpdateRailIndicators();
        };
        AppTitleBar.SizeChanged += (_, _) => UpdateTitleBarMetrics();
        App.CurrentApp.DataService.DataChanged += OnDataServiceChangedForRail;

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
                Duration = TimeSpan.FromMilliseconds(240),
                EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 }
            };
            Storyboard.SetTarget(slide, GlobalDetailSlideTransform);
            Storyboard.SetTargetProperty(slide, "X");

            var fade = new DoubleAnimation
            {
                From = startOpacity,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(180),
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
            Duration = TimeSpan.FromMilliseconds(180),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Storyboard.SetTarget(slide, GlobalDetailSlideTransform);
        Storyboard.SetTargetProperty(slide, "X");

        var fade = new DoubleAnimation
        {
            From = startOpacity,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(160),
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
        if (ForcedFullscreenOverlay.Visibility == Visibility.Visible)
        {
            if (e.Key == VirtualKey.Escape && LockUnlockSheetOverlay.Visibility == Visibility.Visible)
            {
                HideUnlockSheet();
                e.Handled = true;
                return;
            }
            if (LockUnlockSheetOverlay.Visibility == Visibility.Collapsed &&
                (e.Key is VirtualKey.Enter or VirtualKey.Space ||
                 (e.Key >= VirtualKey.Number0 && e.Key <= VirtualKey.Number9) ||
                 (e.Key >= VirtualKey.NumberPad0 && e.Key <= VirtualKey.NumberPad9)))
            {
                ShowUnlockSheet();
            }
            return;
        }

        if (e.Key == VirtualKey.Escape && GlobalDetailOverlay.Visibility == Visibility.Visible)
        {
            CloseTaskDetail();
            e.Handled = true;
            return;
        }

        var ctrlDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (ctrlDown)
        {
            string? targetTag = e.Key switch
            {
                VirtualKey.Number1 => "tasks",
                VirtualKey.Number2 => "schedule",
                VirtualKey.Number3 => "focus",
                VirtualKey.Number4 => "deadline",
                VirtualKey.Number5 => "settings",
                _ => null
            };
            if (targetTag is not null)
            {
                NavigateToTag(targetTag);
                e.Handled = true;
            }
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
        Application.Current.Resources["UiFontFamily"] = uiFont;

        GlobalDetailDrawer.FontFamily = uiFont;
        if (ContentFrame.Content is Control pageCtrl)
        {
            pageCtrl.FontFamily = uiFont;
        }

        FontHelper.ApplyFontToTree(RootContainer, uiFont, displayFont);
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
        _toastStoryboard?.Stop();
        _lockOverlayStoryboard?.Stop();

        App.CurrentApp.DataService.DataChanged -= OnDataServiceChangedForRail;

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
                ShowUnlockSheet();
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
        MotionHelper.AttachButtonPressFeedbackToTree(RootContainer, forceRefreshTransitions: true);
    }

    public void ShowUndoDeleteToast(TaskItem deletedTask)
    {
        if (deletedTask is null) return;
        var snapshot = deletedTask;
        ShowToastCore(
            $"已删除「{snapshot.Title}」",
            InfoBarSeverity.Informational,
            actionLabel: "撤销",
            onAction: () => App.CurrentApp.DataService.RestoreTask(snapshot));
    }

    public void ShowBanner(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        var text = string.IsNullOrWhiteSpace(message)
            ? title
            : string.IsNullOrWhiteSpace(title) || string.Equals(title, message, StringComparison.Ordinal)
                ? message
                : $"{title}：{message}";
        ShowToastCore(text, severity, actionLabel: null, onAction: null);
    }

    private void ShowToastCore(string text, InfoBarSeverity severity, string? actionLabel, Action? onAction)
    {
        _toastTimer.Stop();
        int token = ++_toastAnimToken;
        _toastStoryboard?.Stop();

        bool wasVisible = ToastContainer.Visibility == Visibility.Visible && ToastContainer.Opacity > 0.1;

        ToastMessageText.Text = text;
        if (Ui.ThemeBrush(RootContainer.ActualTheme, severity switch
        {
            InfoBarSeverity.Error => "DangerBrush",
            InfoBarSeverity.Warning => "WarningBrush",
            InfoBarSeverity.Success => "SuccessBrush",
            _ => "CeruleanBrush"
        }) is { } toastDotBrush)
        {
            ToastDot.Background = toastDotBrush;
        }

        _toastActionCallback = onAction;
        if (!string.IsNullOrWhiteSpace(actionLabel) && onAction is not null)
        {
            ToastActionButton.Content = actionLabel;
            ToastActionButton.Visibility = Visibility.Visible;
        }
        else
        {
            ToastActionButton.Visibility = Visibility.Collapsed;
        }

        ToastContainer.Visibility = Visibility.Visible;

        if (!Ui.AnimationsEnabled)
        {
            ToastSlideTransform.Y = 0;
            ToastContainer.Opacity = 1.0;
        }
        else if (!wasVisible)
        {
            ToastSlideTransform.Y = 20;
            ToastContainer.Opacity = 0.0;

            var slide = new DoubleAnimation
            {
                From = 20,
                To = 0,
                Duration = TimeSpan.FromMilliseconds(220),
                EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 }
            };
            Storyboard.SetTarget(slide, ToastSlideTransform);
            Storyboard.SetTargetProperty(slide, "Y");

            var fade = new DoubleAnimation
            {
                From = 0.0,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(160),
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
        else
        {
            ToastSlideTransform.Y = 0;
            ToastContainer.Opacity = 1.0;
        }

        if (severity != InfoBarSeverity.Error)
        {
            _toastTimer.Start();
        }
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        if (ToastContainer.Visibility != Visibility.Visible) return;

        if (!Ui.AnimationsEnabled)
        {
            _toastStoryboard?.Stop();
            ToastSlideTransform.Y = 0;
            ToastContainer.Opacity = 1.0;
            ToastContainer.Visibility = Visibility.Collapsed;
            _toastActionCallback = null;
            return;
        }

        int token = ++_toastAnimToken;
        _toastStoryboard?.Stop();

        double startY = ToastSlideTransform.Y;
        double startOpacity = ToastContainer.Opacity;

        var slide = new DoubleAnimation
        {
            From = startY,
            To = 20,
            Duration = TimeSpan.FromMilliseconds(160),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Storyboard.SetTarget(slide, ToastSlideTransform);
        Storyboard.SetTargetProperty(slide, "Y");

        var fade = new DoubleAnimation
        {
            From = startOpacity,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(140),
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
            ToastContainer.Visibility = Visibility.Collapsed;
            ToastSlideTransform.Y = 0;
            ToastContainer.Opacity = 1.0;
            _toastActionCallback = null;
        };
        _toastStoryboard = sb;
        sb.Begin();
    }

    private void ToastActionButton_Click(object sender, RoutedEventArgs e)
    {
        var cb = _toastActionCallback;
        HideToast();
        cb?.Invoke();
    }

    private void ToastCloseButton_Click(object sender, RoutedEventArgs e) => HideToast();

    private static int GetNavIndex(string tag) => tag switch
    {
        "tasks" => 0,
        "schedule" => 1,
        "focus" => 2,
        "deadline" => 3,
        "settings" => 4,
        _ => 0
    };

    private Button GetRailButton(string tag) => tag switch
    {
        "tasks" => RailTasksButton,
        "schedule" => RailScheduleButton,
        "focus" => RailFocusButton,
        "deadline" => RailDeadlineButton,
        "settings" => RailSettingsButton,
        _ => RailTasksButton
    };

    private void RailRootGrid_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateRailSelectionVisuals(animate: false);

    private void RailNavButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            NavigateToTag(tag);
        }
    }

    private void UpdateRailSelectionVisuals(bool animate)
    {
        RailTasksButton.Style = Ui.S(_currentNavTag == "tasks" ? "RailNavActiveButtonStyle" : "RailNavButtonStyle");
        RailScheduleButton.Style = Ui.S(_currentNavTag == "schedule" ? "RailNavActiveButtonStyle" : "RailNavButtonStyle");
        RailFocusButton.Style = Ui.S(_currentNavTag == "focus" ? "RailNavActiveButtonStyle" : "RailNavButtonStyle");
        RailDeadlineButton.Style = Ui.S(_currentNavTag == "deadline" ? "RailNavActiveButtonStyle" : "RailNavButtonStyle");
        RailSettingsButton.Style = Ui.S(_currentNavTag == "settings" ? "RailNavActiveButtonStyle" : "RailNavButtonStyle");

        if (!RailRootGrid.IsLoaded) return;

        var activeBtn = GetRailButton(_currentNavTag);
        void PositionIndicator()
        {
            if (activeBtn.ActualHeight <= 0 || RailRootGrid.ActualHeight <= 0) return;
            var transform = activeBtn.TransformToVisual(RailRootGrid);
            var pt = transform.TransformPoint(new Point(0, 0));
            float targetY = (float)(pt.Y + (activeBtn.ActualHeight - RailActiveIndicator.Height) * 0.5);
            bool firstShow = RailActiveIndicator.Visibility != Visibility.Visible;
            RailActiveIndicator.Visibility = Visibility.Visible;

            if (animate && !firstShow && Ui.AnimationsEnabled)
            {
                MotionHelper.AnimateSpringOffsetY(RailActiveIndicator, targetY, dampingRatio: 0.72f, periodMs: 55);
            }
            else
            {
                MotionHelper.SnapTranslation(RailActiveIndicator, 0f, targetY);
            }
        }

        if (activeBtn.ActualHeight <= 0)
        {
            DispatcherQueue.TryEnqueue(PositionIndicator);
        }
        else
        {
            PositionIndicator();
        }
    }

    private void NavigateFrameTo(Type targetType, string tag, object? parameter)
    {
        if (ContentFrame.CurrentSourcePageType == targetType && parameter is null)
        {
            return;
        }

        int nextIdx = GetNavIndex(tag);
        bool isFirstNavigation = !_hasNavigatedPage;
        int dir = ContentFrame.Content is null ? 0 : Math.Sign(nextIdx - _currentNavIndex);
        _currentNavIndex = nextIdx;
        _currentNavTag = tag;
        _hasNavigatedPage = true;

        UpdateRailSelectionVisuals(animate: !isFirstNavigation);

        if (ContentFrame.Content is FrameworkElement prevFe)
        {
            MotionHelper.StopAnimations(prevFe);
        }

        ContentFrame.Navigate(targetType, parameter, new SuppressNavigationTransitionInfo());
        ContentFrame.BackStack.Clear();

        if (ContentFrame.Content is FrameworkElement fe)
        {
            if (dir != 0)
            {
                MotionHelper.PlaySlideFadeIn(fe, offsetY: dir * 16, durationMs: 200, fromOpacity: 0.35);
            }
            else if (isFirstNavigation)
            {
                _firstPageEntrancePending = true;
            }
        }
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
        NavigateFrameTo(targetType, tag, parameter);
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

            if (!TryValidateUriCommand(cmd, out _, out _, out var validationError))
            {
                var err = validationError ?? "无效的 URI 请求。";
                await ShowUriErrorDialogAsync(err, rawUri);
                ShowBanner("URI 执行失败", err, InfoBarSeverity.Error);
                return;
            }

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
                    if (resolved is not null) details.Add(("目标列表", resolved.Name));
                    else if (IsReservedTasksViewName(trimmed)) details.Add(("目标视图", trimmed));
                    else details.Add(("目标列表", $"{trimmed}（未匹配，将打开全部任务）"));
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
                if (!string.IsNullOrWhiteSpace(folderParam)) details.Add(("标签/列表", folderParam.Trim()));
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

                if (cmd.Parameters.ContainsKey("topmost")) details.Add(("置顶小窗", cmd.GetBoolParam("topmost") ? "开启" : "关闭"));
                if (cmd.Parameters.ContainsKey("autostart")) details.Add(("自动开始", cmd.GetBoolParam("autostart") ? "是" : "否"));
                if (cmd.Parameters.ContainsKey("fullscreen")) details.Add(("强制全屏", cmd.GetBoolParam("fullscreen") ? "是" : "否"));
                if (details.Count == 0) details.Add(("模式", "切换到专注页面"));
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
        starButton.Click += (_, _) =>
        {
            isImportant = !isImportant;
            starIcon.Glyph = isImportant ? "\uE735" : "\uE734";
            starIcon.Style = Ui.S(isImportant ? "IconStarStyle" : "IconSecondaryStyle");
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

        var folderCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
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
            row.Children.Add(Ui.Dot(Ui.FolderColor(f), 6));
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

        CheckBox? rememberAliasCheck = null;
        bool hasAutoCheckedRemember = false;
        if (canCreateNew)
        {
            rememberAliasCheck = new CheckBox
            {
                Content = $"记住映射：以后标签「{incomingTag}」自动归入所选列表",
                FontSize = 13,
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

        var startDatePicker = new CalendarDatePicker
        {
            PlaceholderText = "开始日期",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Date = initStart
        };
        var startTimePicker = new TimePicker
        {
            ClockIdentifier = "24HourClock",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Time = initStart?.LocalDateTime.TimeOfDay ?? TimeSpan.Zero,
            Visibility = initStart.HasValue ? Visibility.Visible : Visibility.Collapsed
        };
        startDatePicker.DateChanged += (_, args) =>
            startTimePicker.Visibility = args.NewDate.HasValue ? Visibility.Visible : Visibility.Collapsed;

        var plannedDatePicker = new CalendarDatePicker
        {
            PlaceholderText = "排期日期",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Date = initPlanned
        };

        myDayToggle.Toggled += (_, _) =>
        {
            if (suppressDateEvents) return;
            suppressDateEvents = true;
            try
            {
                plannedDatePicker.Date = myDayToggle.IsOn ? new DateTimeOffset(DateTime.Now.Date) : null;
            }
            finally { suppressDateEvents = false; }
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
            finally { suppressDateEvents = false; }
        };

        var ddlDatePicker = new CalendarDatePicker
        {
            PlaceholderText = "截止日期",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Date = initDdl
        };
        var ddlTimePicker = new TimePicker
        {
            ClockIdentifier = "24HourClock",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Time = initDdl?.LocalDateTime.TimeOfDay ?? new TimeSpan(23, 59, 0),
            Visibility = initDdl.HasValue ? Visibility.Visible : Visibility.Collapsed
        };
        ddlDatePicker.DateChanged += (_, args) =>
            ddlTimePicker.Visibility = args.NewDate.HasValue ? Visibility.Visible : Visibility.Collapsed;

        var stepList = cmd.GetStepsParam("steps");
        var addStepBox = MakeBorderlessBox(string.Empty, "添加步骤", 13);
        var notesBox = MakeBorderlessBox(cmd.GetParam("notes")?.Trim() ?? string.Empty, "备注", 13);
        notesBox.AcceptsReturn = true;
        notesBox.TextWrapping = TextWrapping.Wrap;
        notesBox.MinHeight = 68;

        var formStack = new StackPanel
        {
            Spacing = 12,
            MinWidth = 420,
            MaxWidth = 480
        };
        formStack.Children.Add(titleGrid);
        formStack.Children.Add(titleErrorText);
        formStack.Children.Add(new Border { Style = Ui.S("DividerStyle") });
        formStack.Children.Add(folderCombo);
        if (rememberAliasCheck is not null) formStack.Children.Add(rememberAliasCheck);
        formStack.Children.Add(new Border { Style = Ui.S("DividerStyle") });
        formStack.Children.Add(new Grid
        {
            Children =
            {
                new TextBlock { Text = "我的一天", VerticalAlignment = VerticalAlignment.Center },
                new Border { HorizontalAlignment = HorizontalAlignment.Right, Child = myDayToggle }
            }
        });
        formStack.Children.Add(startDatePicker);
        formStack.Children.Add(startTimePicker);
        formStack.Children.Add(plannedDatePicker);
        formStack.Children.Add(ddlDatePicker);
        formStack.Children.Add(ddlTimePicker);
        formStack.Children.Add(new Border { Style = Ui.S("DividerStyle") });
        formStack.Children.Add(addStepBox);
        formStack.Children.Add(notesBox);
        formStack.Children.Add(new Expander
        {
            Header = "查看原始 URI",
            IsExpanded = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = BuildRawUriBox(cmd.RawUri)
        });
        FontHelper.ApplyCurrentFontTo(formStack);

        var scroll = new ScrollViewer
        {
            MaxHeight = 520,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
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

            var pendingStep = addStepBox.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(pendingStep)) stepList.Add(pendingStep);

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

            draft = new UriCreateTaskDraft
            {
                Title = title,
                IsImportant = isImportant,
                FolderId = selectedFolderId,
                NewFolderName = newFolderName,
                AliasToSave = aliasToSave,
                StartDate = startDatePicker.Date.HasValue
                    ? new DateTimeOffset(startDatePicker.Date.Value.Date + startTimePicker.Time)
                    : null,
                PlannedDate = plannedDatePicker.Date,
                Deadline = ddlDatePicker.Date.HasValue
                    ? new DateTimeOffset(ddlDatePicker.Date.Value.Date + ddlTimePicker.Time)
                    : null,
                Steps = stepList.Select(s => s?.Trim() ?? string.Empty).Where(s => !string.IsNullOrWhiteSpace(s)).ToList(),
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
        content.Children.Add(new TextBlock { Text = reason, TextWrapping = TextWrapping.Wrap, LineHeight = 21 });
        content.Children.Add(BuildRawUriBox(rawUri));

        var dialog = new ContentDialog
        {
            XamlRoot = RootContainer.XamlRoot,
            RequestedTheme = RootContainer.ActualTheme,
            Title = "URI 执行失败",
            Content = new ScrollViewer
            {
                MaxHeight = 420,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(0, 0, 12, 0),
                Content = content
            },
            CloseButtonText = "确定",
            DefaultButton = ContentDialogButton.Close
        };

        await dialog.ShowAsync();
    }

    private static Border BuildRawUriBox(string rawUri) => new()
    {
        Style = Ui.S("ChipBorderStyle"),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(10, 8, 10, 8),
        Child = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(rawUri) ? "(空 URI)" : rawUri.Trim(),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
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
                if (taskId.HasValue) timer.SetFocusTask(taskId.Value);

                var minutes = cmd.GetIntParam("minutes");
                if (minutes.HasValue) timer.SetCustomMinutesForCurrentPhase(minutes.Value);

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

                ShowBanner("专注模式", "已应用专注指令", InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.OpenDeadline:
            {
                var dt = cmd.GetDateTimeOffsetParam("week");
                DateOnly? weekDate = dt.HasValue ? DateOnly.FromDateTime(dt.Value.LocalDateTime) : null;
                NavigateToTag("deadline", weekDate);
                ShowBanner("Deadline", "已打开时间轴", InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.OpenSettings:
                NavigateToTag("settings");
                ShowBanner("设置", "已打开设置页面", InfoBarSeverity.Success);
                break;
        }
    }

    public void CheckDateRollover()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (today == _lastKnownDate) return;

        _lastKnownDate = today;
        App.CurrentApp.FocusTimerService.CheckDateRollover();
        UpdateRailIndicators();

        if (GlobalDetailOverlay.Visibility == Visibility.Visible && ActiveDetailTaskId.HasValue)
        {
            GlobalDetailDrawer.LoadTask(ActiveDetailTaskId.Value);
        }

        CurrentDateChanged?.Invoke(this, today);
    }

    private void OnDataServiceChangedForRail(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(UpdateRailIndicators);

    private void UpdateRailIndicators()
    {
        var timer = App.CurrentApp.FocusTimerService;
        bool locked = timer.IsForcedFullscreenLocked;

        bool midSession = timer.IsRunning ||
                          (timer.Remaining < timer.TotalDuration && timer.Remaining > TimeSpan.Zero) ||
                          (timer.Mode == TimerMode.CustomPlan && timer.CurrentSegmentIndex > 0);
        if (midSession && !locked)
        {
            bool isWork = !timer.IsCurrentSegmentBreak;
            if (Ui.ThemeBrush(RootContainer.ActualTheme, isWork ? "CeruleanBrush" : "SuccessBrush") is { } focusDotBrush)
            {
                RailFocusActiveDot.Background = focusDotBrush;
            }
            RailFocusActiveDot.Visibility = Visibility.Visible;
            var stateText = timer.IsRunning ? "运行中" : "已暂停";
            ToolTipService.SetToolTip(RailFocusButton, $"专注模式 ({timer.FormattedPrimaryCountdown} · {stateText})");
        }
        else
        {
            RailFocusActiveDot.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(RailFocusButton, "专注模式 (Ctrl+3)");
        }

        var (overdue, imminent) = GetDeadlineAlertTasks();
        if (!locked && (overdue.Count > 0 || imminent.Count > 0))
        {
            if (Ui.ThemeBrush(RootContainer.ActualTheme, overdue.Count > 0 ? "DangerBrush" : "WarningBrush") is { } ddlDotBrush)
            {
                RailDeadlineAlertDot.Background = ddlDotBrush;
            }
            RailDeadlineAlertDot.Visibility = Visibility.Visible;
            var parts = new List<string>();
            if (overdue.Count > 0) parts.Add($"{overdue.Count} 项已逾期");
            if (imminent.Count > 0) parts.Add($"{imminent.Count} 项 24h 内截止");
            ToolTipService.SetToolTip(RailDeadlineButton, $"Deadline ({string.Join("，", parts)})");
        }
        else
        {
            RailDeadlineAlertDot.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(RailDeadlineButton, "Deadline (Ctrl+4)");
        }
    }

    private static (List<TaskItem> Overdue, List<TaskItem> Imminent) GetDeadlineAlertTasks()
    {
        var now = DateTimeOffset.Now;
        var threshold = TimeSpan.FromHours(24);
        var overdue = new List<TaskItem>();
        var imminent = new List<TaskItem>();

        foreach (var task in App.CurrentApp.DataService.Store.Tasks)
        {
            if (task.IsCompleted || !task.Deadline.HasValue) continue;
            var rem = task.Deadline.Value - now;
            if (rem <= TimeSpan.Zero) overdue.Add(task);
            else if (rem <= threshold) imminent.Add(task);
        }

        return (overdue, imminent);
    }

    private void OnSyncStatusChangedForLock(object? sender, EventArgs e)
    {
        if (ForcedFullscreenOverlay.Visibility == Visibility.Visible)
        {
            UpdateLockMobileHint();
        }
    }

    private void OnFocusTimerStateChanged(object? sender, EventArgs e)
    {
        UpdateRailIndicators();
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
            LockUnlockSheetOverlay.Visibility = Visibility.Collapsed;
            ForcedFullscreenOverlay.Visibility = Visibility.Visible;
            UpdateRailIndicators();

            _keyboardBlocker.Enable();
            UpdateLockClock();
            _lockClockTimer.Start();
            UnlockPinInput.Clear();
            SetUnlockFeedback(string.Empty, isError: false);
            UpdateLockMobileHint();
            _lastLockIsRunning = null;
            _lastLockSegmentIndex = null;
            _lastLockShowTotalRemaining = null;
            _lastLockPresetId = null;
            RefreshLockOverlayUi();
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
                    fromScale: 1.02f,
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
            MotionHelper.StopAnimations(LockTogglePauseIcon);
            MotionHelper.StopAnimations(LockPlanTogglePauseIcon);
            MotionHelper.StopAnimations(LockPlanCountdownText);
            MotionHelper.StopAnimations(LockPlanSegmentText);

            _lockClockTimer.Stop();
            _keyboardBlocker.Disable();
            LockUnlockSheetOverlay.Visibility = Visibility.Collapsed;
            MainShellGrid.Visibility = Visibility.Visible;
            AppTitleBar.Visibility = Visibility.Visible;
            UpdateRailIndicators();
            UpdateRailSelectionVisuals(animate: false);

            if (!Ui.AnimationsEnabled || ForcedFullscreenOverlay.Visibility != Visibility.Visible)
            {
                ForcedFullscreenOverlay.Visibility = Visibility.Collapsed;
                ForcedFullscreenOverlay.Opacity = 1.0;
                MotionHelper.AnimateScale(ForcedFullscreenOverlay, 1.0f, 0);
                WindowHelper.SetFullScreen(this, false);
                return;
            }

            MotionHelper.AnimateScale(ForcedFullscreenOverlay, 1.02f, 180);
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

    private void ShowUnlockSheet()
    {
        if (LockUnlockSheetOverlay.Visibility == Visibility.Visible) return;
        LockUnlockSheetOverlay.Visibility = Visibility.Visible;
        MotionHelper.PlaySlideFadeIn(LockUnlockSheet, offsetY: 28, durationMs: 220, fromOpacity: 0.0);
        DispatcherQueue.TryEnqueue(() => UnlockPinInput.FocusInput());
    }

    private void HideUnlockSheet()
    {
        if (LockUnlockSheetOverlay.Visibility != Visibility.Visible) return;
        MotionHelper.PlaySlideFadeOut(LockUnlockSheet, offsetY: 24, durationMs: 160, onCompleted: () =>
        {
            LockUnlockSheetOverlay.Visibility = Visibility.Collapsed;
        });
    }

    private void LockRevealUnlockButton_Click(object sender, RoutedEventArgs e) => ShowUnlockSheet();

    private void LockCloseUnlockSheetButton_Click(object sender, RoutedEventArgs e) => HideUnlockSheet();

    private void LockUnlockScrim_Tapped(object sender, TappedRoutedEventArgs e) => HideUnlockSheet();

    private void UpdateLockClock()
    {
        var now = DateTime.Now;
        LockClockTimeText.Text = now.ToString("HH:mm:ss");
        LockClockDateText.Text = $"{now:yyyy年M月d日} {Ui.FullWeekdayCn(now.DayOfWeek)}";
    }

    private void OnFocusPhaseCompleted(object? sender, EventArgs e)
    {
        App.CurrentApp.SoundService.PlayTaskCompleted();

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
        ShowBanner(title, message, InfoBarSeverity.Success);
    }

    private void OnTaskOvertimeReached(object? sender, FocusOvertimeEventArgs e)
    {
        App.CurrentApp.SoundService.PlayTaskCompleted();

        var actualText = Ui.FormatFocusedSeconds(e.FocusedSeconds);
        var expectedText = Ui.FormatDurationMinutes(e.EstimatedMinutes);
        var msg = $"「{e.TaskTitle}」累计专注 {actualText}，已超过预期用时（{expectedText}）的 25%。";

        ShowBanner("专注超时", msg, InfoBarSeverity.Warning);
        if (App.CurrentApp.FocusTimerService.IsForcedFullscreenLocked)
        {
            SetUnlockFeedback(msg, isError: true);
        }
        App.CurrentApp.TrayIconService.ShowBalloonTip("专注超时提醒", msg, isWarning: true);
    }

    private void OnSegmentWarningReached(object? sender, string message)
    {
        App.CurrentApp.SoundService.PlayTaskCompleted();
        if (App.CurrentApp.FocusTimerService.IsForcedFullscreenLocked)
        {
            SetUnlockFeedback($"临近切换：{message}", isError: true);
        }
        ShowBanner("板块临近结束", message, InfoBarSeverity.Warning);
    }

    private void OnPlanSegmentTransitioned(object? sender, string nextSubtitle)
    {
        App.CurrentApp.SoundService.PlayTaskCompleted();
        if (App.CurrentApp.FocusTimerService.IsForcedFullscreenLocked)
        {
            SetUnlockFeedback($"已进入：{nextSubtitle}", isError: false);
        }
        ShowBanner("板块切换", $"已进入 {nextSubtitle}", InfoBarSeverity.Informational);
    }

    private async void OnPlanCompleted(object? sender, PlanCompletedEventArgs e)
    {
        App.CurrentApp.SoundService.PlayTaskCompleted();
        ShowBanner("方案计时完成", $"已完成「{e.PresetName}」全部 {e.Records.Count} 个板块。", InfoBarSeverity.Success);

        var root = Content?.XamlRoot;
        if (root is null || e.Records.Count == 0) return;

        int totalPlanned = e.Records.Sum(r => r.PlannedSeconds);
        int totalActual = e.Records.Sum(r => r.ActualSeconds);

        var panel = new StackPanel { Spacing = 8, MinWidth = 400 };
        panel.Children.Add(new TextBlock
        {
            Text = $"总计划 {FocusTimerService.FormatTimeSpan(TimeSpan.FromSeconds(totalPlanned))} | 实际用时 {FocusTimerService.FormatTimeSpan(TimeSpan.FromSeconds(totalActual))}",
            Style = Ui.S("MetaTextStyle")
        });

        foreach (var rec in e.Records)
        {
            var segColor = Ui.TryParseHexColor(rec.ColorHex, out var c) ? c : Ui.FolderPalette[0];
            string plannedStr = FocusTimerService.FormatTimeSpan(TimeSpan.FromSeconds(rec.PlannedSeconds));
            string actualStr = FocusTimerService.FormatTimeSpan(TimeSpan.FromSeconds(rec.ActualSeconds));
            int savedSec = Math.Max(0, rec.PlannedSeconds - rec.ActualSeconds);
            string detail = rec.SkippedEarly && savedSec > 0
                ? $"计划 {plannedStr} | 实际 {actualStr}（提前 {Ui.FormatFocusedSeconds(savedSec)} 完成）"
                : $"计划 {plannedStr} | 实际 {actualStr}";

            var row = new StackPanel { Spacing = 2, Padding = new Thickness(0, 6, 0, 6) };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            head.Children.Add(Ui.Dot(segColor, 6));
            head.Children.Add(new TextBlock
            {
                Text = rec.SegmentName,
                Style = (Style)Application.Current.Resources["BodyStrongStyle"]
            });
            row.Children.Add(head);
            row.Children.Add(new TextBlock
            {
                Text = detail,
                Style = Ui.S(rec.SkippedEarly ? "MetaAccentTextStyle" : "MetaTextStyle"),
                Margin = new Thickness(14, 0, 0, 0)
            });

            panel.Children.Add(row);
            panel.Children.Add(new Border { Style = Ui.S("DividerStyle") });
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
            LockPlanCountdownText.Text = timer.FormattedPrimaryCountdown;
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
                    MotionHelper.PlaySlideFadeIn(LockPlanCountdownText, offsetX: dir * 18, durationMs: 160, fromOpacity: 0.2);
                    MotionHelper.PlaySlideFadeIn(LockPlanSegmentText, offsetX: dir * 18, durationMs: 160, fromOpacity: 0.2);
                }
                else if (showTotalChanged && _lastLockShowTotalRemaining.HasValue)
                {
                    MotionHelper.PlaySlideFadeIn(LockPlanCountdownText, offsetY: 6, durationMs: 140, fromOpacity: 0.25);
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

        LockCountdownText.Text = timer.FormattedRemaining;
        LockProgressRing.Value = timer.ProgressPercent;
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

    private void LockTogglePauseButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.ToggleStartPause();

    private void LockPlanCountdownButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.FocusTimerService.ToggleCountdownDisplayMode();
        RefreshLockOverlayUi();
    }

    private void LockPlanPrevButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.PreviousSegment();

    private void LockPlanNextButton_Click(object sender, RoutedEventArgs e) =>
        App.CurrentApp.FocusTimerService.NextSegment(skippedEarly: true);

    private void LockFocusTaskFlyout_Opening(object? sender, object e) =>
        LockFocusTaskPicker.Prepare(App.CurrentApp.FocusTimerService.CurrentFocusTaskId);

    private void LockFocusTaskFlyout_Opened(object? sender, object e) =>
        LockFocusTaskPicker.FocusSearchBox();

    private void LockFocusTaskPicker_TaskSelected(object? sender, Guid? taskId)
    {
        LockFocusTaskFlyout.Hide();
        App.CurrentApp.FocusTimerService.SetFocusTask(taskId);
        RefreshLockOverlayUi();
    }

    private void LockFocusTaskPicker_CloseRequested(object? sender, EventArgs e) =>
        LockFocusTaskFlyout.Hide();

    private void LockCompleteTaskButton_Click(object sender, RoutedEventArgs e)
    {
        var task = App.CurrentApp.FocusTimerService.CurrentFocusTask;
        if (task is null) return;
        var completedTitle = task.Title;
        App.CurrentApp.DataService.ToggleTaskCompleted(task.Id, forceValue: true);
        App.CurrentApp.FocusTimerService.SetFocusTask(null);
        RefreshLockOverlayUi();
        ShowBanner("已完成任务", completedTitle, InfoBarSeverity.Success);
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
            UnlockPinInput.Clear();
            App.CurrentApp.FocusTimerService.UnlockForcedFullscreen();
            ShowBanner("已解锁", "密码验证通过", InfoBarSeverity.Success);
        }
        else
        {
            UnlockPinInput.PlayErrorShake();
            UnlockPinInput.Clear();
            UnlockPinInput.FocusInput();
            SetUnlockFeedback("PIN 错误，请重试", isError: true);
        }
    }
}
