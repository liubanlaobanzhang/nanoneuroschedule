using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace NanoNeuroSchedule.Helpers;

public static class WindowHelper
{
    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;
    private const int SW_RESTORE = 9;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_APPWINDOW = 0x00040000L;

    public static IntPtr GetWindowHandle(Window window) => WindowNative.GetWindowHandle(window);

    public static AppWindow GetAppWindow(Window window)
    {
        var hwnd = GetWindowHandle(window);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        return AppWindow.GetFromWindowId(windowId);
    }

    public static double GetDpiScale(Window window)
    {
        try
        {
            var dpi = GetDpiForWindow(GetWindowHandle(window));
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch
        {
            return 1.0;
        }
    }

    /// <summary>
    /// Resizes window using logical DIP dimensions adapted to monitor DPI and clamped to the DisplayArea work area.
    /// </summary>
    public static void ResizeDip(Window window, int logicalWidth, int logicalHeight, bool center = false)
    {
        var appWindow = GetAppWindow(window);
        var scale = GetDpiScale(window);
        int physWidth = (int)Math.Round(logicalWidth * scale);
        int physHeight = (int)Math.Round(logicalHeight * scale);

        var displayArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary);
        if (displayArea is not null)
        {
            var work = displayArea.WorkArea;
            physWidth = Math.Min(physWidth, (int)Math.Floor(work.Width * 0.94));
            physHeight = Math.Min(physHeight, (int)Math.Floor(work.Height * 0.94));
            appWindow.Resize(new SizeInt32(physWidth, physHeight));

            if (center)
            {
                var x = work.X + Math.Max(0, (work.Width - physWidth) / 2);
                var y = work.Y + Math.Max(0, (work.Height - physHeight) / 2);
                appWindow.Move(new PointInt32(x, y));
            }
        }
        else
        {
            appWindow.Resize(new SizeInt32(physWidth, physHeight));
        }
    }

    public static void ResizeAndCenter(Window window, int logicalWidth, int logicalHeight) =>
        ResizeDip(window, logicalWidth, logicalHeight, center: true);

    public static void TrySetAppIcon(Window window)
    {
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(iconPath))
            {
                GetAppWindow(window).SetIcon(iconPath);
            }
        }
        catch
        {
            // Ignore if icon cannot be loaded.
        }
    }

    public static void ApplyTitleBarColors(Window window, ElementTheme actualTheme)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        var titleBar = GetAppWindow(window).TitleBar;
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        bool isDark = actualTheme == ElementTheme.Dark;
        if (isDark)
        {
            titleBar.ButtonForegroundColor = Colors.White;
            titleBar.ButtonHoverForegroundColor = Colors.White;
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF);
            titleBar.ButtonPressedForegroundColor = Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF);
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF);
        }
        else
        {
            titleBar.ButtonForegroundColor = Color.FromArgb(0xFF, 0x1A, 0x1A, 0x1A);
            titleBar.ButtonHoverForegroundColor = Colors.Black;
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(0x12, 0x00, 0x00, 0x00);
            titleBar.ButtonPressedForegroundColor = Color.FromArgb(0xAA, 0x00, 0x00, 0x00);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(0x0B, 0x00, 0x00, 0x00);
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(0x77, 0x00, 0x00, 0x00);
        }
    }

    public static void SetAlwaysOnTop(Window window, bool isAlwaysOnTop)
    {
        var appWindow = GetAppWindow(window);
        if (appWindow.Presenter is OverlappedPresenter overlapped)
        {
            overlapped.IsAlwaysOnTop = isAlwaysOnTop;
        }
    }

    public static void SetFullScreen(Window window, bool enable)
    {
        var appWindow = GetAppWindow(window);
        if (enable)
        {
            appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        }
        else
        {
            appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
        }
    }

    public static void HideWindow(Window window)
    {
        var hwnd = GetWindowHandle(window);
        ShowWindow(hwnd, SW_HIDE);
    }

    public static void ShowAndActivateWindow(Window window)
    {
        var hwnd = GetWindowHandle(window);
        ShowWindow(hwnd, SW_SHOW);
        ShowWindow(hwnd, SW_RESTORE);
        SetForegroundWindow(hwnd);
        window.Activate();
    }

    public static void TryHideFromSwitchers(Window window)
    {
        try
        {
            GetAppWindow(window).IsShownInSwitchers = false;
        }
        catch
        {
            // AppWindow.IsShownInSwitchers throws NotImplementedException (E_NOTIMPL) on some Windows/Shell configurations.
        }

        try
        {
            var hwnd = GetWindowHandle(window);
            var exStyle = GetWindowLongPtrCompat(hwnd, GWL_EXSTYLE).ToInt64();
            exStyle = (exStyle | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
            SetWindowLongPtrCompat(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
        }
        catch
        {
            // Ignore on unsupported configurations.
        }
    }

    private static IntPtr GetWindowLongPtrCompat(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr newLong) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, newLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, newLong.ToInt32()));

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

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
