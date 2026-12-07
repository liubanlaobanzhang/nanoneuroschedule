using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using NanoNeuroSchedule.Helpers;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;

namespace NanoNeuroSchedule.Views;

public sealed partial class TrayMenuWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_APPWINDOW = 0x00040000;
    private const int SW_SHOW = 5;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;

    private bool _isVisible;
    private long _lastShowTick;
    private Storyboard? _entranceStoryboard;

    public event EventHandler? RestoreRequested;
    public event EventHandler? ToggleFocusRequested;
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

        MenuRootGrid.ActualThemeChanged += (_, _) => ApplyDwmDarkMode();
        Activated += OnWindowActivated;
    }

    private void ConfigurePopupWindowStyles()
    {
        try
        {
            var hwnd = WindowHelper.GetWindowHandle(this);
            var exStyle = GetWindowLongPtrCompat(hwnd, GWL_EXSTYLE).ToInt64();
            exStyle = (exStyle | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
            SetWindowLongPtrCompat(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));

            int cornerPref = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));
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
            int useDark = MenuRootGrid.ActualTheme == ElementTheme.Dark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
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
        bool isFocusing,
        bool isPausedMidSession,
        bool isWorkPhase,
        string? statusSummary,
        string? taskTitle,
        bool isMiniVisible)
    {
        bool showHeader = (isFocusing || isPausedMidSession) && !string.IsNullOrWhiteSpace(statusSummary);
        FocusStatusHeader.Visibility = showHeader ? Visibility.Visible : Visibility.Collapsed;
        if (showHeader)
        {
            FocusPhaseDot.Style = Ui.S(isWorkPhase ? "PomodoroDotFilledStyle" : "StatusDotSuccessStyle");
            FocusPhaseDot.Width = 7;
            FocusPhaseDot.Height = 7;
            FocusPhaseDot.CornerRadius = new CornerRadius(3.5);
            FocusStatusSummaryText.Text = statusSummary!;
            FocusStatusTaskText.Text = string.IsNullOrWhiteSpace(taskTitle) ? "未指定专注项目" : taskTitle;
        }

        ToggleFocusText.Text = isFocusing ? "关闭专注模式" : "开启专注模式";
        ToggleFocusIcon.Glyph = isFocusing ? "\uE769" : "\uE768";
        ToggleMiniText.Text = isMiniVisible ? "关闭专注悬浮窗" : "开启专注悬浮窗";

        ApplyTheme(App.CurrentApp.DataService.Store.AppTheme);
        ApplyFont(App.CurrentApp.DataService.Store.CustomFontFamily);

        const double logicalWidth = 220;
        MenuCardBorder.Measure(new Size(logicalWidth, 600));
        double logicalHeight = MenuCardBorder.DesiredSize.Height;
        if (logicalHeight < 80)
        {
            logicalHeight = showHeader ? 216 : 162;
        }

        double scale = GetMonitorDpiScaleAt(cursorPhysX, cursorPhysY);
        int physWidth = (int)Math.Ceiling(logicalWidth * scale);
        int physHeight = (int)Math.Ceiling(logicalHeight * scale);

        var cursorPt = new PointInt32(cursorPhysX, cursorPhysY);
        var displayArea = DisplayArea.GetFromPoint(cursorPt, DisplayAreaFallback.Primary);
        var work = displayArea.WorkArea;
        int margin = (int)Math.Round(6 * scale);

        int targetX = cursorPhysX + physWidth + margin <= work.X + work.Width
            ? cursorPhysX
            : cursorPhysX - physWidth;
        int targetY = cursorPhysY - physHeight >= work.Y + margin
            ? cursorPhysY - physHeight
            : cursorPhysY;

        targetX = Math.Clamp(targetX, work.X + margin, Math.Max(work.X + margin, work.X + work.Width - physWidth - margin));
        targetY = Math.Clamp(targetY, work.Y + margin, Math.Max(work.Y + margin, work.Y + work.Height - physHeight - margin));

        var appWindow = WindowHelper.GetAppWindow(this);
        appWindow.MoveAndResize(new RectInt32(targetX, targetY, physWidth, physHeight));

        _isVisible = true;
        _lastShowTick = Environment.TickCount64;

        var hwnd = WindowHelper.GetWindowHandle(this);
        ShowWindow(hwnd, SW_SHOW);
        SetForegroundWindow(hwnd);
        Activate();

        PlayEntranceAnimation();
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

        MenuSlideTransform.Y = 6;
        MenuCardBorder.Opacity = 0;

        var slide = new DoubleAnimation
        {
            From = 6,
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
        _entranceStoryboard?.Stop();
        WindowHelper.HideWindow(this);
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated &&
            _isVisible &&
            Environment.TickCount64 - _lastShowTick > 120)
        {
            HideMenu();
        }
    }

    private void MenuRootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            HideMenu();
            e.Handled = true;
        }
    }

    private void RestoreButton_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        RestoreRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ToggleFocusButton_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        ToggleFocusRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ToggleMiniButton_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        ToggleMiniRequested?.Invoke(this, EventArgs.Empty);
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
