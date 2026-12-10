using System.Runtime.InteropServices;

namespace NanoNeuroSchedule.Services;

public enum TrayBadgeState
{
    None,
    Focus,
    Break,
    Paused
}

/// <summary>
/// Native Win32 system tray icon (Shell_NotifyIconW) supporting left-click restore,
/// dynamic status badge icons, TaskbarCreated recovery, and right-click menu dispatch.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const int WM_APP = 0x8000;
    private const int WM_TRAYICON = WM_APP + 101;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_INFO = 0x00000010;

    private const uint NIIF_INFO = 0x00000001;
    private const uint NIIF_WARNING = 0x00000002;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;

    private readonly string _windowClassName = $"NanoNeuroTray_{Guid.NewGuid():N}";
    private readonly WndProcDelegate _wndProcDelegate;
    private readonly uint _taskbarCreatedMsg;
    private readonly Dictionary<TrayBadgeState, IntPtr> _badgeIcons = new();
    private IntPtr _hwnd;
    private IntPtr _baseIcon;
    private TrayBadgeState _badgeState = TrayBadgeState.None;
    private string _lastTooltip = "NanoNeuro WorkBench";
    private bool _isVisible;
    private bool _disposed;

    public bool IsVisible => _isVisible;

    public event EventHandler? RestoreRequested;
    public event EventHandler<(int X, int Y)>? ContextMenuRequested;

    public TrayIconService()
    {
        _wndProcDelegate = WndProc;
        _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");
        CreateMessageWindow();

        _baseIcon = TryLoadAppIcon();
        if (_baseIcon == IntPtr.Zero)
        {
            _baseIcon = CreateTomatoIcon(32);
        }
        _badgeIcons[TrayBadgeState.None] = _baseIcon;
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

        _lastTooltip = NormalizeTooltip(tooltip);
        var data = CreateNotifyIconData(_lastTooltip);
        if (!_isVisible)
        {
            if (Shell_NotifyIconW(NIM_ADD, ref data))
            {
                _isVisible = true;
            }
        }
        else
        {
            Shell_NotifyIconW(NIM_MODIFY, ref data);
        }
    }

    public void UpdateTooltip(string tooltip)
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;
        _lastTooltip = NormalizeTooltip(tooltip);
        if (!_isVisible) return;
        var data = CreateNotifyIconData(_lastTooltip);
        Shell_NotifyIconW(NIM_MODIFY, ref data);
    }

    public void SetBadgeState(TrayBadgeState state)
    {
        if (_disposed || state == _badgeState) return;
        _badgeState = state;
        if (_isVisible && _hwnd != IntPtr.Zero)
        {
            var data = CreateNotifyIconData(_lastTooltip);
            Shell_NotifyIconW(NIM_MODIFY, ref data);
        }
    }

    public void ShowBalloonTip(string title, string message, bool isWarning = true)
    {
        if (_disposed || !_isVisible || _hwnd == IntPtr.Zero) return;

        var safeTitle = (title ?? string.Empty).Trim();
        if (safeTitle.Length > 60) safeTitle = safeTitle[..60];
        var safeMsg = (message ?? string.Empty).Trim();
        if (safeMsg.Length > 240) safeMsg = safeMsg[..240];

        var data = CreateNotifyIconData(_lastTooltip);
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_INFO;
        data.szInfoTitle = safeTitle;
        data.szInfo = safeMsg;
        data.dwInfoFlags = isWarning ? NIIF_WARNING : NIIF_INFO;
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

    private static string NormalizeTooltip(string tooltip)
    {
        var safeTip = string.IsNullOrWhiteSpace(tooltip) ? "NanoNeuro WorkBench" : tooltip;
        return safeTip.Length > 120 ? safeTip[..120] : safeTip;
    }

    private IntPtr GetCurrentIconHandle()
    {
        if (_badgeIcons.TryGetValue(_badgeState, out var cached) && cached != IntPtr.Zero)
        {
            return cached;
        }

        uint badgeArgb = _badgeState switch
        {
            TrayBadgeState.Focus => 0xFFE5533Du,
            TrayBadgeState.Break => 0xFF16A34Au,
            TrayBadgeState.Paused => 0xFFD97706u,
            _ => 0u
        };

        if (badgeArgb == 0u || _baseIcon == IntPtr.Zero)
        {
            return _baseIcon;
        }

        var badged = CreateBadgedIcon(_baseIcon, badgeArgb);
        if (badged == IntPtr.Zero)
        {
            _badgeIcons[_badgeState] = _baseIcon;
            return _baseIcon;
        }

        _badgeIcons[_badgeState] = badged;
        return badged;
    }

    private NOTIFYICONDATA CreateNotifyIconData(string tooltip)
    {
        var safeTip = NormalizeTooltip(tooltip);

        return new NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = GetCurrentIconHandle(),
            szTip = safeTip,
            szInfo = string.Empty,
            szInfoTitle = string.Empty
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
        if (_taskbarCreatedMsg != 0 && msg == _taskbarCreatedMsg && _isVisible)
        {
            _isVisible = false;
            Show(_lastTooltip);
            return IntPtr.Zero;
        }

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
                GetCursorPos(out var pt);
                ContextMenuRequested?.Invoke(this, (pt.X, pt.Y));
                return IntPtr.Zero;
            }
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private static IntPtr CreateBadgedIcon(IntPtr baseIcon, uint badgeArgb)
    {
        const int size = 32;
        if (!TryExtractIconPixels(baseIcon, size, out var pixels))
        {
            return IntPtr.Zero;
        }

        float badgeR = (badgeArgb >> 16) & 0xFF;
        float badgeG = (badgeArgb >> 8) & 0xFF;
        float badgeB = badgeArgb & 0xFF;

        const float cx = 24.5f;
        const float cy = 24.5f;
        const float rDot = 4.6f;
        const float rHalo = 6.3f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) - cx;
                float dy = (y + 0.5f) - cy;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                if (dist >= rHalo) continue;

                uint dst = pixels[y * size + x];
                float haloCov = Math.Clamp(rHalo - dist, 0f, 1f);
                if (haloCov > 0f)
                {
                    dst = BlendOver(dst, 0.94f * haloCov, 250f, 250f, 252f);
                }

                float dotCov = Math.Clamp(rDot - dist, 0f, 1f);
                if (dotCov > 0f)
                {
                    dst = BlendOver(dst, dotCov, badgeR, badgeG, badgeB);
                }

                pixels[y * size + x] = dst;
            }
        }

        return CreateIconFromPixels(size, pixels);
    }

    private static uint BlendOver(uint dst, float srcA, float srcR, float srcG, float srcB)
    {
        if (srcA <= 0f) return dst;

        float dstA = ((dst >> 24) & 0xFF) / 255f;
        float dstR = (dst >> 16) & 0xFF;
        float dstG = (dst >> 8) & 0xFF;
        float dstB = dst & 0xFF;

        float outA = srcA + dstA * (1f - srcA);
        if (outA <= 0.0001f) return 0u;

        float invOutA = 1f / outA;
        float outR = (srcR * srcA + dstR * dstA * (1f - srcA)) * invOutA;
        float outG = (srcG * srcA + dstG * dstA * (1f - srcA)) * invOutA;
        float outB = (srcB * srcA + dstB * dstA * (1f - srcA)) * invOutA;

        uint a = (uint)Math.Clamp((int)MathF.Round(outA * 255f), 0, 255);
        uint r = (uint)Math.Clamp((int)MathF.Round(outR), 0, 255);
        uint g = (uint)Math.Clamp((int)MathF.Round(outG), 0, 255);
        uint b = (uint)Math.Clamp((int)MathF.Round(outB), 0, 255);
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    private static bool TryExtractIconPixels(IntPtr hIcon, int size, out uint[] pixels)
    {
        pixels = new uint[size * size];
        if (!GetIconInfo(hIcon, out var info))
        {
            return false;
        }

        IntPtr hdc = IntPtr.Zero;
        try
        {
            if (info.hbmColor == IntPtr.Zero) return false;

            hdc = GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero) return false;

            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = size,
                biHeight = -size,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            };

            var colorBytes = new byte[size * size * 4];
            if (GetDIBits(hdc, info.hbmColor, 0, (uint)size, colorBytes, ref bmi, 0) == 0)
            {
                return false;
            }

            bool hasAlpha = false;
            for (int i = 0; i < pixels.Length; i++)
            {
                int o = i * 4;
                uint p = (uint)colorBytes[o]
                    | ((uint)colorBytes[o + 1] << 8)
                    | ((uint)colorBytes[o + 2] << 16)
                    | ((uint)colorBytes[o + 3] << 24);
                pixels[i] = p;
                if ((p & 0xFF000000u) != 0)
                {
                    hasAlpha = true;
                }
            }

            if (!hasAlpha && info.hbmMask != IntPtr.Zero)
            {
                var maskBytes = new byte[size * size * 4];
                if (GetDIBits(hdc, info.hbmMask, 0, (uint)size, maskBytes, ref bmi, 0) != 0)
                {
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        int o = i * 4;
                        bool isTransparent = (maskBytes[o] | maskBytes[o + 1] | maskBytes[o + 2]) != 0;
                        pixels[i] = isTransparent
                            ? (pixels[i] & 0x00FFFFFFu)
                            : (pixels[i] | 0xFF000000u);
                    }
                }
            }

            return true;
        }
        finally
        {
            if (hdc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hdc);
            if (info.hbmColor != IntPtr.Zero) DeleteObject(info.hbmColor);
            if (info.hbmMask != IntPtr.Zero) DeleteObject(info.hbmMask);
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

                if (distSq <= 1.0f)
                {
                    color = 0xFFE53935;
                    if (dx < -0.15f && dy < -0.15f && distSq > 0.35f && distSq < 0.72f)
                    {
                        color = 0xFFFF8A80;
                    }
                }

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

        return CreateIconFromPixels(size, pixels);
    }

    private static IntPtr CreateIconFromPixels(int size, uint[] pixels)
    {
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = size,
            biHeight = -size,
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

        var destroyed = new HashSet<IntPtr>();
        foreach (var hIcon in _badgeIcons.Values)
        {
            if (hIcon != IntPtr.Zero && destroyed.Add(hIcon))
            {
                DestroyIcon(hIcon);
            }
        }
        _badgeIcons.Clear();
        _baseIcon = IntPtr.Zero;

        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        UnregisterClassW(_windowClassName, GetModuleHandleW(null));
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
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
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
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterClassW(string lpClassName, IntPtr hInstance);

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
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(
        IntPtr hdc, IntPtr hbm, uint start, uint cLines, [Out] byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint usage);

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
