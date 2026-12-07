using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;
using Windows.UI;

namespace NanoNeuroSchedule.Controls;

public sealed class PlanProgressScrubEventArgs(int segmentIndex, double progress01, bool isFinal) : EventArgs
{
    public int SegmentIndex { get; } = segmentIndex;
    public double Progress01 { get; } = progress01;
    public bool IsFinal { get; } = isFinal;
}

public sealed partial class SegmentedPlanProgressBar : UserControl
{
    private sealed class SegmentVisualSlot
    {
        public required Border OuterBorder { get; init; }
        public required Border FillRect { get; init; }
        public required Border ActiveRingBorder { get; init; }
        public double TargetRatio { get; set; }
        public int FillToken { get; set; }
        public Storyboard? FillStoryboard { get; set; }
    }

    private readonly List<SegmentVisualSlot> _slots = [];
    private string _lastStructureSig = string.Empty;
    private Storyboard? _warningStoryboard;
    private int _warningPulseIdx = -1;
    private bool _isScrubEnabled;
    private bool _isScrubbing;
    private bool _isPointerOverBar;
    private uint _scrubPointerId;
    private int _lastScrubSegmentIndex;
    private double _lastScrubProgress01;

    public bool ShowLegend { get; set; } = true;
    public double BarHeight { get; set; } = 12;
    public bool IsScrubbing => _isScrubbing;

    public bool IsScrubEnabled
    {
        get => _isScrubEnabled;
        set
        {
            if (_isScrubEnabled == value) return;
            _isScrubEnabled = value;
            SegmentsBarGrid.Padding = value ? new Thickness(0, 4, 0, 4) : new Thickness(0);
            if (!value && _isScrubbing)
            {
                EndScrub(null);
            }
            else
            {
                UpdateCursor();
            }
        }
    }

    public event EventHandler<PlanProgressScrubEventArgs>? ProgressScrubbed;

    public SegmentedPlanProgressBar()
    {
        InitializeComponent();
        SegmentsBarGrid.PointerEntered += SegmentsBarGrid_PointerEntered;
        SegmentsBarGrid.PointerExited += SegmentsBarGrid_PointerExited;
        SegmentsBarGrid.PointerPressed += SegmentsBarGrid_PointerPressed;
        SegmentsBarGrid.PointerMoved += SegmentsBarGrid_PointerMoved;
        SegmentsBarGrid.PointerReleased += SegmentsBarGrid_PointerReleased;
        SegmentsBarGrid.PointerCaptureLost += SegmentsBarGrid_PointerCaptureLost;

        Unloaded += (_, _) =>
        {
            StopWarningPulse();
            StopAllFillAnimations();
            _isScrubbing = false;
            _isPointerOverBar = false;
            UpdateCursor();
        };
    }

    public void UpdateState(
        IReadOnlyList<TimerSegment>? segments,
        int currentSegmentIndex,
        double currentProgress01,
        bool isWarningPulse = false,
        bool animate = true)
    {
        if (segments is null || segments.Count == 0)
        {
            _lastStructureSig = string.Empty;
            StopWarningPulse();
            StopAllFillAnimations();
            SegmentsBarGrid.Children.Clear();
            SegmentsBarGrid.ColumnDefinitions.Clear();
            _slots.Clear();
            LegendPanel.Children.Clear();
            LegendPanel.Visibility = Visibility.Collapsed;
            return;
        }

        string sig = $"{BarHeight:F1}|{ShowLegend}|" + string.Join("|", segments.Select(s =>
            $"{s.Id}:{Math.Max(5, s.DurationSeconds)}:{s.ColorHex}:{s.Name}:{s.Kind}"));
        bool rebuilt = false;
        if (!string.Equals(sig, _lastStructureSig, StringComparison.Ordinal))
        {
            _lastStructureSig = sig;
            RebuildStructure(segments);
            rebuilt = true;
        }

        int activeIdx = currentSegmentIndex < 0
            ? -1
            : Math.Clamp(currentSegmentIndex, 0, _slots.Count - 1);
        bool shouldAnimate = animate && !rebuilt && Ui.AnimationsEnabled;

        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            double ratio = activeIdx < 0
                ? 0.0
                : (i < activeIdx
                    ? 1.0
                    : (i == activeIdx ? Math.Clamp(currentProgress01, 0.0, 1.0) : 0.0));

            slot.ActiveRingBorder.Opacity = i == activeIdx ? 1.0 : 0.0;
            UpdateSlotFill(slot, ratio, shouldAnimate, forceSync: rebuilt);
        }

        if (isWarningPulse && activeIdx >= 0 && Ui.AnimationsEnabled)
        {
            StartWarningPulse(activeIdx);
        }
        else
        {
            StopWarningPulse();
        }
    }

    private void RebuildStructure(IReadOnlyList<TimerSegment> segments)
    {
        StopWarningPulse();
        StopAllFillAnimations();
        SegmentsBarGrid.Children.Clear();
        SegmentsBarGrid.ColumnDefinitions.Clear();
        _slots.Clear();
        LegendPanel.Children.Clear();

        double corner = Math.Max(3, BarHeight / 2.0);
        for (int i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            int duration = Math.Max(5, seg.DurationSeconds);
            SegmentsBarGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(duration, GridUnitType.Star)
            });

            bool isDark = ActualTheme == ElementTheme.Dark;
            Color segColor = Ui.TryParseHexColor(seg.ColorHex, out var parsed)
                ? parsed
                : (seg.IsBreak
                    ? (isDark ? Color.FromArgb(255, 0x5C, 0xC4, 0xC4) : Color.FromArgb(255, 0x1D, 0x8A, 0x8A))
                    : (isDark ? Color.FromArgb(255, 0xF4, 0x7D, 0x62) : Color.FromArgb(255, 0xF2, 0x6B, 0x4F)));
            var trackColor = Color.FromArgb(64, segColor.R, segColor.G, segColor.B);
            var activeRingColor = Color.FromArgb(220, segColor.R, segColor.G, segColor.B);

            var innerGrid = new Grid();

            var fillRect = new Border
            {
                Background = Ui.Brush(segColor),
                CornerRadius = new CornerRadius(Math.Max(2, corner - 1)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Stretch,
                Width = 0
            };
            innerGrid.Children.Add(fillRect);

            var activeRing = new Border
            {
                CornerRadius = new CornerRadius(corner),
                BorderBrush = Ui.Brush(activeRingColor),
                BorderThickness = new Thickness(1.5),
                Background = Ui.Brush(Colors.Transparent),
                IsHitTestVisible = false,
                Opacity = 0.0,
                OpacityTransition = MotionHelper.CreateOpacityTransition(180)
            };
            innerGrid.Children.Add(activeRing);

            var outer = new Border
            {
                Height = BarHeight,
                CornerRadius = new CornerRadius(corner),
                Background = Ui.Brush(trackColor),
                BorderThickness = new Thickness(0),
                Child = innerGrid
            };
            ToolTipService.SetToolTip(outer, $"{seg.Name} {FormatSegmentDurationText(duration)}");

            Grid.SetColumn(outer, i);
            SegmentsBarGrid.Children.Add(outer);

            var slot = new SegmentVisualSlot
            {
                OuterBorder = outer,
                FillRect = fillRect,
                ActiveRingBorder = activeRing
            };
            outer.SizeChanged += (_, _) => SyncSlotWidthImmediate(slot);
            _slots.Add(slot);

            if (ShowLegend && segments.Count <= 6)
            {
                var chip = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center
                };
                chip.Children.Add(Ui.Dot(segColor, 7));
                chip.Children.Add(new TextBlock
                {
                    Text = seg.Name,
                    Style = Ui.S("MetaTextStyle"),
                    FontSize = 11
                });
                LegendPanel.Children.Add(chip);
            }
        }

        LegendPanel.Visibility = ShowLegend && LegendPanel.Children.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private static string FormatSegmentDurationText(int durationSeconds)
    {
        int sec = Math.Max(1, durationSeconds);
        if (sec < 60) return $"{sec} 秒";

        int totalMins = sec / 60;
        int remSec = sec % 60;
        if (totalMins < 60)
        {
            return remSec == 0 ? $"{totalMins} 分钟" : $"{totalMins} 分 {remSec} 秒";
        }

        int hours = totalMins / 60;
        int remMins = totalMins % 60;
        if (remMins == 0 && remSec == 0) return $"{hours} 小时";
        if (remSec == 0) return $"{hours} 小时 {remMins} 分";
        return $"{hours} 小时 {remMins} 分 {remSec} 秒";
    }

    private static void SyncSlotWidthImmediate(SegmentVisualSlot slot)
    {
        slot.FillToken++;
        slot.FillStoryboard?.Stop();
        slot.FillStoryboard = null;
        double availW = slot.OuterBorder.ActualWidth;
        slot.FillRect.Width = availW > 0 ? Math.Max(0, availW * slot.TargetRatio) : 0;
    }

    private static void UpdateSlotFill(SegmentVisualSlot slot, double ratio, bool animate, bool forceSync)
    {
        if (!forceSync && Math.Abs(slot.TargetRatio - ratio) < 0.0005) return;

        slot.TargetRatio = ratio;
        double availW = slot.OuterBorder.ActualWidth;
        if (availW <= 0 || !animate)
        {
            SyncSlotWidthImmediate(slot);
            return;
        }

        double targetW = Math.Max(0, availW * ratio);
        double currentW = double.IsNaN(slot.FillRect.Width) ? slot.FillRect.ActualWidth : slot.FillRect.Width;
        currentW = Math.Max(0, currentW);

        int token = ++slot.FillToken;
        slot.FillStoryboard?.Stop();
        slot.FillStoryboard = null;

        if (Math.Abs(currentW - targetW) < 0.5)
        {
            slot.FillRect.Width = targetW;
            return;
        }

        slot.FillRect.Width = currentW;
        var anim = new DoubleAnimation
        {
            From = currentW,
            To = targetW,
            Duration = TimeSpan.FromMilliseconds(220),
            EnableDependentAnimation = true,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(anim, slot.FillRect);
        Storyboard.SetTargetProperty(anim, "Width");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Completed += (_, _) =>
        {
            if (token != slot.FillToken) return;
            slot.FillRect.Width = targetW;
            slot.FillStoryboard = null;
        };
        slot.FillStoryboard = sb;
        sb.Begin();
    }

    private void StopAllFillAnimations()
    {
        foreach (var slot in _slots)
        {
            slot.FillToken++;
            slot.FillStoryboard?.Stop();
            slot.FillStoryboard = null;
        }
    }

    private void StartWarningPulse(int idx)
    {
        if (idx < 0 || idx >= _slots.Count) return;
        if (_warningStoryboard is not null && _warningPulseIdx == idx) return;

        StopWarningPulse();
        _warningPulseIdx = idx;
        var target = _slots[idx].FillRect;

        var pulse = new DoubleAnimation
        {
            From = 1.0,
            To = 0.42,
            Duration = TimeSpan.FromMilliseconds(550),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(pulse, target);
        Storyboard.SetTargetProperty(pulse, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(pulse);
        _warningStoryboard = sb;
        sb.Begin();
    }

    private void StopWarningPulse()
    {
        if (_warningStoryboard is not null)
        {
            _warningStoryboard.Stop();
            _warningStoryboard = null;
        }
        if (_warningPulseIdx >= 0 && _warningPulseIdx < _slots.Count)
        {
            _slots[_warningPulseIdx].FillRect.Opacity = 1.0;
        }
        _warningPulseIdx = -1;
    }

    private void SegmentsBarGrid_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOverBar = true;
        UpdateCursor();
    }

    private void SegmentsBarGrid_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOverBar = false;
        UpdateCursor();
    }

    private void SegmentsBarGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_isScrubEnabled || _slots.Count == 0) return;
        var pt = e.GetCurrentPoint(SegmentsBarGrid);
        if (!pt.Properties.IsLeftButtonPressed) return;

        _isScrubbing = true;
        _scrubPointerId = e.Pointer.PointerId;
        SegmentsBarGrid.CapturePointer(e.Pointer);
        UpdateCursor();
        EmitScrubAt(pt.Position.X, isFinal: false);
        e.Handled = true;
    }

    private void SegmentsBarGrid_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isScrubbing || e.Pointer.PointerId != _scrubPointerId) return;
        var pt = e.GetCurrentPoint(SegmentsBarGrid);
        if (!pt.Properties.IsLeftButtonPressed)
        {
            EndScrub(e.Pointer);
            ProgressScrubbed?.Invoke(this, new PlanProgressScrubEventArgs(_lastScrubSegmentIndex, _lastScrubProgress01, isFinal: true));
            return;
        }
        EmitScrubAt(pt.Position.X, isFinal: false);
        e.Handled = true;
    }

    private void SegmentsBarGrid_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isScrubbing || e.Pointer.PointerId != _scrubPointerId) return;
        var pt = e.GetCurrentPoint(SegmentsBarGrid);
        EndScrub(e.Pointer);
        EmitScrubAt(pt.Position.X, isFinal: true);
        e.Handled = true;
    }

    private void SegmentsBarGrid_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_isScrubbing || e.Pointer.PointerId != _scrubPointerId) return;
        _isScrubbing = false;
        UpdateCursor();
        ProgressScrubbed?.Invoke(this, new PlanProgressScrubEventArgs(_lastScrubSegmentIndex, _lastScrubProgress01, isFinal: true));
    }

    private void EndScrub(Pointer? pointer)
    {
        _isScrubbing = false;
        if (pointer is not null)
        {
            try { SegmentsBarGrid.ReleasePointerCapture(pointer); } catch { }
        }
        else
        {
            try { SegmentsBarGrid.ReleasePointerCaptures(); } catch { }
        }
        UpdateCursor();
    }

    private void EmitScrubAt(double x, bool isFinal)
    {
        if (_slots.Count == 0) return;

        int targetIdx = _slots.Count - 1;
        double targetRatio = 1.0;

        for (int i = 0; i < _slots.Count; i++)
        {
            var outer = _slots[i].OuterBorder;
            double w = outer.ActualWidth;
            if (w <= 0) continue;

            double left = outer.TransformToVisual(SegmentsBarGrid).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
            double right = left + w;

            if (x < left)
            {
                targetIdx = i;
                targetRatio = 0.0;
                break;
            }
            if (x <= right)
            {
                targetIdx = i;
                targetRatio = Math.Clamp((x - left) / Math.Max(1.0, w), 0.0, 1.0);
                break;
            }
        }

        _lastScrubSegmentIndex = targetIdx;
        _lastScrubProgress01 = targetRatio;
        ProgressScrubbed?.Invoke(this, new PlanProgressScrubEventArgs(targetIdx, targetRatio, isFinal));
    }

    private void UpdateCursor()
    {
        if (_isScrubEnabled && _isScrubbing)
        {
            ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        }
        else if (_isScrubEnabled && _isPointerOverBar)
        {
            ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
        }
        else
        {
            ProtectedCursor = null;
        }
    }
}
