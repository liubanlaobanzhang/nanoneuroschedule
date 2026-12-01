using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Models;
using Windows.UI;

namespace NanoNeuroSchedule.Helpers;

public static class Ui
{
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
        int idx = folder.ColorIndex >= 0
            ? folder.ColorIndex % FolderPalette.Length
            : Math.Abs(folder.SortOrder) % FolderPalette.Length;
        return FolderPalette[idx];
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

        var match = App.CurrentApp.DataService.Store.Folders.FirstOrDefault(f =>
            string.Equals(f.Name.Trim(), prefix, StringComparison.OrdinalIgnoreCase));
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
        Background = new SolidColorBrush(color),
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

    public static ElementTheme ParseTheme(string? theme) => theme switch
    {
        "Light" => ElementTheme.Light,
        "Dark" => ElementTheme.Dark,
        _ => ElementTheme.Default
    };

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
}
