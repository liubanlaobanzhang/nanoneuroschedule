using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;
using Windows.Foundation;
using Windows.UI;

namespace NanoNeuroSchedule.Controls;

/// <summary>
/// Renders a 260x260 circular ring partitioned into proportional arcs for Custom Plan mode.
/// Each segment uses its own color; completed segments are full, active segment fills by progress,
/// and the active arc gently pulses during the warning window.
/// </summary>
public sealed class SegmentedPlanRing : UserControl
{
    private const double RingSize = 260.0;
    private const double StrokeWidth = 10.0;
    private const double GapDegrees = 4.0;

    private readonly Canvas _canvas;
    private readonly List<(Microsoft.UI.Xaml.Shapes.Path Track, Microsoft.UI.Xaml.Shapes.Path Fill, double StartDeg, double SweepDeg)> _arcs = [];
    private string _lastSig = string.Empty;
    private Storyboard? _warningPulseSb;
    private int _warningPulseIdx = -1;

    public SegmentedPlanRing()
    {
        Width = RingSize;
        Height = RingSize;
        _canvas = new Canvas { Width = RingSize, Height = RingSize };
        Content = _canvas;
        IsHitTestVisible = false;
        Unloaded += (_, _) => StopWarningPulse();
    }

    public void UpdateState(
        IReadOnlyList<TimerSegment>? segments,
        int currentSegmentIndex,
        double currentProgress01,
        bool isWarningPulse)
    {
        if (segments is null || segments.Count == 0)
        {
            StopWarningPulse();
            _canvas.Children.Clear();
            _arcs.Clear();
            _lastSig = string.Empty;
            return;
        }

        bool isDark = ActualTheme == ElementTheme.Dark;
        string sig = $"{isDark}|" + string.Join("|", segments.Select(s => $"{s.Id}:{Math.Max(5, s.DurationSeconds)}:{s.ColorHex}:{s.IsBreak}"));
        if (!string.Equals(sig, _lastSig, StringComparison.Ordinal))
        {
            _lastSig = sig;
            RebuildArcs(segments, isDark);
        }

        int activeIdx = Math.Clamp(currentSegmentIndex, 0, Math.Max(0, _arcs.Count - 1));
        for (int i = 0; i < _arcs.Count; i++)
        {
            var (_, fill, startDeg, sweepDeg) = _arcs[i];
            double ratio = i < activeIdx ? 1.0 : (i == activeIdx ? Math.Clamp(currentProgress01, 0.0, 1.0) : 0.0);
            if (ratio <= 0.002)
            {
                fill.Visibility = Visibility.Collapsed;
            }
            else
            {
                fill.Visibility = Visibility.Visible;
                fill.Data = BuildArcGeometry(startDeg, Math.Max(0.8, sweepDeg * ratio));
            }
        }

        if (isWarningPulse && Ui.AnimationsEnabled && activeIdx >= 0 && activeIdx < _arcs.Count)
        {
            StartWarningPulse(activeIdx);
        }
        else
        {
            StopWarningPulse();
        }
    }

    private void RebuildArcs(IReadOnlyList<TimerSegment> segments, bool isDark)
    {
        StopWarningPulse();
        _canvas.Children.Clear();
        _arcs.Clear();

        double totalSec = segments.Sum(s => Math.Max(5, s.DurationSeconds));
        if (totalSec <= 0) return;

        int count = segments.Count;
        double totalGap = count > 1 ? count * GapDegrees : 0;
        double usableDeg = Math.Max(60.0, 360.0 - totalGap);
        double cursorDeg = -90.0; // Start at 12 o'clock

        for (int i = 0; i < count; i++)
        {
            var seg = segments[i];
            double segSec = Math.Max(5, seg.DurationSeconds);
            double sweep = usableDeg * (segSec / totalSec);
            if (count == 1) sweep = 359.5;

            Color segColor = Ui.TryParseHexColor(seg.ColorHex, out var parsed)
                ? parsed
                : (seg.IsBreak
                    ? (isDark ? Color.FromArgb(255, 0x5C, 0xC4, 0xC4) : Color.FromArgb(255, 0x1D, 0x8A, 0x8A))
                    : (isDark ? Color.FromArgb(255, 0xF4, 0x7D, 0x62) : Color.FromArgb(255, 0xF2, 0x6B, 0x4F)));

            var trackColor = Color.FromArgb(isDark ? (byte)54 : (byte)44, segColor.R, segColor.G, segColor.B);

            var trackPath = new Microsoft.UI.Xaml.Shapes.Path
            {
                Stroke = Ui.Brush(trackColor),
                StrokeThickness = StrokeWidth,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Data = BuildArcGeometry(cursorDeg, sweep)
            };
            var fillPath = new Microsoft.UI.Xaml.Shapes.Path
            {
                Stroke = Ui.Brush(segColor),
                StrokeThickness = StrokeWidth,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Visibility = Visibility.Collapsed
            };

            _canvas.Children.Add(trackPath);
            _canvas.Children.Add(fillPath);
            _arcs.Add((trackPath, fillPath, cursorDeg, sweep));

            cursorDeg += sweep + (count > 1 ? GapDegrees : 0);
        }
    }

    private static PathGeometry BuildArcGeometry(double startAngleDeg, double sweepAngleDeg)
    {
        double clampedSweep = Math.Clamp(sweepAngleDeg, 0.5, 359.5);
        double cx = RingSize / 2.0;
        double cy = RingSize / 2.0;
        double r = (RingSize - StrokeWidth) / 2.0 - 2.0;

        double startRad = startAngleDeg * Math.PI / 180.0;
        double endRad = (startAngleDeg + clampedSweep) * Math.PI / 180.0;

        var startPt = new Point(cx + r * Math.Cos(startRad), cy + r * Math.Sin(startRad));
        var endPt = new Point(cx + r * Math.Cos(endRad), cy + r * Math.Sin(endRad));

        var figure = new PathFigure
        {
            StartPoint = startPt,
            IsClosed = false,
            IsFilled = false
        };
        figure.Segments.Add(new ArcSegment
        {
            Point = endPt,
            Size = new Size(r, r),
            IsLargeArc = clampedSweep > 180.0,
            SweepDirection = SweepDirection.Clockwise
        });

        var geom = new PathGeometry();
        geom.Figures.Add(figure);
        return geom;
    }

    private void StartWarningPulse(int idx)
    {
        if (_warningPulseSb is not null && _warningPulseIdx == idx) return;
        StopWarningPulse();
        _warningPulseIdx = idx;

        var target = _arcs[idx].Fill;
        var anim = new DoubleAnimation
        {
            From = 1.0,
            To = 0.45,
            Duration = TimeSpan.FromMilliseconds(550),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        _warningPulseSb = sb;
        sb.Begin();
    }

    private void StopWarningPulse()
    {
        if (_warningPulseSb is not null)
        {
            _warningPulseSb.Stop();
            _warningPulseSb = null;
        }
        if (_warningPulseIdx >= 0 && _warningPulseIdx < _arcs.Count)
        {
            _arcs[_warningPulseIdx].Fill.Opacity = 1.0;
        }
        _warningPulseIdx = -1;
    }
}
