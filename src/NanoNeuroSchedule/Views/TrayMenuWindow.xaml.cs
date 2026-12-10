using System.Runtime.InteropServices;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;
using NanoNeuroSchedule.Services;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;

namespace NanoNeuroSchedule.Views;

public sealed partial class TrayMenuWindow : Window
{
    private const double LogicalWidth = 268.0;

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_APPWINDOW = 0x00040000;
    private const int SW_SHOW = 5;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;
    private const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;

    private bool _isVisible;
    private bool _subscribedToTimer;
    private bool _pressFeedbackAttached;
    private bool _openedAboveCursor = true;
    private long _lastShowTick;
    private long _lastDeactivateHideTick;
    private int _lastCursorPhysX;
    private int _lastCursorPhysY;
    private double _lastAppliedLogicalHeight;
    private Button? _lastFocusedQuickNav;
    private Storyboard? _entranceStoryboard;

    public bool IsMenuVisible => _isVisible;

    public event EventHandler? RestoreRequested;
    public event EventHandler<string>? NavigateRequested;
    public event EventHandler? ToggleMiniRequested;
    public event EventHandler? ExitRequested;

    public TrayMenuWindow()
    {
        InitializeComponent();

        SystemBackdrop = new DesktopAcrylicBackdrop();
        WindowHelper.TrySetAppIcon(this);

        var appWindow = WindowHelper.GetAppWindow(this);
        WindowHelper.TryHideFromSwitchers(this);
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        ConfigurePopupWindowStyles();

        MenuRootGrid.Loaded += (_, _) =>
        {
            ApplyDwmDarkMode();
            if (!_pressFeedbackAttached)
            {
                _pressFeedbackAttached = true;
                MotionHelper.AttachButtonPressFeedbackToTree(MenuRootGrid);
            }
        };
        MenuRootGrid.ActualThemeChanged += (_, _) => ApplyDwmDarkMode();
        Activated += OnWindowActivated;
        Closed += (_, _) => UnsubscribeTimer();
    }

    public bool WasDeactivatedWithin(long ms) =>
        !_isVisible &&
        _lastDeactivateHideTick > 0 &&
        Environment.TickCount64 - _lastDeactivateHideTick <= ms;

    private void ConfigurePopupWindowStyles()
    {
        try
        {
            var hwnd = WindowHelper.GetWindowHandle(this);
            var exStyle = GetWindowLongPtrCompat(hwnd, GWL_EXSTYLE).ToInt64();
            exStyle = (exStyle | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
            SetWindowLongPtrCompat(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
            _ = SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);

            int cornerPref = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

            int borderColor = DWMWA_COLOR_NONE;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
        }
        catch
        {
            // Ignore on unsupported OS configurations.
        }
    }

    private void ApplyDwmDarkMode()
    {
        try
        {
            var hwnd = WindowHelper.GetWindowHandle(this);
            bool isDark = MenuRootGrid.RequestedTheme switch
            {
                ElementTheme.Dark => true,
                ElementTheme.Light => false,
                _ => MenuRootGrid.IsLoaded
                    ? MenuRootGrid.ActualTheme == ElementTheme.Dark
                    : Application.Current.RequestedTheme == ApplicationTheme.Dark
            };
            int useDark = isDark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));

            int borderColor = DWMWA_COLOR_NONE;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
        }
        catch
        {
        }
    }

    public void ApplyTheme(string theme)
    {
        MenuRootGrid.RequestedTheme = Ui.ParseTheme(theme);
        ApplyDwmDarkMode();
    }

    public void ApplyFont(string? fontFamilyName)
    {
        var uiFont = FontHelper.CreateSafeFontFamily(fontFamilyName, FontHelper.DefaultUiFontSource);
        var displayFont = FontHelper.CreateSafeFontFamily(fontFamilyName, FontHelper.DefaultDisplayFontSource);
        FontHelper.ApplyFontToTree(MenuRootGrid, uiFont, displayFont, !string.IsNullOrWhiteSpace(fontFamilyName));
    }

    public void ShowAt(
        int cursorPhysX,
        int cursorPhysY,
        int overdueCount,
        int imminentCount,
        bool isMiniVisible)
    {
        _lastCursorPhysX = cursorPhysX;
        _lastCursorPhysY = cursorPhysY;
        _lastFocusedQuickNav = null;

        ApplyTheme(App.CurrentApp.DataService.Store.AppTheme);
        ApplyFont(App.CurrentApp.DataService.Store.CustomFontFamily);

        RefreshFocusStatusCard();
        RefreshDdlAlert(overdueCount, imminentCount);
        RefreshMiniState(isMiniVisible);

        ApplyWindowBounds(ComputeLogicalHeight(preferActual: false));

        _isVisible = true;
        _lastShowTick = Environment.TickCount64;
        SubscribeTimer();

        var hwnd = WindowHelper.GetWindowHandle(this);
        ShowWindow(hwnd, SW_SHOW);
        SetForegroundWindow(hwnd);
        Activate();

        PlayEntranceAnimation();

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!_isVisible) return;
            MenuContentStack.UpdateLayout();
            double needed = ComputeLogicalHeight(preferActual: true);
            if (Math.Abs(needed - _lastAppliedLogicalHeight) > 0.5)
            {
                ApplyWindowBounds(needed);
            }
        });
    }

    private void SubscribeTimer()
    {
        if (_subscribedToTimer) return;
        App.CurrentApp.FocusTimerService.StateChanged += OnTimerStateChanged;
        _subscribedToTimer = true;
    }

    private void UnsubscribeTimer()
    {
        if (!_subscribedToTimer) return;
        App.CurrentApp.FocusTimerService.StateChanged -= OnTimerStateChanged;
        _subscribedToTimer = false;
    }

    private void OnTimerStateChanged(object? sender, EventArgs e)
    {
        if (!_isVisible) return;
        if (App.CurrentApp.FocusTimerService.IsForcedFullscreenLocked)
        {
            HideMenu();
            return;
        }

        bool wasShown = FocusStatusCard.Visibility == Visibility.Visible;
        RefreshFocusStatusCard();
        bool isShown = FocusStatusCard.Visibility == Visibility.Visible;
        if (wasShown != isShown)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_isVisible)
                {
                    MenuContentStack.UpdateLayout();
                    double needed = ComputeLogicalHeight(preferActual: true);
                    if (Math.Abs(needed - _lastAppliedLogicalHeight) > 0.5)
                    {
                        ApplyWindowBounds(needed);
                    }
                }
            });
        }
    }

    private void RefreshFocusStatusCard()
    {
        var timer = App.CurrentApp.FocusTimerService;
        bool showCard = timer.IsFocusSessionInProgress;
        FocusStatusCard.Visibility = showCard ? Visibility.Visible : Visibility.Collapsed;
        if (!showCard) return;

        bool isRunning = timer.IsRunning;
        bool isBreak = timer.IsCurrentSegmentBreak;
        string stateKey = !isRunning ? "Paused" : (isBreak ? "Break" : "Focus");

        FocusStatusCard.Style = (Style)MenuRootGrid.Resources[stateKey switch
        {
            "Break" => "TrayBreakCardStyle",
            "Paused" => "TrayPausedCardStyle",
            _ => "TrayFocusCardStyle"
        }];

        FocusPhaseDot.Style = Ui.S(stateKey switch
        {
            "Break" => "StatusDotSuccessStyle",
            "Paused" => "StatusDotWarningStyle",
            _ => "PomodoroDotFilledStyle"
        });
        FocusPhaseDot.Width = 7;
        FocusPhaseDot.Height = 7;
        FocusPhaseDot.CornerRadius = new CornerRadius(3.5);
        FocusPhaseDot.Margin = new Thickness(0, 0, 7, 0);

        FocusPhasePill.Style = (Style)MenuRootGrid.Resources[stateKey switch
        {
            "Break" => "TrayBreakPillStyle",
            "Paused" => "TrayPausedPillStyle",
            _ => "TrayFocusPillStyle"
        }];

        FocusPhaseText.Style = Ui.S(stateKey switch
        {
            "Break" => "MetaSuccessTextStyle",
            "Paused" => "MetaWarningTextStyle",
            _ => "TitleTimerFocusTextStyle"
        });
        FocusPhaseText.FontSize = 11;
        FocusPhaseText.FontWeight = FontWeights.SemiBold;

        FocusProgressFill.Style = (Style)MenuRootGrid.Resources[stateKey switch
        {
            "Break" => "TrayBreakProgressStyle",
            "Paused" => "TrayPausedProgressStyle",
            _ => "TrayFocusProgressStyle"
        }];

        FocusCountdownText.Text = timer.FormattedPrimaryCountdown;
        FocusPhaseText.Text = timer.Mode == TimerMode.CustomPlan
            ? (isRunning ? timer.CurrentPlanSubtitle : $"{timer.CurrentPlanSubtitle} · 暂停")
            : timer.Phase switch
            {
                PomodoroPhase.Work => isRunning ? "专注中" : "已暂停",
                PomodoroPhase.ShortBreak => isRunning ? "短休息" : "短休息 · 暂停",
                PomodoroPhase.LongBreak => isRunning ? "长休息" : "长休息 · 暂停",
                _ => "专注"
            };

        var taskTitle = timer.Mode == TimerMode.CustomPlan
            ? (string.IsNullOrWhiteSpace(timer.ActivePreset?.Name) ? "自定义计划" : timer.ActivePreset.Name)
            : (string.IsNullOrWhiteSpace(timer.CurrentFocusTask?.Title) ? "未指定专注项目" : timer.CurrentFocusTask.Title);
        FocusTaskText.Text = taskTitle;

        double progress01 = timer.Mode == TimerMode.CustomPlan &&
                            timer.ShowTotalRemaining &&
                            timer.TotalPlanDuration.TotalSeconds > 0
            ? 1.0 - (timer.TotalPlanRemaining.TotalSeconds / timer.TotalPlanDuration.TotalSeconds)
            : timer.CurrentSegmentProgress01;
        progress01 = Math.Clamp(progress01, 0.0, 1.0);

        if (progress01 <= 0.001)
        {
            FocusProgressFill.Visibility = Visibility.Collapsed;
            FocusProgressFillCol.Width = new GridLength(0, GridUnitType.Star);
            FocusProgressRestCol.Width = new GridLength(1, GridUnitType.Star);
        }
        else if (progress01 >= 0.999)
        {
            FocusProgressFill.Visibility = Visibility.Visible;
            FocusProgressFillCol.Width = new GridLength(1, GridUnitType.Star);
            FocusProgressRestCol.Width = new GridLength(0, GridUnitType.Star);
        }
        else
        {
            FocusProgressFill.Visibility = Visibility.Visible;
            FocusProgressFillCol.Width = new GridLength(progress01, GridUnitType.Star);
            FocusProgressRestCol.Width = new GridLength(1.0 - progress01, GridUnitType.Star);
        }
    }

    private void RefreshDdlAlert(int overdueCount, int imminentCount)
    {
        if (overdueCount <= 0 && imminentCount <= 0)
        {
            DdlAlertButton.Visibility = Visibility.Collapsed;
            return;
        }

        DdlAlertButton.Visibility = Visibility.Visible;
        bool hasOverdue = overdueCount > 0;

        DdlAlertBorder.Style = (Style)MenuRootGrid.Resources[hasOverdue
            ? "TrayDdlOverdueBorderStyle"
            : "TrayDdlSoonBorderStyle"];

        DdlAlertIcon.Style = Ui.S(hasOverdue ? "IconDangerStyle" : "IconWarningStyle");
        DdlAlertIcon.FontSize = 13;
        DdlAlertIcon.Glyph = hasOverdue ? "\uE783" : "\uE7BA";

        DdlAlertText.Style = Ui.S(hasOverdue ? "MetaDangerTextStyle" : "MetaWarningTextStyle");
        DdlAlertText.FontSize = 12;
        DdlAlertText.FontWeight = FontWeights.SemiBold;

        DdlAlertText.Text = (overdueCount, imminentCount) switch
        {
            (> 0, > 0) => $"{overdueCount} 项已逾期 · {imminentCount} 项即将截止",
            (> 0, _) => $"{overdueCount} 项已逾期",
            _ => $"{imminentCount} 项即将截止"
        };
    }

    private void RefreshMiniState(bool isMiniVisible)
    {
        MiniStateBadge.Style = (Style)MenuRootGrid.Resources[isMiniVisible
            ? "TrayMiniOpenBadgeStyle"
            : "TrayMiniClosedBadgeStyle"];
        MiniStateText.Style = Ui.S(isMiniVisible ? "MetaAccentTextStyle" : "CountTextStyle");
        MiniStateText.FontSize = 11;
        MiniStateText.FontWeight = FontWeights.SemiBold;
        MiniStateText.Text = isMiniVisible ? "已开启" : "未开启";

        ToggleMiniIcon.Style = Ui.S(isMiniVisible ? "IconAccentStyle" : "IconSecondaryStyle");
        ToggleMiniIcon.FontSize = 14;
    }

    private void MenuContentStack_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_isVisible) return;
        double needed = ComputeLogicalHeight(preferActual: true);
        if (Math.Abs(needed - _lastAppliedLogicalHeight) > 0.5)
        {
            ApplyWindowBounds(needed);
        }
    }

    private double ComputeLogicalHeight(bool preferActual)
    {
        double chromeVertical = MenuCardBorder.Padding.Top
            + MenuCardBorder.Padding.Bottom
            + MenuCardBorder.BorderThickness.Top
            + MenuCardBorder.BorderThickness.Bottom;

        if (preferActual && MenuContentStack.ActualHeight > 40)
        {
            return Math.Ceiling(MenuContentStack.ActualHeight + chromeVertical);
        }

        double innerWidth = LogicalWidth
            - MenuCardBorder.Padding.Left
            - MenuCardBorder.Padding.Right
            - MenuCardBorder.BorderThickness.Left
            - MenuCardBorder.BorderThickness.Right;

        MenuContentStack.Measure(new Size(innerWidth, double.PositiveInfinity));
        double contentH = Math.Max(MenuContentStack.DesiredSize.Height, MenuContentStack.ActualHeight);
        double total = Math.Ceiling(contentH + chromeVertical);
        return total < 60 ? 260 : total;
    }

    private void ApplyWindowBounds(double logicalHeight)
    {
        _lastAppliedLogicalHeight = logicalHeight;

        double scale = GetMonitorDpiScaleAt(_lastCursorPhysX, _lastCursorPhysY);
        int physWidth = (int)Math.Ceiling(LogicalWidth * scale);
        int physHeight = (int)Math.Ceiling(logicalHeight * scale);

        var appWindow = WindowHelper.GetAppWindow(this);
        if (appWindow.ClientSize.Width > 0 && appWindow.ClientSize.Height > 0)
        {
            physWidth += Math.Max(0, appWindow.Size.Width - appWindow.ClientSize.Width);
            physHeight += Math.Max(0, appWindow.Size.Height - appWindow.ClientSize.Height);
        }

        var cursorPt = new PointInt32(_lastCursorPhysX, _lastCursorPhysY);
        var displayArea = DisplayArea.GetFromPoint(cursorPt, DisplayAreaFallback.Primary);
        var work = displayArea.WorkArea;
        int margin = (int)Math.Round(6 * scale);
        physHeight = Math.Min(physHeight, Math.Max(80, work.Height - 2 * margin));

        int targetX = _lastCursorPhysX + physWidth + margin <= work.X + work.Width
            ? _lastCursorPhysX
            : _lastCursorPhysX - physWidth;

        _openedAboveCursor = _lastCursorPhysY - physHeight >= work.Y + margin;
        int targetY = _openedAboveCursor
            ? _lastCursorPhysY - physHeight
            : _lastCursorPhysY;

        targetX = Math.Clamp(targetX, work.X + margin, Math.Max(work.X + margin, work.X + work.Width - physWidth - margin));
        targetY = Math.Clamp(targetY, work.Y + margin, Math.Max(work.Y + margin, work.Y + work.Height - physHeight - margin));

        appWindow.MoveAndResize(new RectInt32(targetX, targetY, physWidth, physHeight));
    }

    private void PlayEntranceAnimation()
    {
        _entranceStoryboard?.Stop();
        if (!Ui.AnimationsEnabled)
        {
            MenuSlideTransform.Y = 0;
            MenuCardBorder.Opacity = 1;
            return;
        }

        double fromY = _openedAboveCursor ? 6 : -6;
        MenuSlideTransform.Y = fromY;
        MenuCardBorder.Opacity = 0;

        var slide = new DoubleAnimation
        {
            From = fromY,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(120),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(slide, MenuSlideTransform);
        Storyboard.SetTargetProperty(slide, "Y");

        var fade = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = TimeSpan.FromMilliseconds(110),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(fade, MenuCardBorder);
        Storyboard.SetTargetProperty(fade, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(slide);
        sb.Children.Add(fade);
        _entranceStoryboard = sb;
        sb.Begin();
    }

    public void HideMenu()
    {
        if (!_isVisible) return;
        _isVisible = false;
        UnsubscribeTimer();
        _entranceStoryboard?.Stop();
        WindowHelper.HideWindow(this);
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated &&
            _isVisible &&
            Environment.TickCount64 - _lastShowTick > 100)
        {
            _lastDeactivateHideTick = Environment.TickCount64;
            HideMenu();
        }
    }

    private void MenuRootGrid_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            HideMenu();
            e.Handled = true;
            return;
        }

        Button[] quickTiles = [NavTasksButton, NavScheduleButton, NavFocusButton, NavDeadlineButton];
        var focused = MenuRootGrid.XamlRoot is not null
            ? FocusManager.GetFocusedElement(MenuRootGrid.XamlRoot) as Button
            : null;

        if (e.Key is VirtualKey.Left or VirtualKey.Right && focused is not null)
        {
            int tileIdx = Array.IndexOf(quickTiles, focused);
            if (tileIdx >= 0)
            {
                int delta = e.Key == VirtualKey.Right ? 1 : -1;
                int nextIdx = (tileIdx + delta + quickTiles.Length) % quickTiles.Length;
                _lastFocusedQuickNav = quickTiles[nextIdx];
                quickTiles[nextIdx].Focus(FocusState.Keyboard);
                e.Handled = true;
                return;
            }
        }

        if (e.Key is VirtualKey.Up or VirtualKey.Down)
        {
            var stops = new List<Button>(6);
            if (DdlAlertButton.Visibility == Visibility.Visible)
            {
                stops.Add(DdlAlertButton);
            }
            var quickRep = _lastFocusedQuickNav ?? NavTasksButton;
            stops.Add(quickRep);
            stops.Add(RestoreButton);
            stops.Add(ToggleMiniButton);
            stops.Add(SettingsButton);
            stops.Add(ExitButton);

            int currentIdx = -1;
            if (focused is not null)
            {
                if (Array.IndexOf(quickTiles, focused) >= 0)
                {
                    _lastFocusedQuickNav = focused;
                    currentIdx = stops.IndexOf(quickRep);
                }
                else
                {
                    currentIdx = stops.IndexOf(focused);
                }
            }

            int step = e.Key == VirtualKey.Down ? 1 : -1;
            int targetIdx = currentIdx < 0
                ? (step > 0 ? 0 : stops.Count - 1)
                : (currentIdx + step + stops.Count) % stops.Count;

            stops[targetIdx].Focus(FocusState.Keyboard);
            e.Handled = true;
        }
    }

    private void DdlAlertButton_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        NavigateRequested?.Invoke(this, "deadline");
    }

    private void QuickNavButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && !string.IsNullOrWhiteSpace(tag))
        {
            HideMenu();
            NavigateRequested?.Invoke(this, tag);
        }
    }

    private void RestoreButton_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        RestoreRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ToggleMiniButton_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        ToggleMiniRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        NavigateRequested?.Invoke(this, "settings");
    }

    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    private double GetMonitorDpiScaleAt(int physX, int physY)
    {
        try
        {
            var hMon = MonitorFromPoint(new POINT { X = physX, Y = physY }, MONITOR_DEFAULTTONEAREST);
            if (hMon != IntPtr.Zero && GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX > 0)
            {
                return dpiX / 96.0;
            }
        }
        catch
        {
        }
        return WindowHelper.GetDpiScale(this);
    }

    private static IntPtr GetWindowLongPtrCompat(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr newLong) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, newLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, newLong.ToInt32()));

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
