using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using NanoNeuroSchedule.Helpers;
using Windows.System;

namespace NanoNeuroSchedule.Controls;

public sealed partial class PinCodeInput : UserControl
{
    private readonly Border[] _cells;
    private readonly TextBlock[] _glyphs;
    private bool _updatingText;
    private string _lastValue = string.Empty;

    public event EventHandler<string>? PinCompleted;
    public event EventHandler? EnterPressed;

    public PinCodeInput()
    {
        InitializeComponent();
        _cells = [Cell0, Cell1, Cell2, Cell3, Cell4, Cell5];
        _glyphs = [Glyph0, Glyph1, Glyph2, Glyph3, Glyph4, Glyph5];
        Loaded += (_, _) => UpdateCells();
        ActualThemeChanged += (_, _) => UpdateCells();
    }

    public string Pin
    {
        get => HiddenPinBox.Text ?? string.Empty;
        set
        {
            var filtered = FilterDigits(value);
            _updatingText = true;
            try
            {
                HiddenPinBox.Text = filtered;
                HiddenPinBox.SelectionStart = filtered.Length;
                _lastValue = filtered;
            }
            finally
            {
                _updatingText = false;
            }
            UpdateCells();
        }
    }

    public void PlayErrorShake()
    {
        MotionHelper.PlayErrorShake(CellsPanel);
    }

    public void Clear() => Pin = string.Empty;

    public void FocusInput()
    {
        HiddenPinBox.Focus(FocusState.Programmatic);
        HiddenPinBox.SelectionStart = (HiddenPinBox.Text ?? string.Empty).Length;
        UpdateCells();
    }

    private static string FilterDigits(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        return new string(raw.Where(c => c is >= '0' and <= '9').Take(6).ToArray());
    }

    private void UpdateCells()
    {
        var text = HiddenPinBox.Text ?? string.Empty;
        bool isFocused = HiddenPinBox.FocusState != FocusState.Unfocused;
        int activeIdx = Math.Min(text.Length, _cells.Length - 1);

        bool isDark = ActualTheme == ElementTheme.Dark;
        var defaultBrush = Ui.Brush(isDark
            ? Windows.UI.Color.FromArgb(255, 0x33, 0x3C, 0x47)
            : Windows.UI.Color.FromArgb(255, 0xD5, 0xDC, 0xE4));
        var accentBrush = Ui.Brush(isDark
            ? Windows.UI.Color.FromArgb(255, 0x7F, 0xA8, 0xDC)
            : Windows.UI.Color.FromArgb(255, 0x2B, 0x6C, 0xB0));

        for (int i = 0; i < _cells.Length; i++)
        {
            _glyphs[i].Text = i < text.Length ? "•" : string.Empty;
            bool highlight = isFocused && i == activeIdx;
            _cells[i].BorderBrush = highlight ? accentBrush : defaultBrush;
            _cells[i].BorderThickness = new Thickness(highlight ? 2 : 1.5);
        }
    }

    private void RootGrid_Tapped(object sender, TappedRoutedEventArgs e) => FocusInput();

    private void HiddenPinBox_FocusChanged(object sender, RoutedEventArgs e) => UpdateCells();

    private void HiddenPinBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingText) return;

        var filtered = FilterDigits(HiddenPinBox.Text);
        if (!string.Equals(filtered, HiddenPinBox.Text, StringComparison.Ordinal))
        {
            _updatingText = true;
            try
            {
                HiddenPinBox.Text = filtered;
                HiddenPinBox.SelectionStart = filtered.Length;
            }
            finally
            {
                _updatingText = false;
            }
        }

        int prevLen = _lastValue.Length;
        _lastValue = filtered;
        UpdateCells();

        if (filtered.Length == 6 && prevLen < 6)
        {
            PinCompleted?.Invoke(this, filtered);
        }
    }

    private void HiddenPinBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            EnterPressed?.Invoke(this, EventArgs.Empty);
        }
    }
}
