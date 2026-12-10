using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace NanoNeuroSchedule.Helpers;

public sealed record FontOption(string DisplayName, string FamilyName)
{
    public FontFamily PreviewFontFamily => FontHelper.CreateSafeFontFamily(FamilyName);
    public override string ToString() => DisplayName;
}

public static class FontHelper
{
    public const string DefaultUiFontSource = "Segoe UI Variable Text, Segoe UI";
    public const string DefaultDisplayFontSource = "Segoe UI Variable Display, Segoe UI";

    private static readonly Dictionary<string, FontFamily> _fontFamilyCache = new(StringComparer.OrdinalIgnoreCase);
    private static List<string>? _cachedFonts;
    private static bool _hasAppliedCustomFont;

    public static FontFamily CreateSafeFontFamily(string? fontSource, string fallbackSource = DefaultUiFontSource)
    {
        var fallback = string.IsNullOrWhiteSpace(fallbackSource) ? DefaultUiFontSource : fallbackSource.Trim();
        var source = string.IsNullOrWhiteSpace(fontSource) ? fallback : fontSource.Trim();

        if (_fontFamilyCache.TryGetValue(source, out var cached))
        {
            return cached;
        }

        try
        {
            var created = new FontFamily(source);
            _fontFamilyCache[source] = created;
            return created;
        }
        catch
        {
            if (_fontFamilyCache.TryGetValue(fallback, out var cachedFallback))
            {
                return cachedFallback;
            }
            var fallbackFont = new FontFamily(fallback);
            _fontFamilyCache[fallback] = fallbackFont;
            return fallbackFont;
        }
    }

    public static IReadOnlyList<string> GetInstalledFontFamilies()
    {
        if (_cachedFonts is not null) return _cachedFonts;

        var set = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var hdc = IntPtr.Zero;
        try
        {
            hdc = GetDC(IntPtr.Zero);
            var logFont = new LOGFONTW
            {
                lfCharSet = DEFAULT_CHARSET
            };

            EnumFontFamExProc callback = (ref LOGFONTW lpelfe, IntPtr _, uint _, IntPtr _) =>
            {
                var name = lpelfe.lfFaceName?.Trim();
                if (!string.IsNullOrEmpty(name) && !name.StartsWith('@'))
                {
                    set.Add(name);
                }
                return 1;
            };

            EnumFontFamiliesExW(hdc, ref logFont, callback, IntPtr.Zero, 0);
            GC.KeepAlive(callback);
        }
        catch
        {
            // Fall back to common Windows UI fonts below if GDI enumeration fails.
        }
        finally
        {
            if (hdc != IntPtr.Zero)
            {
                ReleaseDC(IntPtr.Zero, hdc);
            }
        }

        if (set.Count == 0)
        {
            set.Add("Segoe UI Variable Text");
            set.Add("Segoe UI");
            set.Add("Microsoft YaHei UI");
            set.Add("Consolas");
            set.Add("Cascadia Mono");
        }

        _cachedFonts = set
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return _cachedFonts;
    }

    public static List<FontOption> FilterFonts(string? query)
    {
        var all = GetInstalledFontFamilies();
        var results = new List<FontOption>();
        var q = query?.Trim() ?? string.Empty;

        if (string.IsNullOrEmpty(q))
        {
            results.Add(new FontOption("默认字体 (Segoe UI Variable)", string.Empty));
            foreach (var name in all)
            {
                results.Add(new FontOption(name, name));
            }
            return results;
        }

        if ("默认字体".Contains(q, StringComparison.OrdinalIgnoreCase) ||
            "default".Contains(q, StringComparison.OrdinalIgnoreCase) ||
            "segoe".Contains(q, StringComparison.OrdinalIgnoreCase))
        {
            results.Add(new FontOption("默认字体 (Segoe UI Variable)", string.Empty));
        }

        var prefixMatches = all.Where(n => n.StartsWith(q, StringComparison.OrdinalIgnoreCase));
        var substringMatches = all.Where(n =>
            !n.StartsWith(q, StringComparison.OrdinalIgnoreCase) &&
            n.Contains(q, StringComparison.OrdinalIgnoreCase));

        foreach (var name in prefixMatches.Concat(substringMatches))
        {
            results.Add(new FontOption(name, name));
        }

        return results;
    }

    public static void ApplyCurrentFontTo(DependencyObject root)
    {
        var fontName = App.CurrentApp.DataService.Store.CustomFontFamily;
        if (string.IsNullOrWhiteSpace(fontName) && !_hasAppliedCustomFont)
        {
            return;
        }

        var uiFont = CreateSafeFontFamily(fontName, DefaultUiFontSource);
        var displayFont = CreateSafeFontFamily(fontName, DefaultDisplayFontSource);
        if (root is Control ctrl)
        {
            var currentSrc = ctrl.FontFamily?.Source ?? string.Empty;
            if (!IsMonoOrIconFont(currentSrc) && !ReferenceEquals(ctrl.FontFamily, uiFont))
            {
                ctrl.FontFamily = uiFont;
            }
        }
        ApplyFontToTree(root, uiFont, displayFont, !string.IsNullOrWhiteSpace(fontName));
    }

    public static void ApplyFontToTree(DependencyObject root, FontFamily uiFont, FontFamily displayFont, bool isCustomFont = true)
    {
        if (root is null) return;
        if (isCustomFont)
        {
            _hasAppliedCustomFont = true;
        }
        else if (!_hasAppliedCustomFont)
        {
            return;
        }

        ApplyFontRecursive(root, uiFont, displayFont, new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance));
    }

    private static void ApplyFontRecursive(
        DependencyObject root,
        FontFamily uiFont,
        FontFamily displayFont,
        HashSet<DependencyObject> visited)
    {
        if (root is null || !visited.Add(root)) return;

        if (root is FontIcon) return;

        if (root is FrameworkElement fe)
        {
            if (string.Equals(fe.Tag as string, "MonoFont", StringComparison.Ordinal))
            {
                return;
            }
        }

        if (root is TextBlock tb)
        {
            var currentSrc = tb.FontFamily?.Source ?? string.Empty;
            if (!IsMonoOrIconFont(currentSrc))
            {
                var targetFont = tb.FontSize >= 24 ? displayFont : uiFont;
                if (!ReferenceEquals(tb.FontFamily, targetFont))
                {
                    tb.FontFamily = targetFont;
                }
            }
        }
        else if (root is RichTextBlock rtb)
        {
            var currentSrc = rtb.FontFamily?.Source ?? string.Empty;
            if (!IsMonoOrIconFont(currentSrc))
            {
                var targetFont = rtb.FontSize >= 24 ? displayFont : uiFont;
                if (!ReferenceEquals(rtb.FontFamily, targetFont))
                {
                    rtb.FontFamily = targetFont;
                }
            }
        }
        else if (root is Control ctrl)
        {
            var currentSrc = ctrl.FontFamily?.Source ?? string.Empty;
            if (!IsMonoOrIconFont(currentSrc) && !ReferenceEquals(ctrl.FontFamily, uiFont))
            {
                ctrl.FontFamily = uiFont;
            }
        }

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            ApplyFontRecursive(child, uiFont, displayFont, visited);
        }

        // Also walk unmaterialized logical children (e.g., dynamically constructed Button Content or Panels before layout)
        if (root is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                if (child is DependencyObject dep)
                {
                    ApplyFontRecursive(dep, uiFont, displayFont, visited);
                }
            }
        }
        else if (root is Border border && border.Child is DependencyObject borderChild)
        {
            ApplyFontRecursive(borderChild, uiFont, displayFont, visited);
        }
        else if (root is ContentControl cc && cc.Content is DependencyObject contentDep)
        {
            ApplyFontRecursive(contentDep, uiFont, displayFont, visited);
        }
        else if (root is Viewbox vb && vb.Child is DependencyObject vbChild)
        {
            ApplyFontRecursive(vbChild, uiFont, displayFont, visited);
        }
    }

    private static bool IsMonoOrIconFont(string source) =>
        source.Contains("Cascadia Mono", StringComparison.OrdinalIgnoreCase) ||
        source.Contains("Consolas", StringComparison.OrdinalIgnoreCase) ||
        source.Contains("Segoe Fluent Icons", StringComparison.OrdinalIgnoreCase) ||
        source.Contains("Segoe MDL2 Assets", StringComparison.OrdinalIgnoreCase);

    private const byte DEFAULT_CHARSET = 1;
    private const int LF_FACESIZE = 32;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LOGFONTW
    {
        public int lfHeight;
        public int lfWidth;
        public int lfEscapement;
        public int lfOrientation;
        public int lfWeight;
        public byte lfItalic;
        public byte lfUnderline;
        public byte lfStrikeOut;
        public byte lfCharSet;
        public byte lfOutPrecision;
        public byte lfClipPrecision;
        public byte lfQuality;
        public byte lfPitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = LF_FACESIZE)]
        public string lfFaceName;
    }

    private delegate int EnumFontFamExProc(ref LOGFONTW lpelfe, IntPtr lpntme, uint fontType, IntPtr lParam);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern int EnumFontFamiliesExW(IntPtr hdc, ref LOGFONTW lpLogfont, EnumFontFamExProc lpProc, IntPtr lParam, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
}
