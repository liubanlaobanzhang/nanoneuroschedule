using System.Runtime.InteropServices;

namespace NanoNeuroSchedule.Services;

/// <summary>
/// Native Win32 system tray icon (Shell_NotifyIconW) displaying a programmatically drawn tomato icon.
/// Supports left-click restore and right-click context menu.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const int WM_APP = 0x8000;
    private const int WM_TRAYICON = WM_APP + 101;
    private const int WM_COMMAND = 0x0111;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;

    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint TPM_RIGHTBUTTON = 0x0002;

    private const uint CMD_RESTORE = 1001;
    private const uint CMD_TOGGLE_PAUSE = 1002;
    private const uint CMD_TOGGLE_TOPMOST = 1003;
    private const uint CMD_EXIT = 1004;

    private readonly string _windowClassName = $"NanoNeuroTray_{Guid.NewGuid():N}";
    private readonly WndProcDelegate _wndProcDelegate;
    private IntPtr _hwnd;
    private IntPtr _tomatoIcon;
    private bool _isVisible;
    private bool _disposed;

    public bool IsVisible => _isVisible;
    public Func<(bool IsFocusing, bool IsMiniVisible)>? MenuStateProvider { get; set; }

    public event EventHandler? RestoreRequested;
    public event EventHandler? TogglePauseRequested;
    public event EventHandler? ToggleTopMostRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        _wndProcDelegate = WndProc;
        CreateMessageWindow();
        _tomatoIcon = TryLoadAppIcon();
        if (_tomatoIcon == IntPtr.Zero)
        {
            _tomatoIcon = CreateTomatoIcon(32);
        }
    }

    private static IntPtr TryLoadAppIcon()
    {
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (!File.Exists(iconPath)) return IntPtr.Zero;
            const uint IMAGE_ICON = 1;
            const uint LR_LOADFROMFILE = 0x0010;
            return LoadImageW(IntPtr.Zero, iconPath, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    public void Show(string tooltip)
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;

        var data = CreateNotifyIconData(tooltip);
        if (!_isVisible)
        {
            Shell_NotifyIconW(NIM_ADD, ref data);
            _isVisible = true;
        }
        else
        {
            Shell_NotifyIconW(NIM_MODIFY, ref data);
        }
    }

    public void UpdateTooltip(string tooltip)
    {
        if (_disposed || !_isVisible || _hwnd == IntPtr.Zero) return;
        var data = CreateNotifyIconData(tooltip);
        Shell_NotifyIconW(NIM_MODIFY, ref data);
    }

    public void Hide()
    {
        if (_disposed || !_isVisible || _hwnd == IntPtr.Zero) return;
        var data = new NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1
        };
        Shell_NotifyIconW(NIM_DELETE, ref data);
        _isVisible = false;
    }

    private NOTIFYICONDATA CreateNotifyIconData(string tooltip)
    {
        var safeTip = string.IsNullOrWhiteSpace(tooltip) ? "NanoNeuro WorkBench" : tooltip;
        if (safeTip.Length > 120) safeTip = safeTip[..120];

        return new NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _tomatoIcon,
            szTip = safeTip
        };
    }

    private void CreateMessageWindow()
    {
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            hInstance = GetModuleHandleW(null),
            lpszClassName = _windowClassName
        };

        RegisterClassExW(ref wc);
        _hwnd = CreateWindowExW(
            0,
            _windowClassName,
            "NanoNeuro WorkBench Tray Host",
            0,
            0, 0, 0, 0,
            IntPtr.Zero,
            IntPtr.Zero,
            wc.hInstance,
            IntPtr.Zero);
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_TRAYICON)
        {
            var mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg is WM_LBUTTONUP or WM_LBUTTONDBLCLK)
            {
                RestoreRequested?.Invoke(this, EventArgs.Empty);
                return IntPtr.Zero;
            }
            if (mouseMsg == WM_RBUTTONUP)
            {
                ShowContextMenu();
                return IntPtr.Zero;
            }
        }
        else if (msg == WM_COMMAND)
        {
            var cmd = (uint)(wParam.ToInt64() & 0xFFFF);
            switch (cmd)
            {
                case CMD_RESTORE:
                    RestoreRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CMD_TOGGLE_PAUSE:
                    TogglePauseRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CMD_TOGGLE_TOPMOST:
                    ToggleTopMostRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CMD_EXIT:
                    ExitRequested?.Invoke(this, EventArgs.Empty);
                    break;
            }
            return IntPtr.Zero;
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowContextMenu()
    {
        var hMenu = CreatePopupMenu();
        if (hMenu == IntPtr.Zero) return;

        try
        {
            var (isFocusing, isMiniVisible) = MenuStateProvider?.Invoke() ?? (false, false);

            AppendMenuW(hMenu, MF_STRING, CMD_RESTORE, "显示主窗口");
            AppendMenuW(hMenu, MF_SEPARATOR, 0, null);
            AppendMenuW(hMenu, MF_STRING, CMD_TOGGLE_PAUSE, isFocusing ? "关闭专注模式" : "开启专注模式");
            AppendMenuW(hMenu, MF_STRING, CMD_TOGGLE_TOPMOST, isMiniVisible ? "关闭专注悬浮窗" : "开启专注悬浮窗");
            AppendMenuW(hMenu, MF_SEPARATOR, 0, null);
            AppendMenuW(hMenu, MF_STRING, CMD_EXIT, "退出程序");

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);
            TrackPopupMenu(hMenu, TPM_RIGHTBUTTON, pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);
        }
        finally
        {
            DestroyMenu(hMenu);
        }
    }

    /// <summary>
    /// Draws a crisp 32x32 ARGB tomato icon (red body + highlight + green leaf) into a Win32 HICON.
    /// </summary>
    private static IntPtr CreateTomatoIcon(int size)
    {
        var pixels = new uint[size * size];
        float cx = size * 0.5f;
        float cy = size * 0.56f;
        float rx = size * 0.40f;
        float ry = size * 0.36f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - cx) / rx;
                float dy = (y - cy) / ry;
                float distSq = dx * dx + dy * dy;

                uint color = 0x00000000;

                // Tomato body
                if (distSq <= 1.0f)
                {
                    color = 0xFFE53935; // Vivid tomato red
                    if (dx < -0.15f && dy < -0.15f && distSq > 0.35f && distSq < 0.72f)
                    {
                        color = 0xFFFF8A80; // Subtle highlight
                    }
                }

                // Green leaf / stem on top
                float lx = x - cx;
                float ly = y - (size * 0.22f);
                if (MathF.Abs(lx) < size * 0.06f && ly >= -size * 0.12f && ly <= size * 0.08f)
                {
                    color = 0xFF2E7D32;
                }
                else if (MathF.Abs(ly - 2.0f) < size * 0.07f && MathF.Abs(lx) < size * 0.20f)
                {
                    color = 0xFF43A047;
                }

                pixels[y * size + x] = color;
            }
        }

        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = size,
            biHeight = -size, // Top-down DIB
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0
        };

        var hColorBmp = CreateDIBSection(IntPtr.Zero, ref bmi, 0, out var bitsPtr, IntPtr.Zero, 0);
        var hMaskBmp = CreateBitmap(size, size, 1, 1, IntPtr.Zero);

        try
        {
            if (bitsPtr != IntPtr.Zero)
            {
                Marshal.Copy(Array.ConvertAll(pixels, p => unchecked((int)p)), 0, bitsPtr, pixels.Length);
            }

            var iconInfo = new ICONINFO
            {
                fIcon = true,
                hbmMask = hMaskBmp,
                hbmColor = hColorBmp
            };

            return CreateIconIndirect(ref iconInfo);
        }
        finally
        {
            if (hColorBmp != IntPtr.Zero) DeleteObject(hColorBmp);
            if (hMaskBmp != IntPtr.Zero) DeleteObject(hMaskBmp);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Hide();
        _disposed = true;

        if (_tomatoIcon != IntPtr.Zero)
        {
            DestroyIcon(_tomatoIcon);
            _tomatoIcon = IntPtr.Zero;
        }

        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, uint uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(
        IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, IntPtr lpBits);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImageW(IntPtr hInst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
