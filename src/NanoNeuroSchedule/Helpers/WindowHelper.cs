using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace NanoNeuroSchedule.Helpers;

public static class WindowHelper
{
    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;
    private const int SW_RESTORE = 9;

    public static IntPtr GetWindowHandle(Window window) => WindowNative.GetWindowHandle(window);

    public static AppWindow GetAppWindow(Window window)
    {
        var hwnd = GetWindowHandle(window);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        return AppWindow.GetFromWindowId(windowId);
    }

    public static void ApplyBrandIcon(Window window)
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
            // Safe fallback if icon cannot be loaded.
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

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
