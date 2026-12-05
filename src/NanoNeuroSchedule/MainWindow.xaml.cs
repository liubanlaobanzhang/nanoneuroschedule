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
    private Storyboard? _toastStoryboard;
    private int _toastAnimToken;
    private Storyboard? _timerIconBreathSb;
    private bool _isTimerIconBreathing;
    private Storyboard? _lockOverlayStoryboard;
    private int _lockOverlayToken;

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
            UpdateTimerCapsule();
            UpdateDeadlineCapsules();
            _imminentDdlTimer.Start();
        };
        ContentFrame.Navigated += (_, _) =>
        {
            ApplyCurrentFontToFrame();
            if (ContentFrame.Content is FrameworkElement fe)
            {
                if (fe.IsLoaded)
                {
                    MotionHelper.AttachButtonPressFeedbackToTree(fe);
                }
                else
                {
                    void OnNavPageLoaded(object s, RoutedEventArgs e)
                    {
                        fe.Loaded -= OnNavPageLoaded;
                        MotionHelper.AttachButtonPressFeedbackToTree(fe);
                    }
                    fe.Loaded += OnNavPageLoaded;
                }
            }
        };
        RootContainer.ActualThemeChanged += (_, _) =>
        {
            WindowHelper.ApplyTitleBarColors(this, RootContainer.ActualTheme);
        };
        AppTitleBar.SizeChanged += (_, _) => UpdateTitleBarMetrics();
        TitleTimerCapsuleButton.SizeChanged += (_, _) => UpdateTitleBarPassthrough();
        TitleOverdueDdlButton.SizeChanged += (_, _) => UpdateTitleBarPassthrough();
        TitleImminentDdlButton.SizeChanged += (_, _) => UpdateTitleBarPassthrough();
        App.CurrentApp.DataService.DataChanged += OnDataServiceChangedForTitleBar;

        var timer = App.CurrentApp.FocusTimerService;
        timer.StateChanged += OnFocusTimerStateChanged;
        timer.ForcedFullscreenLockChanged += OnForcedFullscreenLockChanged;
        timer.PhaseCompleted += OnFocusPhaseCompleted;

        RootNavView.SelectedItem = RootNavView.MenuItems[0];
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

        GlobalDetailSlideTransform.X = 0;
        GlobalDetailScrim.Opacity = 1;
        GlobalDetailOverlay.Visibility = Visibility.Visible;

        if (Ui.AnimationsEnabled && (!isVisible || startX > 1))
        {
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
            _detailDrawerStoryboard = sb;
            sb.Begin();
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
        var uiFont = FontHelper.CreateSafeFontFamily(fontFamilyName, FontHelper.DefaultUiFontSource);
        var displayFont = FontHelper.CreateSafeFontFamily(fontFamilyName, FontHelper.DefaultDisplayFontSource);

        Application.Current.Resources["ContentControlThemeFontFamily"] = uiFont;
        Application.Current.Resources["DisplayFontFamily"] = displayFont;

        RootNavView.FontFamily = uiFont;
        GlobalDetailDrawer.FontFamily = uiFont;
        if (ContentFrame.Content is Control pageCtrl)
        {
            pageCtrl.FontFamily = uiFont;
        }

        FontHelper.ApplyFontToTree(RootContainer, uiFont, displayFont);
        App.CurrentApp.SyncMiniTimerFont();
    }

    private void ApplyCurrentFontToFrame()
    {
        if (ContentFrame.Content is not FrameworkElement fe) return;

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

            void AddButtonRect(Button btn)
            {
                if (btn.Visibility != Visibility.Visible || btn.ActualWidth <= 0) return;
                var transform = btn.TransformToVisual(null);
                var bounds = transform.TransformBounds(new Rect(0, 0, btn.ActualWidth, btn.ActualHeight));
                rects.Add(new RectInt32(
                    (int)Math.Floor(bounds.X * scale),
                    (int)Math.Floor(bounds.Y * scale),
                    (int)Math.Ceiling(bounds.Width * scale),
                    (int)Math.Ceiling(bounds.Height * scale)));
            }

            AddButtonRect(TitleOverdueDdlButton);
            AddButtonRect(TitleImminentDdlButton);
            AddButtonRect(TitleTimerCapsuleButton);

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
        _toastStoryboard?.Stop();
        _lockOverlayStoryboard?.Stop();

        App.CurrentApp.DataService.DataChanged -= OnDataServiceChangedForTitleBar;

        var timer = App.CurrentApp.FocusTimerService;
        timer.StateChanged -= OnFocusTimerStateChanged;
        timer.ForcedFullscreenLockChanged -= OnForcedFullscreenLockChanged;
        timer.PhaseCompleted -= OnFocusPhaseCompleted;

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
    }

    public void ShowBanner(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        _toastTimer.Stop();
        _toastAnimToken++;
        _toastStoryboard?.Stop();

        bool wasVisible = ToastContainer.Visibility == Visibility.Visible && ToastContainer.Opacity > 0.1;

        GlobalInfoBar.Title = title;
        GlobalInfoBar.Message = message;
        GlobalInfoBar.Severity = severity;
        GlobalInfoBar.IsOpen = true;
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
                Duration = TimeSpan.FromMilliseconds(200),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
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
            _toastStoryboard = sb;
            sb.Begin();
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
            GlobalInfoBar.IsOpen = false;
            ToastContainer.Visibility = Visibility.Collapsed;
            return;
        }

        int token = ++_toastAnimToken;
        _toastStoryboard?.Stop();

        double startY = ToastSlideTransform.Y;
        double startOpacity = ToastContainer.Opacity;

        var slide = new DoubleAnimation
        {
            From = startY,
            To = 16,
            Duration = TimeSpan.FromMilliseconds(160),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Storyboard.SetTarget(slide, ToastSlideTransform);
        Storyboard.SetTargetProperty(slide, "Y");

        var fade = new DoubleAnimation
        {
            From = startOpacity,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(150),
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
            GlobalInfoBar.IsOpen = false;
            ToastContainer.Visibility = Visibility.Collapsed;
            ToastSlideTransform.Y = 0;
            ToastContainer.Opacity = 1.0;
        };
        _toastStoryboard = sb;
        sb.Begin();
    }

    private void GlobalInfoBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        _toastTimer.Stop();
        _toastAnimToken++;
        _toastStoryboard?.Stop();
        ToastSlideTransform.Y = 0;
        ToastContainer.Opacity = 1.0;
        ToastContainer.Visibility = Visibility.Collapsed;
    }

    private bool _suppressNavSelectionNavigation;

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
        int dir = ContentFrame.Content is null ? 0 : Math.Sign(nextIdx - _currentNavIndex);
        _currentNavIndex = nextIdx;

        ContentFrame.Navigate(targetType, parameter, new SuppressNavigationTransitionInfo());
        ContentFrame.BackStack.Clear();

        if (dir != 0 && ContentFrame.Content is FrameworkElement fe)
        {
            MotionHelper.PlaySlideFadeIn(fe, offsetY: dir * 18, durationMs: 180, fromOpacity: 0.35);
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

        _suppressNavSelectionNavigation = true;
        try
        {
            if (tag == "settings")
            {
                RootNavView.SelectedItem = RootNavView.SettingsItem;
            }
            else
            {
                foreach (var item in RootNavView.MenuItems.OfType<NavigationViewItem>())
                {
                    if (string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!Equals(RootNavView.SelectedItem, item))
                        {
                            RootNavView.SelectedItem = item;
                        }
                        break;
                    }
                }
            }
        }
        finally
        {
            _suppressNavSelectionNavigation = false;
        }

        if (RootNavView.IsPaneOpen)
        {
            RootNavView.IsPaneOpen = false;
        }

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

            if (!TryValidateUriCommand(cmd, out var actionTitle, out var details, out var validationError))
            {
                var err = validationError ?? "无效的 URI 请求。";
                await ShowUriErrorDialogAsync(err, rawUri);
                ShowBanner("URI 执行失败", err, InfoBarSeverity.Error);
                return;
            }

            var confirmed = await ShowUriConfirmDialogAsync(actionTitle, details, rawUri);
            if (!confirmed) return;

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
                    details.Add(("目标列表", DescribeFolderTarget(data, folderParam)));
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
                    !ValidateOptionalDateTime(cmd, "ddl", out var ddlDt, out errorMessage))
                {
                    return false;
                }

                details.Add(("标题", title.Trim()));
                var folderParam = cmd.GetParam("folder") ?? cmd.GetParam("tag");
                if (!string.IsNullOrWhiteSpace(folderParam))
                {
                    details.Add(("列表", DescribeFolderTarget(data, folderParam)));
                }
                if (startDt.HasValue) details.Add(("开始时间", startDt.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm")));
                if (plannedDt.HasValue) details.Add(("计划日期", plannedDt.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm")));
                if (ddlDt.HasValue) details.Add(("截止时间", ddlDt.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm")));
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

    private static string DescribeFolderTarget(DataService data, string folderParam)
    {
        var trimmed = folderParam.Trim();
        var aliasTarget = data.FindFolderByUriAlias(trimmed);
        if (aliasTarget is not null) return $"{aliasTarget.Name}（由标签「{trimmed}」映射）";

        var existing = data.FindFolderByNameOrId(trimmed);
        if (existing is not null) return existing.Name;

        if (Guid.TryParse(trimmed, out _))
        {
            return $"{trimmed}（未匹配到已有列表）";
        }

        if (trimmed.Equals("all", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("completed", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("myday", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("important", StringComparison.OrdinalIgnoreCase) ||
            trimmed is "全部" or "全部任务" or "已完成" or "我的一天" or "重要")
        {
            return trimmed;
        }

        return $"{trimmed}（将自动新建）";
    }

    private async Task<bool> ShowUriConfirmDialogAsync(
        string actionTitle,
        IReadOnlyList<(string Label, string Value)> details,
        string rawUri)
    {
        if (RootContainer.XamlRoot is null) return false;

        var content = new StackPanel { Spacing = 10, MinWidth = 360, MaxWidth = 460 };
        content.Children.Add(new TextBlock
        {
            Text = actionTitle,
            Style = Application.Current.Resources["BodyStrongTextBlockStyle"] as Style,
            TextWrapping = TextWrapping.Wrap
        });

        if (details.Count > 0)
        {
            var grid = new Grid { ColumnSpacing = 12, RowSpacing = 6 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            for (int i = 0; i < details.Count; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = new TextBlock
                {
                    Text = details[i].Label,
                    Style = Ui.S("MetaTextStyle"),
                    VerticalAlignment = VerticalAlignment.Top
                };
                var value = new TextBlock
                {
                    Text = details[i].Value,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 20
                };
                Grid.SetRow(label, i);
                Grid.SetColumn(label, 0);
                Grid.SetRow(value, i);
                Grid.SetColumn(value, 1);
                grid.Children.Add(label);
                grid.Children.Add(value);
            }
            content.Children.Add(grid);
        }

        content.Children.Add(BuildRawUriBox(rawUri));

        var dialog = new ContentDialog
        {
            XamlRoot = RootContainer.XamlRoot,
            RequestedTheme = RootContainer.ActualTheme,
            Title = "确认执行 URI",
            Content = WrapUriDialogScroll(content),
            PrimaryButtonText = "确认执行",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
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
                var folder = data.FindOrCreateFolderForUri(folderParam);
                NavigateToTag("tasks", folder?.Name ?? folderParam);
                ShowBanner("项目清单", cmd.RawUri, InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.CreateTask:
            {
                var title = cmd.GetParam("title")!;
                var folderParam = cmd.GetParam("folder") ?? cmd.GetParam("tag");
                var folder = data.FindOrCreateFolderForUri(folderParam);
                var created = data.AddTask(
                    title: title,
                    folderId: folder?.Id,
                    startDate: cmd.GetDateTimeOffsetParam("start"),
                    plannedDate: cmd.GetDateTimeOffsetParam("planned"),
                    deadline: cmd.GetDateTimeOffsetParam("ddl"),
                    notes: cmd.GetParam("notes"));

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

    private void RootNavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressNavSelectionNavigation) return;

        CloseTaskDetail();
        if (RootNavView.IsPaneOpen)
        {
            RootNavView.IsPaneOpen = false;
        }

        if (args.IsSettingsSelected)
        {
            NavigateFrameTo(typeof(SettingsUriPage), "settings", null);
            return;
        }

        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
        {
            Type? expected = tag switch
            {
                "tasks" => typeof(TasksPage),
                "schedule" => typeof(SchedulePage),
                "focus" => typeof(FocusPage),
                "deadline" => typeof(DeadlinePage),
                _ => null
            };

            if (expected is not null)
            {
                NavigateFrameTo(expected, tag, null);
            }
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
        bool midSession = timer.IsRunning || (timer.Remaining < timer.TotalDuration && timer.Remaining > TimeSpan.Zero);
        bool show = midSession && !timer.IsForcedFullscreenLocked;

        var prevVis = TitleTimerCapsuleButton.Visibility;
        TitleTimerCapsuleButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            bool isWork = timer.Phase == PomodoroPhase.Work;
            if (_lastCapsuleIsWork != isWork)
            {
                TitleTimerCapsuleBorder.Style = Ui.S(isWork ? "FocusCapsuleStyle" : "BreakCapsuleStyle");
                TitleTimerIcon.Style = Ui.S(isWork ? "IconFocusStyle" : "IconSuccessStyle");
                TitleTimerText.Style = Ui.S(isWork ? "TitleTimerFocusTextStyle" : "TitleTimerBreakTextStyle");
                _lastCapsuleIsWork = isWork;
            }

            TitleTimerText.Text = timer.FormattedRemaining;
            TitleTimerStateText.Text = "已暂停";
            TitleTimerStateText.Visibility = timer.IsRunning ? Visibility.Collapsed : Visibility.Visible;
        }

        if (prevVis != TitleTimerCapsuleButton.Visibility)
        {
            if (show)
            {
                MotionHelper.PlaySlideFadeIn(TitleTimerCapsuleButton, offsetY: -4, durationMs: 160, fromOpacity: 0.0, fromScale: 0.94f);
            }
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

        var prevOverdueVis = TitleOverdueDdlButton.Visibility;
        var prevImminentVis = TitleImminentDdlButton.Visibility;

        TitleOverdueDdlButton.Visibility = showOverdue ? Visibility.Visible : Visibility.Collapsed;
        TitleImminentDdlButton.Visibility = showImminent ? Visibility.Visible : Visibility.Collapsed;

        var overdueText = showOverdue ? $"{overdue.Count} 个任务已逾期" : string.Empty;
        var imminentText = showImminent ? $"{imminent.Count} 个任务即将截止" : string.Empty;

        bool changed = prevOverdueVis != TitleOverdueDdlButton.Visibility ||
                       prevImminentVis != TitleImminentDdlButton.Visibility ||
                       !string.Equals(_lastOverdueText, overdueText, StringComparison.Ordinal) ||
                       !string.Equals(_lastImminentText, imminentText, StringComparison.Ordinal);

        if (showOverdue)
        {
            TitleOverdueDdlText.Text = overdueText;
        }
        if (showImminent)
        {
            TitleImminentDdlText.Text = imminentText;
        }

        _lastOverdueText = overdueText;
        _lastImminentText = imminentText;

        if (prevOverdueVis != TitleOverdueDdlButton.Visibility && showOverdue)
        {
            MotionHelper.PlaySlideFadeIn(TitleOverdueDdlButton, offsetY: -4, durationMs: 160, fromOpacity: 0.0, fromScale: 0.94f);
        }
        if (prevImminentVis != TitleImminentDdlButton.Visibility && showImminent)
        {
            MotionHelper.PlaySlideFadeIn(TitleImminentDdlButton, offsetY: -4, durationMs: 160, fromOpacity: 0.0, fromScale: 0.94f);
        }

        if (changed)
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
            itemBtn.Click += (_, _) =>
            {
                flyout.Hide();
                OpenTaskDetail(capturedId);
            };
            listPanel.Children.Add(itemBtn);
        }

        FontHelper.ApplyCurrentFontTo(listPanel);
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

        WindowHelper.SetFullScreen(this, isLocked);

        if (isLocked)
        {
            ForcedFullscreenOverlay.Opacity = 1.0;
            MotionHelper.AnimateScale(ForcedFullscreenOverlay, 1.0f, 0);
            ForcedFullscreenOverlay.Visibility = Visibility.Visible;
            MainShellGrid.Visibility = Visibility.Collapsed;
            AppTitleBar.Visibility = Visibility.Collapsed;
            UpdateTimerCapsule();
            UpdateDeadlineCapsules();

            _keyboardBlocker.Enable();
            UpdateLockClock();
            _lockClockTimer.Start();
            UnlockPinInput.Clear();
            SetUnlockFeedback(string.Empty, isError: false);
            RefreshLockOverlayUi();
            DispatcherQueue.TryEnqueue(() => FontHelper.ApplyCurrentFontTo(ForcedFullscreenOverlay));
            MotionHelper.PlaySlideFadeIn(ForcedFullscreenOverlay, durationMs: 220, fromOpacity: 0.0, fromScale: 1.03f);
        }
        else
        {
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
            };
            _lockOverlayStoryboard = sb;
            sb.Begin();
        }
    }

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
            _ => ("休息结束", "已自动开始专注")
        };
        if (timer.IsForcedFullscreenLocked)
        {
            SetUnlockFeedback($"{title}，{message}", isError: false);
        }
        ShowBanner(title, message, InfoBarSeverity.Success);
    }

    private void SetUnlockFeedback(string text, bool isError)
    {
        UnlockFeedbackText.Text = text;
        UnlockFeedbackText.Style = Ui.S(isError ? "MetaDangerTextStyle" : "MetaTextStyle");
        UnlockFeedbackText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RefreshLockOverlayUi()
    {
        var timer = App.CurrentApp.FocusTimerService;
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

            if (task.Deadline.HasValue)
            {
                var rem = Ui.RemainingDescription(task);
                LockFocusTaskMetaText.Text = string.IsNullOrEmpty(rem)
                    ? $"截止 {Ui.RelativeDateTimeText(task.Deadline.Value)}"
                    : $"截止 {Ui.RelativeDateTimeText(task.Deadline.Value)} · {rem}";
                var urgency = Ui.DeadlineUrgency(task);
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
            UnlockPinInput.Clear();
            App.CurrentApp.FocusTimerService.UnlockForcedFullscreen();
            ShowBanner("已解锁", "密码验证通过", InfoBarSeverity.Success);
        }
        else
        {
            UnlockPinInput.PlayErrorShake();
            UnlockPinInput.Clear();
            UnlockPinInput.FocusInput();
            SetUnlockFeedback("密码不正确", isError: true);
        }
    }
}
