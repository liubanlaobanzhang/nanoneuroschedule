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

    public Guid? ActiveDetailTaskId => GlobalDetailOverlay.Visibility == Visibility.Visible
        ? GlobalDetailDrawer.CurrentTaskId
        : null;

    public event EventHandler<Guid?>? ActiveDetailTaskChanged;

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

        RootContainer.Loaded += (_, _) =>
        {
            ApplyTheme(App.CurrentApp.DataService.Store.AppTheme);
            ApplyFont(App.CurrentApp.DataService.Store.CustomFontFamily);
            UpdateTitleBarMetrics();
            UpdateTimerCapsule();
        };
        ContentFrame.Navigated += (_, _) => ApplyCurrentFontToFrame();
        RootContainer.ActualThemeChanged += (_, _) =>
        {
            WindowHelper.ApplyTitleBarColors(this, RootContainer.ActualTheme);
        };
        AppTitleBar.SizeChanged += (_, _) => UpdateTitleBarMetrics();
        TitleTimerCapsuleButton.SizeChanged += (_, _) => UpdateTitleBarPassthrough();

        var timer = App.CurrentApp.FocusTimerService;
        timer.StateChanged += OnFocusTimerStateChanged;
        timer.ForcedFullscreenLockChanged += OnForcedFullscreenLockChanged;
        timer.PhaseCompleted += OnFocusPhaseCompleted;

        RootNavView.SelectedItem = RootNavView.MenuItems[0];
        NavigateToTag("tasks");
    }

    public void OpenTaskDetail(Guid taskId)
    {
        GlobalDetailDrawer.LoadTask(taskId);
        GlobalDetailOverlay.Visibility = Visibility.Visible;
        ActiveDetailTaskChanged?.Invoke(this, taskId);
    }

    public void CloseTaskDetail()
    {
        if (GlobalDetailOverlay.Visibility != Visibility.Visible) return;
        GlobalDetailDrawer.ClearTask();
        GlobalDetailOverlay.Visibility = Visibility.Collapsed;
        ActiveDetailTaskChanged?.Invoke(this, null);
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
        var fontName = App.CurrentApp.DataService.Store.CustomFontFamily;
        var uiFont = FontHelper.CreateSafeFontFamily(fontName, FontHelper.DefaultUiFontSource);
        var displayFont = FontHelper.CreateSafeFontFamily(fontName, FontHelper.DefaultDisplayFontSource);

        if (ContentFrame.Content is Control pageCtrl)
        {
            pageCtrl.FontFamily = uiFont;
        }
        if (ContentFrame.Content is DependencyObject dobj)
        {
            DispatcherQueue.TryEnqueue(() => FontHelper.ApplyFontToTree(dobj, uiFont, displayFont));
        }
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

            if (TitleTimerCapsuleButton.Visibility != Visibility.Visible || TitleTimerCapsuleButton.ActualWidth <= 0)
            {
                nonClient.ClearRegionRects(NonClientRegionKind.Passthrough);
                return;
            }

            var scale = RootContainer.XamlRoot.RasterizationScale;
            var transform = TitleTimerCapsuleButton.TransformToVisual(null);
            var bounds = transform.TransformBounds(new Rect(0, 0, TitleTimerCapsuleButton.ActualWidth, TitleTimerCapsuleButton.ActualHeight));
            var rect = new RectInt32(
                (int)Math.Floor(bounds.X * scale),
                (int)Math.Floor(bounds.Y * scale),
                (int)Math.Ceiling(bounds.Width * scale),
                (int)Math.Ceiling(bounds.Height * scale));
            nonClient.SetRegionRects(NonClientRegionKind.Passthrough, [rect]);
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

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_allowForcedClose && App.CurrentApp.FocusTimerService.IsForcedFullscreenLocked)
        {
            args.Cancel = true;
            SetUnlockFeedback("请先验证解锁。", isError: true);
            return;
        }

        App.CurrentApp.TrayIconService.Dispose();
        App.CurrentApp.SoundService.Dispose();
    }

    public void ShowBanner(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        _toastTimer.Stop();
        GlobalInfoBar.Title = title;
        GlobalInfoBar.Message = message;
        GlobalInfoBar.Severity = severity;
        GlobalInfoBar.IsOpen = true;
        ToastHost.Visibility = Visibility.Visible;

        if (severity != InfoBarSeverity.Error)
        {
            _toastTimer.Start();
        }
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        GlobalInfoBar.IsOpen = false;
        ToastHost.Visibility = Visibility.Collapsed;
    }

    private void GlobalInfoBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        _toastTimer.Stop();
        ToastHost.Visibility = Visibility.Collapsed;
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

        if (RootNavView.IsPaneOpen)
        {
            RootNavView.IsPaneOpen = false;
        }

        ContentFrame.Navigate(targetType, parameter, new EntranceNavigationTransitionInfo());
    }

    public void NavigateToFocusWithTask(Guid taskId)
    {
        App.CurrentApp.FocusTimerService.SetFocusTask(taskId);
        NavigateToTag("focus");
    }

    public void ExecuteUri(string rawUri)
    {
        var cmd = UriNavigationService.Parse(rawUri);
        var data = App.CurrentApp.DataService;
        var timer = App.CurrentApp.FocusTimerService;

        switch (cmd.Action)
        {
            case UriRouteAction.OpenTasks:
            {
                var folderParam = cmd.GetParam("folder");
                var folder = data.FindOrCreateFolderByNameOrId(folderParam);
                NavigateToTag("tasks", folder?.Name ?? folderParam);
                ShowBanner("项目清单", rawUri, InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.CreateTask:
            {
                var title = cmd.GetParam("title");
                if (string.IsNullOrWhiteSpace(title))
                {
                    NavigateToTag("tasks");
                    ShowBanner("参数不足", "缺少 title 参数", InfoBarSeverity.Warning);
                    return;
                }

                var folder = data.FindOrCreateFolderByNameOrId(cmd.GetParam("folder"));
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
                var taskId = cmd.GetGuidParam("id");
                if (taskId.HasValue && data.ToggleTaskCompleted(taskId.Value, forceValue: true))
                {
                    ShowBanner("已完成", taskId.Value.ToString(), InfoBarSeverity.Success);
                }
                else
                {
                    ShowBanner("未找到任务", "无效的任务 ID", InfoBarSeverity.Warning);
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

                ShowBanner("专注模式", rawUri, InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.OpenDeadline:
            {
                var dt = cmd.GetDateTimeOffsetParam("week");
                DateOnly? weekDate = dt.HasValue ? DateOnly.FromDateTime(dt.Value.LocalDateTime) : null;
                NavigateToTag("deadline", weekDate);
                ShowBanner("Deadline", rawUri, InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.OpenSettings:
                NavigateToTag("settings");
                break;

            default:
                ShowBanner("无效 URI", rawUri, InfoBarSeverity.Error);
                break;
        }
    }

    private void RootNavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        CloseTaskDetail();
        if (RootNavView.IsPaneOpen)
        {
            RootNavView.IsPaneOpen = false;
        }

        if (args.IsSettingsSelected)
        {
            if (ContentFrame.CurrentSourcePageType != typeof(SettingsUriPage))
            {
                ContentFrame.Navigate(typeof(SettingsUriPage), null, new EntranceNavigationTransitionInfo());
            }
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

            if (expected is not null && ContentFrame.CurrentSourcePageType != expected)
            {
                ContentFrame.Navigate(expected, null, new EntranceNavigationTransitionInfo());
            }
        }
    }

    private void TitleTimerCapsuleButton_Click(object sender, RoutedEventArgs e)
    {
        NavigateToTag("focus");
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
            TitleTimerText.Text = timer.FormattedRemaining;
            TitleTimerStateText.Text = "已暂停";
            TitleTimerStateText.Visibility = timer.IsRunning ? Visibility.Collapsed : Visibility.Visible;
        }

        if (prevVis != TitleTimerCapsuleButton.Visibility)
        {
            DispatcherQueue.TryEnqueue(UpdateTitleBarPassthrough);
        }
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
        WindowHelper.SetFullScreen(this, isLocked);
        ForcedFullscreenOverlay.Visibility = isLocked ? Visibility.Visible : Visibility.Collapsed;
        MainShellGrid.Visibility = isLocked ? Visibility.Collapsed : Visibility.Visible;
        AppTitleBar.Visibility = isLocked ? Visibility.Collapsed : Visibility.Visible;
        UpdateTimerCapsule();

        if (isLocked)
        {
            UnlockPinBox.Password = string.Empty;
            SetUnlockFeedback(string.Empty, isError: false);
            RefreshLockOverlayUi();
        }
    }

    private void OnFocusPhaseCompleted(object? sender, EventArgs e)
    {
        App.CurrentApp.SoundService.PlayTaskCompleted();

        var timer = App.CurrentApp.FocusTimerService;
        var (title, message) = timer.LastCompletedPhase switch
        {
            PomodoroPhase.Work => ("专注完成", timer.Phase == PomodoroPhase.LongBreak ? "已切换至长休息" : "已切换至短休息"),
            _ => ("休息结束", "已切换至专注")
        };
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
                LockFocusTaskDot.Background = new SolidColorBrush(Ui.FolderColor(folder));
                LockFocusTaskDot.Visibility = Visibility.Visible;
            }
            else
            {
                LockFocusTaskDot.Visibility = Visibility.Collapsed;
            }
            LockFocusTaskTitleText.Text = task.Title;

            LockFocusTaskMetaText.Text = task.Deadline.HasValue
                ? Ui.RelativeDateTimeText(task.Deadline.Value)
                : string.Empty;
            LockFocusTaskMetaText.Visibility = string.IsNullOrEmpty(LockFocusTaskMetaText.Text)
                ? Visibility.Collapsed
                : Visibility.Visible;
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
        LockFocusTaskFlyout.Items.Clear();
        var data = App.CurrentApp.DataService;
        var timer = App.CurrentApp.FocusTimerService;
        var currentId = timer.CurrentFocusTaskId;

        var tasks = data.Store.Tasks
            .OrderBy(t => t.IsCompleted)
            .ThenByDescending(t => t.IsImportant)
            .ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue)
            .Take(20)
            .ToList();

        if (tasks.Count == 0)
        {
            LockFocusTaskFlyout.Items.Add(new MenuFlyoutItem
            {
                Text = "暂无任务",
                IsEnabled = false
            });
            return;
        }

        foreach (var task in tasks)
        {
            var capturedId = task.Id;
            var item = new ToggleMenuFlyoutItem
            {
                Text = task.IsCompleted ? $"{task.Title} (已完成)" : task.Title,
                IsChecked = currentId == capturedId
            };
            item.Click += (_, _) =>
            {
                timer.SetFocusTask(capturedId);
                RefreshLockOverlayUi();
            };
            LockFocusTaskFlyout.Items.Add(item);
        }

        if (currentId.HasValue)
        {
            LockFocusTaskFlyout.Items.Add(new MenuFlyoutSeparator());
            var clearItem = new MenuFlyoutItem
            {
                Text = "取消绑定",
                Icon = Ui.Icon("\uE711")
            };
            clearItem.Click += (_, _) =>
            {
                timer.SetFocusTask(null);
                RefreshLockOverlayUi();
            };
            LockFocusTaskFlyout.Items.Add(clearItem);
        }
    }

    private void LockCompleteTaskButton_Click(object sender, RoutedEventArgs e)
    {
        var task = App.CurrentApp.FocusTimerService.CurrentFocusTask;
        if (task is null) return;
        App.CurrentApp.DataService.ToggleTaskCompleted(task.Id, forceValue: true);
        RefreshLockOverlayUi();
        SetUnlockFeedback($"已完成「{task.Title}」", isError: false);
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

    private void UnlockPinBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            TryUnlockWithPin();
        }
    }

    private void UnlockWithPinButton_Click(object sender, RoutedEventArgs e) => TryUnlockWithPin();

    private void TryUnlockWithPin()
    {
        var pin = UnlockPinBox.Password;
        if (App.CurrentApp.SecurityAuthService.VerifyPin(pin))
        {
            UnlockPinBox.Password = string.Empty;
            App.CurrentApp.FocusTimerService.UnlockForcedFullscreen();
            ShowBanner("已解锁", "密码验证通过", InfoBarSeverity.Success);
        }
        else
        {
            SetUnlockFeedback("密码不正确", isError: true);
        }
    }
}
