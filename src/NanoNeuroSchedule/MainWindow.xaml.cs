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
    private readonly FocusKeyboardBlocker _keyboardBlocker = new();
    private readonly SemaphoreSlim _uriDialogGate = new(1, 1);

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

        _lockClockTimer = DispatcherQueue.CreateTimer();
        _lockClockTimer.Interval = TimeSpan.FromSeconds(1);
        _lockClockTimer.IsRepeating = true;
        _lockClockTimer.Tick += (_, _) => UpdateLockClock();

        Closed += (_, _) =>
        {
            _lockClockTimer.Stop();
            _keyboardBlocker.Dispose();
        };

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

        _lockClockTimer.Stop();
        _keyboardBlocker.Dispose();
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
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(10, 8, 10, 8),
        Background = Application.Current.Resources["SubtleFillColorSecondaryBrush"] as Brush,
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
            _keyboardBlocker.Enable();
            UpdateLockClock();
            _lockClockTimer.Start();
            UnlockPinBox.Password = string.Empty;
            SetUnlockFeedback(string.Empty, isError: false);
            RefreshLockOverlayUi();
        }
        else
        {
            _lockClockTimer.Stop();
            _keyboardBlocker.Disable();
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
