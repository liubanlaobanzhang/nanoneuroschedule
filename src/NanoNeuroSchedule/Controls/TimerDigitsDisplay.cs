using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;
using Windows.Foundation;
using Windows.UI.Text;

namespace NanoNeuroSchedule.Controls;

/// <summary>
/// Renders timer strings (e.g. "25:00", "01:23:45") with each digit in a fixed-width cell
/// sized from the widest digit '0'-'9' measured in the current font, preventing horizontal
/// jitter even when the user selects a proportional custom font.
/// </summary>
public sealed class TimerDigitsDisplay : UserControl
{
    private readonly StackPanel _panel;
    private readonly List<TextBlock> _cells = [];
    private string _text = "00:00";
    private double _digitFontSize = 56;
    private FontWeight _digitFontWeight = FontWeights.Medium;
    private Brush? _digitForeground;
    private double _cachedDigitWidth;
    private double _cachedPunctuationWidth;
    private string _measuredFontKey = string.Empty;

    public TimerDigitsDisplay()
    {
        _panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 0
        };
        Content = _panel;
        IsTabStop = false;

        Loaded += (_, _) =>
        {
            FontHelper.FontChanged += OnGlobalFontChanged;
            RefreshMetricsAndRender(forceRemeasure: true);
        };
        Unloaded += (_, _) =>
        {
            FontHelper.FontChanged -= OnGlobalFontChanged;
        };
    }

    public string Text
    {
        get => _text;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_text, next, StringComparison.Ordinal) && _cells.Count == next.Length)
            {
                return;
            }
            _text = next;
            RefreshMetricsAndRender(forceRemeasure: false);
        }
    }

    public double DigitFontSize
    {
        get => _digitFontSize;
        set
        {
            if (Math.Abs(_digitFontSize - value) < 0.01) return;
            _digitFontSize = value;
            RefreshMetricsAndRender(forceRemeasure: true);
        }
    }

    public FontWeight DigitFontWeight
    {
        get => _digitFontWeight;
        set
        {
            if (_digitFontWeight.Weight == value.Weight) return;
            _digitFontWeight = value;
            RefreshMetricsAndRender(forceRemeasure: true);
        }
    }

    public Brush? DigitForeground
    {
        get => _digitForeground;
        set
        {
            _digitForeground = value;
            foreach (var tb in _cells)
            {
                if (value is not null) tb.Foreground = value;
                else tb.ClearValue(TextBlock.ForegroundProperty);
            }
        }
    }

    private void OnGlobalFontChanged(object? sender, EventArgs e)
    {
        RefreshMetricsAndRender(forceRemeasure: true);
    }

    public void RefreshMetricsAndRender(bool forceRemeasure)
    {
        var font = FontHelper.CurrentDisplayFont;
        var fontKey = $"{font.Source}|{_digitFontSize:F1}|{_digitFontWeight.Weight}";
        if (forceRemeasure || !string.Equals(_measuredFontKey, fontKey, StringComparison.Ordinal) || _cachedDigitWidth <= 0)
        {
            _measuredFontKey = fontKey;
            MeasureCharacterWidths(font);
        }

        // Reuse existing TextBlock cells when length matches (zero allocation on 1s ticks)
        while (_cells.Count < _text.Length)
        {
            var tb = new TextBlock
            {
                FontFamily = font,
                FontSize = _digitFontSize,
                FontWeight = _digitFontWeight,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsTextSelectionEnabled = false
            };
            if (_digitForeground is not null)
            {
                tb.Foreground = _digitForeground;
            }
            _cells.Add(tb);
            _panel.Children.Add(tb);
        }

        while (_cells.Count > _text.Length)
        {
            int last = _cells.Count - 1;
            _panel.Children.RemoveAt(last);
            _cells.RemoveAt(last);
        }

        for (int i = 0; i < _text.Length; i++)
        {
            char c = _text[i];
            var tb = _cells[i];
            var chStr = c.ToString();
            if (!string.Equals(tb.Text, chStr, StringComparison.Ordinal))
            {
                tb.Text = chStr;
            }
            if (!ReferenceEquals(tb.FontFamily, font))
            {
                tb.FontFamily = font;
            }
            if (Math.Abs(tb.FontSize - _digitFontSize) > 0.01)
            {
                tb.FontSize = _digitFontSize;
            }
            if (tb.FontWeight.Weight != _digitFontWeight.Weight)
            {
                tb.FontWeight = _digitFontWeight;
            }

            bool isDigit = c is >= '0' and <= '9';
            double targetWidth = isDigit ? _cachedDigitWidth : _cachedPunctuationWidth;
            if (Math.Abs(tb.Width - targetWidth) > 0.01)
            {
                tb.Width = targetWidth;
            }
        }
    }

    private void MeasureCharacterWidths(FontFamily font)
    {
        var probe = new TextBlock
        {
            FontFamily = font,
            FontSize = _digitFontSize,
            FontWeight = _digitFontWeight
        };
        var infinite = new Size(double.PositiveInfinity, double.PositiveInfinity);

        double maxDigit = 0;
        for (char d = '0'; d <= '9'; d++)
        {
            probe.Text = d.ToString();
            probe.Measure(infinite);
            if (probe.DesiredSize.Width > maxDigit)
            {
                maxDigit = probe.DesiredSize.Width;
            }
        }

        probe.Text = ":";
        probe.Measure(infinite);
        double colonW = probe.DesiredSize.Width;

        _cachedDigitWidth = Math.Ceiling(Math.Max(maxDigit, _digitFontSize * 0.56));
        _cachedPunctuationWidth = Math.Ceiling(Math.Max(colonW, _digitFontSize * 0.28));
    }
}
