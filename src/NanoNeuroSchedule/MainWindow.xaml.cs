using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;
using NanoNeuroSchedule.Services;
using NanoNeuroSchedule.Views;

namespace NanoNeuroSchedule;

public sealed partial class MainWindow : Window
{
    private bool _allowForcedClose;

    public MainWindow()
    {
        InitializeComponent();

        // Integrated Fluent 2 Title Bar + Brand Icon
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        WindowHelper.ApplyBrandIcon(this);

        var appWindow = WindowHelper.GetAppWindow(this);
        appWindow.Resize(new Windows.Graphics.SizeInt32(1100, 800));
        appWindow.Closing += OnAppWindowClosing;

        var timer = App.CurrentApp.FocusTimerService;
        timer.StateChanged += OnFocusTimerStateChanged;
        timer.ForcedFullscreenLockChanged += OnForcedFullscreenLockChanged;
        timer.PhaseCompleted += OnFocusPhaseCompleted;

        ContentFrame.Navigated += (_, _) => ApplyFontToCurrentPage();
        ApplyCustomFont(App.CurrentApp.DataService.Store.FocusSettings.CustomFontFamily);

        RootNavView.SelectedItem = RootNavView.MenuItems[0];
        ContentFrame.Navigate(typeof(TasksPage));
        RefreshTitleBarFocusPill();
    }

    public ElementTheme CurrentTheme
    {
        get => RootContainer.RequestedTheme;
        set => RootContainer.RequestedTheme = value;
    }

    public void ApplyCustomFont(string? fontFamilyName)
    {
        var font = string.IsNullOrWhiteSpace(fontFamilyName)
            ? new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI Variable Text, Segoe UI")
            : new Microsoft.UI.Xaml.Media.FontFamily(fontFamilyName.Trim());

        Application.Current.Resources["ContentControlThemeFontFamily"] = font;
        Application.Current.Resources["DisplayFontFamily"] = font;
        RootNavView.FontFamily = font;
        ApplyFontToCurrentPage();
    }

    private void ApplyFontToCurrentPage()
    {
        var fontName = App.CurrentApp.DataService.Store.FocusSettings.CustomFontFamily;
        var font = string.IsNullOrWhiteSpace(fontName)
            ? new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI Variable Text, Segoe UI")
            : new Microsoft.UI.Xaml.Media.FontFamily(fontName.Trim());

        if (ContentFrame.Content is Control page)
        {
            page.FontFamily = font;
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
            UnlockFeedbackText.Text = "强制全屏已锁定：请通过 Passkey 或 6 位密码验证后解除，再关闭窗口。";
            return;
        }

        App.CurrentApp.TrayIconService.Dispose();
    }

    public void ShowBanner(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        GlobalInfoBar.Title = title;
        GlobalInfoBar.Message = message;
        GlobalInfoBar.Severity = severity;
        GlobalInfoBar.IsOpen = true;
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

        ContentFrame.Navigate(targetType, parameter);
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
                NavigateToTag("tasks", cmd.GetParam("folder"));
                ShowBanner("URI 导航", $"已打开项目清单 ({rawUri})", InfoBarSeverity.Success);
                break;

            case UriRouteAction.CreateTask:
            {
                var title = cmd.GetParam("title");
                if (string.IsNullOrWhiteSpace(title))
                {
                    NavigateToTag("tasks");
                    ShowBanner("URI 参数不足", "nanoneuro://task/new 需要提供 title 参数。", InfoBarSeverity.Warning);
                    return;
                }

                var folder = data.FindFolderByNameOrId(cmd.GetParam("folder"));
                var created = data.AddTask(
                    title: title,
                    folderId: folder?.Id,
                    startDate: cmd.GetDateTimeOffsetParam("start"),
                    plannedDate: cmd.GetDateTimeOffsetParam("planned"),
                    deadline: cmd.GetDateTimeOffsetParam("ddl"),
                    notes: cmd.GetParam("notes"));

                NavigateToTag("tasks", folder?.Name);
                ShowBanner("URI 新增任务成功", $"已创建任务「{created.Title}」", InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.CompleteTask:
            {
                var taskId = cmd.GetGuidParam("id");
                if (taskId.HasValue && data.ToggleTaskCompleted(taskId.Value, forceValue: true))
                {
                    ShowBanner("URI 核销成功", $"已将任务 {taskId.Value} 标记为完成。", InfoBarSeverity.Success);
                }
                else
                {
                    ShowBanner("URI 核销失败", "未找到对应的任务 ID。", InfoBarSeverity.Warning);
                }
                break;
            }

            case UriRouteAction.OpenSchedule:
            {
                var dt = cmd.GetDateTimeOffsetParam("date");
                DateOnly? targetDate = dt.HasValue ? DateOnly.FromDateTime(dt.Value.LocalDateTime) : null;
                NavigateToTag("schedule", targetDate);
                ShowBanner("URI 导航", $"已打开时间安排 ({targetDate?.ToString("yyyy-MM-dd") ?? "今天"})", InfoBarSeverity.Success);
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

                ShowBanner("URI 专注模式", $"已响应专注模式指令 ({rawUri})", InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.OpenDeadline:
            {
                var dt = cmd.GetDateTimeOffsetParam("week");
                DateOnly? weekDate = dt.HasValue ? DateOnly.FromDateTime(dt.Value.LocalDateTime) : null;
                NavigateToTag("deadline", weekDate);
                ShowBanner("URI 导航", "已打开 Deadline 展示。", InfoBarSeverity.Success);
                break;
            }

            case UriRouteAction.OpenSettings:
                NavigateToTag("settings");
                break;

            default:
                ShowBanner("无法识别的 URI", $"未匹配路由：{rawUri}", InfoBarSeverity.Error);
                break;
        }
    }

    private void RootNavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            if (ContentFrame.CurrentSourcePageType != typeof(SettingsUriPage))
            {
                ContentFrame.Navigate(typeof(SettingsUriPage));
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
                ContentFrame.Navigate(expected);
            }
        }
    }

    private void TitleBarFocusPill_Click(object sender, RoutedEventArgs e)
    {
        NavigateToTag("focus");
    }

    private void OnFocusTimerStateChanged(object? sender, EventArgs e)
    {
        RefreshTitleBarFocusPill();
        if (ForcedFullscreenOverlay.Visibility == Visibility.Visible)
        {
            RefreshLockOverlayUi();
        }
    }

    private void RefreshTitleBarFocusPill()
    {
        var timer = App.CurrentApp.FocusTimerService;
        bool show = timer.IsRunning || (timer.Remaining < timer.TotalDuration && timer.Remaining > TimeSpan.Zero);
        TitleBarFocusPill.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            TitleBarFocusTimeText.Text = timer.FormattedRemaining;
            var taskTitle = timer.CurrentFocusTask?.Title;
            TitleBarFocusTaskText.Text = string.IsNullOrWhiteSpace(taskTitle) ? "专注计时中" : $"· {taskTitle}";
        }
    }

    private void OnForcedFullscreenLockChanged(object? sender, bool isLocked)
    {
        WindowHelper.SetFullScreen(this, isLocked);
        ForcedFullscreenOverlay.Visibility = isLocked ? Visibility.Visible : Visibility.Collapsed;
        MainShellGrid.Visibility = isLocked ? Visibility.Collapsed : Visibility.Visible;

        if (isLocked)
        {
            UnlockPinBox.Password = string.Empty;
            UnlockFeedbackText.Text = App.CurrentApp.SecurityAuthService.HasRegisteredPasskey
                ? "已绑定 Passkey，也可使用 6 位数字密码解锁。"
                : "尚未绑定 Passkey，请使用 6 位数字密码解锁（初始默认密码 123456）。";
            RefreshLockOverlayUi();
        }
    }

    private void OnFocusPhaseCompleted(object? sender, EventArgs e)
    {
        ShowBanner("番茄钟完成", "本轮计时已结束！", InfoBarSeverity.Success);
    }

    private void RefreshLockOverlayUi()
    {
        var timer = App.CurrentApp.FocusTimerService;
        LockCountdownText.Text = timer.FormattedRemaining;
        LockProgressRing.Value = timer.ProgressPercent;
        LockPhaseLabelText.Text = timer.IsRunning ? "专注计时中" : "计时已暂停";
        LockTogglePauseButton.Content = timer.IsRunning ? "暂停计时" : "继续计时";

        var task = timer.CurrentFocusTask;
        if (task is not null)
        {
            LockFocusTaskTitleText.Text = task.Title;
            var folder = App.CurrentApp.DataService.GetFolderName(task.FolderId);
            var ddl = task.Deadline.HasValue ? task.Deadline.Value.ToLocalTime().ToString("MM/dd HH:mm") : "无 DDL";
            LockFocusTaskMetaText.Text = $"{folder}  ·  DDL {ddl}  ·  {(task.IsCompleted ? "已完成" : "进行中")}";
            LockCompleteTaskButton.IsEnabled = !task.IsCompleted;
        }
        else
        {
            LockFocusTaskTitleText.Text = "未选择专注项目";
            LockFocusTaskMetaText.Text = "可在专注模式中选择任意待办任务进行绑定。";
            LockCompleteTaskButton.IsEnabled = false;
        }
    }

    private void LockTogglePauseButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.FocusTimerService.ToggleStartPause();
    }

    private void LockCompleteTaskButton_Click(object sender, RoutedEventArgs e)
    {
        var task = App.CurrentApp.FocusTimerService.CurrentFocusTask;
        if (task is null) return;
        App.CurrentApp.DataService.ToggleTaskCompleted(task.Id, forceValue: true);
        RefreshLockOverlayUi();
        UnlockFeedbackText.Text = $"任务「{task.Title}」已核销完成！";
    }

    private async void UnlockWithPasskeyButton_Click(object sender, RoutedEventArgs e)
    {
        UnlockWithPasskeyButton.IsEnabled = false;
        UnlockFeedbackText.Text = "正在调用 Windows WebAuthn Passkey 验证...";
        try
        {
            var hwnd = WindowHelper.GetWindowHandle(this);
            var result = await App.CurrentApp.SecurityAuthService.VerifyPasskeyAsync(hwnd);
            if (result.Success)
            {
                App.CurrentApp.FocusTimerService.UnlockForcedFullscreen();
                ShowBanner("已解除强制全屏", "通过 Windows WebAuthn Passkey 验证解锁。", InfoBarSeverity.Success);
            }
            else
            {
                UnlockFeedbackText.Text = result.Message;
            }
        }
        finally
        {
            UnlockWithPasskeyButton.IsEnabled = true;
        }
    }

    private void UnlockWithPinButton_Click(object sender, RoutedEventArgs e)
    {
        var pin = UnlockPinBox.Password;
        if (App.CurrentApp.SecurityAuthService.VerifyPin(pin))
        {
            UnlockPinBox.Password = string.Empty;
            App.CurrentApp.FocusTimerService.UnlockForcedFullscreen();
            ShowBanner("已解除强制全屏", "通过 6 位数字密码验证解锁。", InfoBarSeverity.Success);
        }
        else
        {
            UnlockFeedbackText.Text = "6 位密码不正确，请重试。";
        }
    }
}
