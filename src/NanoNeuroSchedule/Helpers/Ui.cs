using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Models;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;

namespace NanoNeuroSchedule.Helpers;

public static class Ui
{
    private const int MaxBrushCacheSize = 256;
    private static readonly Dictionary<uint, SolidColorBrush> _brushCache = new();
    private static readonly UISettings _uiSettings = new();

    public static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);

    public static bool AnimationsEnabled =>
        _uiSettings.AnimationsEnabled &&
        (App.CurrentApp?.DataService?.Store?.AnimationsEnabled ?? true);

    public static SolidColorBrush Brush(Color color)
    {
        if (color.A == 0) return TransparentBrush;

        uint key = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
        if (_brushCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var brush = new SolidColorBrush(color);
        if (_brushCache.Count >= MaxBrushCacheSize)
        {
            _brushCache.Clear();
        }
        _brushCache[key] = brush;
        return brush;
    }

    public static readonly Color[] FolderPalette =
    [
        Color.FromArgb(255, 0x5B, 0x5B, 0xD6), // 0 Indigo
        Color.FromArgb(255, 0x12, 0xA5, 0x94), // 1 Teal
        Color.FromArgb(255, 0xE5, 0x48, 0x4D), // 2 Coral
        Color.FromArgb(255, 0xE3, 0x9A, 0x0B), // 3 Amber
        Color.FromArgb(255, 0x8E, 0x4E, 0xC6), // 4 Violet
        Color.FromArgb(255, 0x00, 0x90, 0xFF), // 5 Sky
        Color.FromArgb(255, 0x30, 0xA4, 0x6C), // 6 Green
        Color.FromArgb(255, 0xD6, 0x40, 0x9F), // 7 Pink
    ];

    public static readonly string[] FolderPaletteNames =
    [
        "靛蓝", "青碧", "珊瑚", "琥珀", "紫罗兰", "晴空", "森绿", "玫红"
    ];

    public static readonly Color UnassignedDotColor = Color.FromArgb(255, 0x8E, 0x8E, 0x98);

    public static Style S(string key) => (Style)Application.Current.Resources[key];

    public static Color FolderColor(FolderItem? folder)
    {
        if (folder is null) return UnassignedDotColor;
        if (!string.IsNullOrWhiteSpace(folder.CustomColorHex) &&
            TryParseHexColor(folder.CustomColorHex, out var custom))
        {
            return custom;
        }

        int idx = folder.ColorIndex >= 0
            ? folder.ColorIndex % FolderPalette.Length
            : Math.Abs(folder.SortOrder) % FolderPalette.Length;
        return FolderPalette[idx];
    }

    public static string ColorToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static bool TryParseHexColor(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;

        var raw = hex.Trim();
        if (raw.StartsWith('#')) raw = raw[1..];

        if (raw.Length == 3)
        {
            raw = $"{raw[0]}{raw[0]}{raw[1]}{raw[1]}{raw[2]}{raw[2]}";
        }

        if (raw.Length == 6 &&
            byte.TryParse(raw.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
            byte.TryParse(raw.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
            byte.TryParse(raw.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            color = Color.FromArgb(255, r, g, b);
            return true;
        }

        if (raw.Length == 8 &&
            byte.TryParse(raw.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a8) &&
            byte.TryParse(raw.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r8) &&
            byte.TryParse(raw.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g8) &&
            byte.TryParse(raw.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b8))
        {
            color = Color.FromArgb(a8, r8, g8, b8);
            return true;
        }

        return false;
    }

    public static string GenerateRandomHexColor()
    {
        double h = Random.Shared.NextDouble() * 360.0;
        double s = 0.55 + Random.Shared.NextDouble() * 0.27;
        double l = 0.42 + Random.Shared.NextDouble() * 0.16;

        double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        double m = l - c / 2.0;

        var (r1, g1, b1) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        byte r = (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255);
        byte g = (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255);
        byte b = (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255);
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    public sealed class DoubleBackspaceDetacher
    {
        private DateTime _lastEmptyBackspaceUtc = DateTime.MinValue;

        public void Reset() => _lastEmptyBackspaceUtc = DateTime.MinValue;

        public bool ShouldDetach(VirtualKey key, string? currentText, bool hasFolder)
        {
            if (key != VirtualKey.Back || !string.IsNullOrEmpty(currentText) || !hasFolder)
            {
                if (key != VirtualKey.Shift && key != VirtualKey.Control && key != VirtualKey.Menu)
                {
                    _lastEmptyBackspaceUtc = DateTime.MinValue;
                }
                return false;
            }

            var now = DateTime.UtcNow;
            if ((now - _lastEmptyBackspaceUtc).TotalMilliseconds <= 750)
            {
                _lastEmptyBackspaceUtc = DateTime.MinValue;
                return true;
            }

            _lastEmptyBackspaceUtc = now;
            return false;
        }
    }

    public static FontIcon Icon(string glyph, string? styleKey = null, double size = 14)
    {
        var icon = new FontIcon { Glyph = glyph };
        if (!string.IsNullOrEmpty(styleKey))
        {
            icon.Style = S(styleKey);
        }
        else
        {
            icon.FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"];
        }
        icon.FontSize = size;
        return icon;
    }

    public static StackPanel IconText(string glyph, string text, string textStyleKey = "MetaTextStyle", string iconStyleKey = "IconSecondaryStyle", double iconSize = 12)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        panel.Children.Add(Icon(glyph, iconStyleKey, iconSize));
        panel.Children.Add(new TextBlock
        {
            Text = text,
            Style = S(textStyleKey),
            VerticalAlignment = VerticalAlignment.Center
        });
        return panel;
    }

    public static CheckBox RoundCheck(bool isChecked, Action<bool> onToggle, bool small = false)
    {
        var cb = new CheckBox
        {
            IsChecked = isChecked,
            Style = S(small ? "SmallRoundCheckBoxStyle" : "RoundCheckBoxStyle")
        };
        cb.Click += (_, _) => onToggle(cb.IsChecked == true);
        return cb;
    }

    public static Button IconButton(string glyph, string tooltip, Action onClick, string iconStyleKey = "IconSecondaryStyle", double iconSize = 14)
    {
        var btn = new Button
        {
            Style = S("IconButtonStyle"),
            Content = Icon(glyph, iconStyleKey, iconSize)
        };
        ToolTipService.SetToolTip(btn, tooltip);
        btn.Click += (_, _) => onClick();
        MotionHelper.AttachPressFeedback(btn, 0.94f);
        return btn;
    }

    public static bool TryMatchFolderPrefix(string? input, out FolderItem? folder, out string remainder)
    {
        folder = null;
        remainder = string.Empty;
        if (string.IsNullOrWhiteSpace(input)) return false;

        int idx = input.IndexOfAny([':', '：']);
        if (idx <= 0) return false;

        var prefix = input[..idx].Trim();
        if (string.IsNullOrEmpty(prefix)) return false;

        var match = App.CurrentApp.DataService.FindFolderForUri(prefix);
        if (match is null) return false;

        folder = match;
        remainder = input[(idx + 1)..].TrimStart();
        return true;
    }

    public static Border Dot(Color color, double size = 10) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(size / 2.0),
        Background = Brush(color),
        VerticalAlignment = VerticalAlignment.Center
    };

    public static string WeekdayCn(DayOfWeek dow) => dow switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        DayOfWeek.Sunday => "周日",
        _ => string.Empty
    };

    public static string FullWeekdayCn(DayOfWeek dow) => dow switch
    {
        DayOfWeek.Monday => "星期一",
        DayOfWeek.Tuesday => "星期二",
        DayOfWeek.Wednesday => "星期三",
        DayOfWeek.Thursday => "星期四",
        DayOfWeek.Friday => "星期五",
        DayOfWeek.Saturday => "星期六",
        DayOfWeek.Sunday => "星期日",
        _ => string.Empty
    };

    public static string RelativeDateText(DateTimeOffset dt)
    {
        var local = dt.ToLocalTime();
        var target = DateOnly.FromDateTime(local.DateTime);
        var today = DateOnly.FromDateTime(DateTime.Now);
        int diff = target.DayNumber - today.DayNumber;
        return diff switch
        {
            -1 => "昨天",
            0 => "今天",
            1 => "明天",
            >= 2 and <= 6 => WeekdayCn(target.DayOfWeek),
            _ => local.Year == DateTime.Now.Year ? $"{local:M月d日}" : $"{local:yyyy/M/d}"
        };
    }

    public static string RelativeDateTimeText(DateTimeOffset dt)
    {
        var local = dt.ToLocalTime();
        var datePart = RelativeDateText(dt);
        return $"{datePart} {local:HH:mm}";
    }

    /// <summary>
    /// Returns "done", "overdue", "soon" (within 24h), or "normal".
    /// </summary>
    public static string DeadlineUrgency(TaskItem task)
    {
        if (task.IsCompleted) return "done";
        if (!task.Deadline.HasValue) return "normal";
        var remaining = task.Deadline.Value - DateTimeOffset.Now;
        if (remaining < TimeSpan.Zero) return "overdue";
        if (remaining <= TimeSpan.FromHours(24)) return "soon";
        return "normal";
    }

    public static string RemainingDescription(TaskItem task)
    {
        if (task.IsCompleted) return "已完成";
        if (!task.Deadline.HasValue) return string.Empty;
        var span = task.Deadline.Value - DateTimeOffset.Now;
        if (span < TimeSpan.Zero)
        {
            var over = -span;
            if (over.TotalDays >= 1) return $"逾期 {(int)over.TotalDays} 天";
            if (over.TotalHours >= 1) return $"逾期 {(int)over.TotalHours} 小时";
            return $"逾期 {Math.Max(1, (int)over.TotalMinutes)} 分钟";
        }

        if (span.TotalDays >= 1) return $"还剩 {(int)Math.Ceiling(span.TotalDays)} 天";
        if (span.TotalHours >= 1) return $"还剩 {(int)Math.Ceiling(span.TotalHours)} 小时";
        return $"还剩 {Math.Max(1, (int)Math.Ceiling(span.TotalMinutes))} 分钟";
    }

    public static string FormatDurationMinutes(int minutes)
    {
        if (minutes <= 0) return "0分钟";
        int hours = minutes / 60;
        int remMinutes = minutes % 60;
        if (hours == 0) return $"{minutes}分钟";
        return remMinutes == 0 ? $"{hours}小时" : $"{hours}小时{remMinutes}分";
    }

    public static string FormatFocusedSeconds(int seconds)
    {
        if (seconds <= 0) return "0分钟";
        if (seconds < 60) return "不足1分钟";
        return FormatDurationMinutes(seconds / 60);
    }

    public static ElementTheme ParseTheme(string? theme) => theme switch
    {
        "Light" => ElementTheme.Light,
        "Dark" => ElementTheme.Dark,
        _ => ElementTheme.Default
    };

    public static string NormalizeLineEndingsForStorage(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
    }

    public static string NormalizeLineEndingsForTextBox(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
    }

    public static StackPanel BuildEmptyState(string glyph, string title, string? subtitle = null, Button? actionButton = null)
    {
        var panel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 8,
            Margin = new Thickness(16, 48, 16, 48),
            MaxWidth = 340
        };
        panel.Children.Add(Icon(glyph, "IconTertiaryStyle", 44));
        panel.Children.Add(new TextBlock
        {
            Text = title,
            Style = S("EmptyStateTextStyle"),
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            panel.Children.Add(new TextBlock
            {
                Text = subtitle,
                Style = S("EmptyStateTextStyle")
            });
        }
        if (actionButton is not null)
        {
            actionButton.HorizontalAlignment = HorizontalAlignment.Center;
            actionButton.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(actionButton);
        }
        return panel;
    }

    public static async Task<bool> ConfirmDeleteTaskAsync(XamlRoot? xamlRoot, TaskItem task)
    {
        var root = xamlRoot ?? App.CurrentApp.MainWindow?.Content?.XamlRoot;
        if (root is null) return false;

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = (App.CurrentApp.MainWindow?.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
            Title = "确认删除任务",
            Content = new TextBlock
            {
                Text = $"确定要删除任务「{task.Title}」吗？此操作无法撤销。",
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 22
            },
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private static readonly Regex UrlRegex = new(
        @"https?://[^\s<>""'\u3000-\u303F\uFF00-\uFFEF]+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<(string Text, Uri? LinkUri)> ParseTextWithLinks(string text)
    {
        var segments = new List<(string Text, Uri? LinkUri)>();
        if (string.IsNullOrEmpty(text)) return segments;

        int lastIdx = 0;
        foreach (Match m in UrlRegex.Matches(text))
        {
            var candidate = m.Value;
            while (candidate.Length > 0)
            {
                char tail = candidate[^1];
                if (tail is '.' or ',' or ';' or ':' or '!' or '?')
                {
                    candidate = candidate[..^1];
                    continue;
                }
                if (tail == ')' && candidate.Count(c => c == ')') > candidate.Count(c => c == '('))
                {
                    candidate = candidate[..^1];
                    continue;
                }
                if (tail == ']' && candidate.Count(c => c == ']') > candidate.Count(c => c == '['))
                {
                    candidate = candidate[..^1];
                    continue;
                }
                if (tail == '}' && candidate.Count(c => c == '}') > candidate.Count(c => c == '{'))
                {
                    candidate = candidate[..^1];
                    continue;
                }
                break;
            }

            if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) &&
                (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
                 uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
            {
                if (m.Index > lastIdx)
                {
                    segments.Add((text[lastIdx..m.Index], null));
                }
                segments.Add((candidate, uri));
                lastIdx = m.Index + candidate.Length;
            }
        }

        if (lastIdx < text.Length)
        {
            segments.Add((text[lastIdx..], null));
        }
        return segments;
    }

    public static bool IsControlKeyDown()
    {
        var state = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
        return (state & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;
    }

    public static bool PopulateRichTextWithLinks(
        RichTextBlock target,
        string notes,
        Action<Uri> onCtrlClickLink,
        Action onPlainClickLink)
    {
        target.Blocks.Clear();
        var normalized = NormalizeLineEndingsForStorage(notes);
        if (string.IsNullOrEmpty(normalized)) return false;

        var paragraph = new Paragraph();
        bool hasAnyLink = false;
        var lines = normalized.Split('\n');

        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                paragraph.Inlines.Add(new LineBreak());
            }

            var line = lines[i];
            if (line.Length == 0) continue;

            foreach (var (segText, segUri) in ParseTextWithLinks(line))
            {
                if (segUri is null)
                {
                    paragraph.Inlines.Add(new Run { Text = segText });
                }
                else
                {
                    hasAnyLink = true;
                    var capturedUri = segUri;
                    var link = new Hyperlink
                    {
                        UnderlineStyle = UnderlineStyle.Single
                    };
                    link.Inlines.Add(new Run { Text = segText });
                    link.Click += (_, _) =>
                    {
                        if (IsControlKeyDown())
                        {
                            onCtrlClickLink(capturedUri);
                        }
                        else
                        {
                            onPlainClickLink();
                        }
                    };
                    paragraph.Inlines.Add(link);
                }
            }
        }

        target.Blocks.Add(paragraph);
        return hasAnyLink;
    }
}
