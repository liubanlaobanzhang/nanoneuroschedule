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

    private Storyboard? _shakeStoryboard;

    public void PlayErrorShake()
    {
        if (!Ui.AnimationsEnabled) return;

        _shakeStoryboard?.Stop();
        PinShakeTransform.X = 0;

        var anim = new DoubleAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = 0 });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(45), Value = -9 });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(95), Value = 9 });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(145), Value = -6 });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(195), Value = 6 });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(240), Value = -3 });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(280), Value = 0 });

        Storyboard.SetTarget(anim, PinShakeTransform);
        Storyboard.SetTargetProperty(anim, "X");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        _shakeStoryboard = sb;
        sb.Begin();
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

        var defaultBrush = Application.Current.Resources["ControlStrokeColorDefaultBrush"] as Brush;
        var accentBrush = Application.Current.Resources["AccentFillColorDefaultBrush"] as Brush;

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
