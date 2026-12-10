using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;

namespace NanoNeuroSchedule.Views;

public sealed partial class DeadlinePage : Page
{
    private DateOnly _weekStartDate;
    private int _spanDays = 7;
    private bool _hideCompleted = true;
    private bool _isCompactView;
    private bool _animateBarsReveal = true;
    private Storyboard? _pageSlideStoryboard;
    private Storyboard? _nowDotBreathSb;
    private bool _eventsSubscribed;
    private bool _pressFeedbackAttached;
    private bool _needsRefresh = true;
    private long _lastRenderedDataVersion = -1;
    private DateOnly _lastRenderedDate;
    private const int BarRevealStaggerMs = 100;
    private const int BarRevealDurationMs = 220;
    private const int BarTextRevealDurationMs = 400;
    private const float BarTextRevealFromScale = 1.06f;

    private sealed record RenderedBarEntry(Border Bar, FrameworkElement? TaskText, FrameworkElement? FlagIcon);

    private Border? _currentNowDot;
    private readonly Dictionary<int, RenderedBarEntry> _renderedBars = new();

    private static void PrepareBarTextHidden(FrameworkElement? element)
    {
        if (element is null) return;
        MotionHelper.StopAnimations(element);
        if (element.RenderTransform is CompositeTransform ct)
        {
            ct.ScaleX = 1.0;
            ct.ScaleY = 1.0;
        }
        element.Opacity = 0.0;
    }

    private static void StopAndResetBarText(FrameworkElement? element)
    {
        if (element is null) return;
        MotionHelper.StopAnimations(element);
        if (element.RenderTransform is CompositeTransform ct)
        {
            ct.ScaleX = 1.0;
            ct.ScaleY = 1.0;
        }
        element.Opacity = 1.0;
    }

    private static void StopAndResetBarEntry(RenderedBarEntry entry)
    {
        MotionHelper.StopAnimations(entry.Bar);
        if (entry.Bar.RenderTransform is CompositeTransform barCt)
        {
            barCt.ScaleX = 1.0;
        }
        entry.Bar.Opacity = 1.0;
        StopAndResetBarText(entry.TaskText);
        StopAndResetBarText(entry.FlagIcon);
    }

    private static void PlayBarAndTextReveal(RenderedBarEntry entry, int orderIndex, Action? onBarCompleted = null)
    {
        if (!Ui.AnimationsEnabled)
        {
            StopAndResetBarEntry(entry);
            onBarCompleted?.Invoke();
            return;
        }

        PrepareBarTextHidden(entry.TaskText);
        PrepareBarTextHidden(entry.FlagIcon);

        MotionHelper.PlayBarRevealX(
            entry.Bar,
            delayMs: Math.Max(0, orderIndex) * BarRevealStaggerMs,
            durationMs: BarRevealDurationMs,
            onCompleted: () =>
            {
                onBarCompleted?.Invoke();
                if (entry.TaskText is not null)
                {
                    MotionHelper.PlayShrinkFadeIn(
                        entry.TaskText,
                        fromScale: BarTextRevealFromScale,
                        durationMs: BarTextRevealDurationMs);
                }
                if (entry.FlagIcon is not null)
                {
                    MotionHelper.PlayShrinkFadeIn(
                        entry.FlagIcon,
                        fromScale: BarTextRevealFromScale,
                        durationMs: BarTextRevealDurationMs);
                }
            });
    }

    private void ReplayBarRevealAnimations()
    {
        if (!Ui.AnimationsEnabled) return;
        int orderIndex = 0;
        foreach (var (_, entry) in _renderedBars.OrderBy(kv => kv.Key))
        {
            PlayBarAndTextReveal(entry, orderIndex++);
        }
    }

    public DeadlinePage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        _weekStartDate = GetMonday(DateOnly.FromDateTime(DateTime.Now));

        Loaded += (_, _) =>
        {
            if (!_eventsSubscribed)
            {
                _eventsSubscribed = true;
                App.CurrentApp.DataService.DataChanged += OnDataChanged;
                if (App.CurrentApp.MainWindow is not null)
                {
                    App.CurrentApp.MainWindow.CurrentDateChanged += OnCurrentDateChanged;
                }
            }
            if (!_pressFeedbackAttached)
            {
                _pressFeedbackAttached = true;
                MotionHelper.AttachButtonPressFeedbackToTree(this);
            }

            var data = App.CurrentApp.DataService;
            var today = DateOnly.FromDateTime(DateTime.Now);
            bool dirty = _needsRefresh ||
                         _lastRenderedDataVersion != data.DataVersion ||
                         _lastRenderedDate != today;
            if (dirty)
            {
                _animateBarsReveal = true;
                RefreshView();
            }
            else
            {
                ReplayBarRevealAnimations();
                if (_currentNowDot is not null && Ui.AnimationsEnabled)
                {
                    _nowDotBreathSb?.Stop();
                    _nowDotBreathSb = MotionHelper.StartBreathingOpacity(_currentNowDot, minOpacity: 0.35, halfCycleMs: 1100);
                }
            }
        };
        Unloaded += (_, _) =>
        {
            _nowDotBreathSb?.Stop();
            _nowDotBreathSb = null;
            _pageSlideStoryboard?.Stop();
            _pageSlideStoryboard = null;
            foreach (var entry in _renderedBars.Values)
            {
                StopAndResetBarEntry(entry);
            }
            if (_eventsSubscribed)
            {
                _eventsSubscribed = false;
                App.CurrentApp.DataService.DataChanged -= OnDataChanged;
                if (App.CurrentApp.MainWindow is not null)
                {
                    App.CurrentApp.MainWindow.CurrentDateChanged -= OnCurrentDateChanged;
                }
            }
            MotionHelper.StopAnimations(this);
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is DateOnly targetDate)
        {
            _weekStartDate = GetMonday(targetDate);
            _needsRefresh = true;
            _animateBarsReveal = true;
            if (IsLoaded)
            {
                RefreshView();
            }
        }
    }

    private void OnDataChanged(object? sender, EventArgs e) => RefreshView();

    private void OnCurrentDateChanged(object? sender, DateOnly today)
    {
        if (_weekStartDate == GetMonday(today.AddDays(-1)) && GetMonday(today) != _weekStartDate)
        {
            _weekStartDate = GetMonday(today);
        }
        RefreshView();
    }

    private static DateOnly GetMonday(DateOnly date)
    {
        int diff = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-diff);
    }

    private void RefreshView() => RefreshView(slideDirection: 0);

    private void RefreshView(int slideDirection)
    {
        Span1WeekButton.Style = Ui.S(_spanDays == 7 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
        Span2WeekButton.Style = Ui.S(_spanDays == 14 ? "ChipAccentButtonStyle" : "ChipButtonStyle");

        var windowEnd = _weekStartDate.AddDays(_spanDays - 1);
        EventWeekRangeText.Text = _weekStartDate.Year == windowEnd.Year
            ? $"{_weekStartDate:M月d日} – {windowEnd:M月d日}"
            : $"{_weekStartDate:yyyy/M/d} – {windowEnd:yyyy/M/d}";

        var allWithDdl = App.CurrentApp.DataService.Store.Tasks.Where(t => t.Deadline.HasValue).ToList();
        BuildWeekHeaders();
        BuildDeadlineBars(allWithDdl);
        FontHelper.ApplyCurrentFontTo(this);
        _needsRefresh = false;
        _lastRenderedDataVersion = App.CurrentApp.DataService.DataVersion;
        _lastRenderedDate = DateOnly.FromDateTime(DateTime.Now);

        if (slideDirection != 0)
        {
            PlayPageSlideAnimation(slideDirection);
        }
    }

    private void WeekHeaderClipHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        WeekHeaderClipRect.Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
    }

    private void GanttCard_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Keeps the span-zoom transition inside the card instead of bleeding past its border.
        GanttCardClipRect.Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
    }

    private void PlayPageSlideAnimation(int direction)
    {
        _pageSlideStoryboard?.Stop();

        WeekHeaderSlideTransform.X = 0;
        WeekHeaderGrid.Opacity = 1.0;
        DeadlineBarsSlideTransform.X = 0;
        DeadlineBarsPanel.Opacity = 1.0;

        if (!Ui.AnimationsEnabled) return;

        double headerOffset = _spanDays == 14 ? 64 : 48;
        double barsOffset = _spanDays == 14 ? 44 : 36;

        var headerSlide = new DoubleAnimation
        {
            From = direction * headerOffset,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(260),
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 }
        };
        Storyboard.SetTarget(headerSlide, WeekHeaderSlideTransform);
        Storyboard.SetTargetProperty(headerSlide, "X");

        var headerFade = new DoubleAnimation
        {
            From = 0.35,
            To = 1.0,
            Duration = TimeSpan.FromMilliseconds(200),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(headerFade, WeekHeaderGrid);
        Storyboard.SetTargetProperty(headerFade, "Opacity");

        var barsSlide = new DoubleAnimation
        {
            From = direction * barsOffset,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(260),
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 }
        };
        Storyboard.SetTarget(barsSlide, DeadlineBarsSlideTransform);
        Storyboard.SetTargetProperty(barsSlide, "X");

        var barsFade = new DoubleAnimation
        {
            From = 0.4,
            To = 1.0,
            Duration = TimeSpan.FromMilliseconds(220),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(barsFade, DeadlineBarsPanel);
        Storyboard.SetTargetProperty(barsFade, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(headerSlide);
        sb.Children.Add(headerFade);
        sb.Children.Add(barsSlide);
        sb.Children.Add(barsFade);
        _pageSlideStoryboard = sb;
        sb.Begin();
    }

    private void BuildWeekHeaders()
    {
        WeekHeaderGrid.ColumnDefinitions.Clear();
        WeekHeaderGrid.Children.Clear();

        var today = DateOnly.FromDateTime(DateTime.Now);
        for (int i = 0; i < _spanDays; i++)
        {
            WeekHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var day = _weekStartDate.AddDays(i);
            bool isToday = day == today;
            bool isWeekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

            var cell = new Grid { Padding = new Thickness(2, 8, 2, 8) };
            if (isWeekend)
            {
                cell.Children.Add(new Border { Style = Ui.S("WeekendShadeStyle"), Margin = new Thickness(-2, -8, -2, -8) });
            }

            var stack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 3
            };
            stack.Children.Add(new TextBlock
            {
                Text = Ui.WeekdayCn(day.DayOfWeek),
                Style = Ui.S(isToday ? "MetaAccentTextStyle" : "MetaTextStyle"),
                HorizontalAlignment = HorizontalAlignment.Center,
                FontSize = 11
            });

            if (isToday)
            {
                stack.Children.Add(new Border
                {
                    Style = Ui.S("TodayPillStyle"),
                    Child = new TextBlock
                    {
                        Text = $"{day:M/d}",
                        Style = Ui.S("BarTextStyle"),
                        FontSize = 11
                    }
                });
            }
            else
            {
                stack.Children.Add(new TextBlock
                {
                    Text = $"{day:M/d}",
                    Style = Ui.S("MetaTextStyle"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
                });
            }

            cell.Children.Add(stack);

            var wrapper = new Border
            {
                Style = Ui.S("GanttGridLineStyle"),
                Child = cell
            };
            Grid.SetColumn(wrapper, i);
            WeekHeaderGrid.Children.Add(wrapper);
        }
    }

    private void BuildDeadlineBars(List<TaskItem> allWithDdl)
    {
        var data = App.CurrentApp.DataService;
        _nowDotBreathSb?.Stop();
        _nowDotBreathSb = null;
        _currentNowDot = null;
        foreach (var prevEntry in _renderedBars.Values)
        {
            StopAndResetBarEntry(prevEntry);
        }
        _renderedBars.Clear();
        DeadlineBarsPanel.Children.Clear();

        bool shouldRevealBars = _animateBarsReveal && Ui.AnimationsEnabled;
        _animateBarsReveal = false;

        var windowStartDt = new DateTimeOffset(_weekStartDate.ToDateTime(TimeOnly.MinValue));
        var windowEndDt = new DateTimeOffset(_weekStartDate.AddDays(_spanDays).ToDateTime(TimeOnly.MinValue));
        var filterMinDt = windowStartDt.AddDays(-7);
        var filterMaxDt = windowEndDt.AddDays(7);

        var tasksWithDdl = allWithDdl
            .Where(t => (!_hideCompleted || !t.IsCompleted) &&
                        t.Deadline!.Value >= filterMinDt &&
                        t.Deadline.Value <= filterMaxDt)
            .OrderBy(t => t.IsCompleted)
            .ThenBy(t => t.Deadline)
            .ToList();

        if (tasksWithDdl.Count == 0)
        {
            DeadlineBarsPanel.Children.Add(Ui.BuildEmptyState("\uE7C1", "当前时间范围附近暂无 Deadline"));
            return;
        }

        var totalWindowSeconds = (windowEndDt - windowStartDt).TotalSeconds;
        var now = DateTimeOffset.Now;
        bool compact = _isCompactView;
        double rowHeight = compact ? 36 : 56;

        int barOrderCounter = 0;
        for (int rowIndex = 0; rowIndex < tasksWithDdl.Count; rowIndex++)
        {
            var task = tasksWithDdl[rowIndex];
            bool isFirstRow = rowIndex == 0;

            var start = task.EffectiveStartDate;
            var ddl = task.Deadline!.Value;
            if (start > ddl) start = ddl.AddHours(-2);

            bool intersects = ddl >= windowStartDt && start <= windowEndDt;
            int capturedBarOrder = intersects ? barOrderCounter++ : -1;
            string urgency = Ui.DeadlineUrgency(task);

            var capturedTask = task;
            var folder = data.GetFolderById(task.FolderId);
            string normalTitleStyle = compact ? "SmallTaskTitleStyle" : "TaskTitleStyle";
            string doneTitleStyle = compact ? "SmallTaskTitleDoneStyle" : "TaskTitleDoneStyle";
            var titleText = new TextBlock
            {
                Text = task.Title,
                Style = Ui.S(task.IsCompleted ? doneTitleStyle : normalTitleStyle),
                VerticalAlignment = VerticalAlignment.Center
            };

            UIElement titleElement = titleText;
            if (folder is not null)
            {
                var folderColor = Ui.FolderColor(folder);
                var folderPill = new Border
                {
                    CornerRadius = new CornerRadius(compact ? 4 : 5),
                    Padding = compact ? new Thickness(5, 1, 5, 1) : new Thickness(6, 1.5, 6, 1.5),
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = Ui.Brush(Windows.UI.Color.FromArgb(0x28, folderColor.R, folderColor.G, folderColor.B)),
                    BorderBrush = Ui.Brush(Windows.UI.Color.FromArgb(0x66, folderColor.R, folderColor.G, folderColor.B)),
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock
                    {
                        Text = folder.Name,
                        FontSize = compact ? 10 : 10.5,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = Ui.Brush(folderColor),
                        MaxWidth = compact ? 64 : 76,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };

                var titleRow = new Grid
                {
                    ColumnSpacing = 6,
                    VerticalAlignment = VerticalAlignment.Center
                };
                titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(folderPill, 0);
                Grid.SetColumn(titleText, 1);
                titleRow.Children.Add(folderPill);
                titleRow.Children.Add(titleText);
                titleElement = titleRow;
            }

            string metaStyle = urgency switch
            {
                "overdue" => "MetaDangerTextStyle",
                "soon" => "MetaWarningTextStyle",
                "done" => "MetaSuccessTextStyle",
                _ => "MetaTextStyle"
            };
            var rangeSummary = $"{start.ToLocalTime():M/d HH:mm} → {ddl.ToLocalTime():M/d HH:mm}";

            UIElement labelContent;
            if (compact)
            {
                labelContent = titleElement;
            }
            else
            {
                var rangeText = new TextBlock
                {
                    Text = rangeSummary,
                    Style = Ui.S(metaStyle),
                    FontSize = 11
                };
                var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                textStack.Children.Add(titleElement);
                textStack.Children.Add(rangeText);
                labelContent = textStack;
            }

            Grid? targetRowGrid = null;
            CheckBox cb = null!;
            cb = Ui.RoundCheck(task.IsCompleted, isChecked =>
                TaskCompletionAnimator.HandleToggle(
                    capturedTask.Id,
                    isChecked,
                    cb,
                    titleText,
                    normalTitleStyle,
                    doneTitleStyle,
                    targetRowGrid));

            var focusBtn = Ui.IconButton(
                "\uE916",
                "开始专注",
                () => App.CurrentApp.MainWindow?.NavigateToFocusWithTask(capturedTask.Id),
                "IconFocusStyle",
                compact ? 12 : 14);
            if (compact)
            {
                focusBtn.Width = 26;
                focusBtn.Height = 26;
            }
            focusBtn.Opacity = 0;
            focusBtn.IsHitTestVisible = false;

            var leftGrid = new Grid
            {
                ColumnSpacing = 8,
                Padding = compact ? new Thickness(12, 2, 8, 2) : new Thickness(12, 8, 8, 8)
            };
            if (compact)
            {
                ToolTipService.SetToolTip(leftGrid, $"{task.Title}\n{rangeSummary}");
            }
            leftGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            leftGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            leftGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(cb, 0);
            Grid.SetColumn((FrameworkElement)labelContent, 1);
            Grid.SetColumn(focusBtn, 2);
            leftGrid.Children.Add(cb);
            leftGrid.Children.Add(labelContent);
            leftGrid.Children.Add(focusBtn);

            var trackGrid = new Grid { Height = rowHeight };
            for (int i = 0; i < _spanDays; i++)
            {
                trackGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var day = _weekStartDate.AddDays(i);
                bool isWeekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

                var cellGrid = new Grid();
                if (isWeekend)
                {
                    cellGrid.Children.Add(new Border { Style = Ui.S("WeekendShadeStyle") });
                }
                cellGrid.Children.Add(new Border { Style = Ui.S("GanttGridLineStyle") });
                Grid.SetColumn(cellGrid, i);
                trackGrid.Children.Add(cellGrid);
            }

            var barCanvas = new Canvas { Height = rowHeight };
            Grid.SetColumnSpan(barCanvas, _spanDays);
            trackGrid.Children.Add(barCanvas);

            var capturedStart = start;
            var capturedDdl = ddl;
            var capturedUrgency = urgency;
            var capturedFirst = isFirstRow;
            bool barRevealPending = shouldRevealBars;
            int capturedRowIndex = rowIndex;
            double lastRenderedWidth = -1;

            void RenderBar(double width)
            {
                if (width <= 0) return;
                if (Math.Abs(width - lastRenderedWidth) < 0.5) return;
                lastRenderedWidth = width;
                barCanvas.Children.Clear();
                if (_renderedBars.Remove(capturedRowIndex, out var existingEntry))
                {
                    StopAndResetBarEntry(existingEntry);
                }

                if (now >= windowStartDt && now <= windowEndDt)
                {
                    double nowRatio = (now - windowStartDt).TotalSeconds / totalWindowSeconds;
                    double nowX = nowRatio * width;

                    var nowLine = new Border
                    {
                        Style = Ui.S("NowLineStyle"),
                        Height = rowHeight
                    };
                    Canvas.SetLeft(nowLine, nowX);
                    Canvas.SetTop(nowLine, 0);
                    barCanvas.Children.Add(nowLine);

                    if (capturedFirst)
                    {
                        var nowDot = new Border { Style = Ui.S("NowDotStyle") };
                        _currentNowDot = nowDot;
                        Canvas.SetLeft(nowDot, nowX - 3);
                        Canvas.SetTop(nowDot, 0);
                        barCanvas.Children.Add(nowDot);
                        if (Ui.AnimationsEnabled)
                        {
                            _nowDotBreathSb?.Stop();
                            _nowDotBreathSb = MotionHelper.StartBreathingOpacity(nowDot, minOpacity: 0.35, halfCycleMs: 1100);
                        }
                    }
                }

                if (!intersects)
                {
                    bool earlier = capturedDdl < windowStartDt;
                    var chip = new Border
                    {
                        Style = Ui.S("ChipBorderStyle"),
                        Child = new TextBlock
                        {
                            Text = earlier
                                ? $"← {capturedDdl.ToLocalTime():M/d}"
                                : $"{capturedStart.ToLocalTime():M/d} →",
                            Style = Ui.S("MetaTextStyle")
                        }
                    };
                    Canvas.SetTop(chip, compact ? 7 : 17);
                    Canvas.SetLeft(chip, earlier ? 10 : Math.Max(10, width - 80));
                    barCanvas.Children.Add(chip);
                    return;
                }

                var clampedStart = capturedStart < windowStartDt ? windowStartDt : capturedStart;
                var clampedEnd = capturedDdl > windowEndDt ? windowEndDt : capturedDdl;

                double leftPx = ((clampedStart - windowStartDt).TotalSeconds / totalWindowSeconds) * width;
                double rightPx = ((clampedEnd - windowStartDt).TotalSeconds / totalWindowSeconds) * width;
                double barWidth = Math.Max(26, rightPx - leftPx);
                if (leftPx + barWidth > width)
                {
                    leftPx = Math.Max(0, width - barWidth);
                }

                string barStyle = capturedUrgency switch
                {
                    "done" => "BarDoneStyle",
                    "overdue" => "BarOverdueStyle",
                    "soon" => "BarSoonStyle",
                    _ => "BarActiveStyle"
                };

                bool showTitleInside = barWidth >= 72;
                var barContent = new Grid { ColumnSpacing = 4 };
                barContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                barContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                TextBlock? taskTextElement = null;
                FontIcon? flagIconElement = null;

                if (showTitleInside)
                {
                    var insideTitle = new TextBlock
                    {
                        Text = capturedTask.Title,
                        Style = Ui.S("BarTextStyle"),
                        FontSize = compact ? 11 : 12,
                        HorizontalAlignment = HorizontalAlignment.Left
                    };
                    Grid.SetColumn(insideTitle, 0);
                    barContent.Children.Add(insideTitle);
                    taskTextElement = insideTitle;
                }

                if (capturedDdl <= windowEndDt)
                {
                    var flag = Ui.Icon("\uE7C1", "IconOnAccentStyle", compact ? 10 : 11);
                    flag.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(flag, 1);
                    barContent.Children.Add(flag);
                    flagIconElement = flag;
                }

                var bar = new Border
                {
                    Style = Ui.S(barStyle),
                    Width = barWidth,
                    Child = barContent
                };
                if (compact)
                {
                    bar.Height = 20;
                    bar.Padding = new Thickness(6, 1, 6, 1);
                    bar.CornerRadius = new CornerRadius(4);
                }
                ToolTipService.SetToolTip(bar,
                    $"{capturedTask.Title}\n{capturedStart.ToLocalTime():yyyy/M/d HH:mm} → {capturedDdl.ToLocalTime():yyyy/M/d HH:mm}\n{Ui.RemainingDescription(capturedTask)}");

                Canvas.SetLeft(bar, leftPx);
                Canvas.SetTop(bar, compact ? 8 : 15);
                barCanvas.Children.Add(bar);

                if (!showTitleInside)
                {
                    var extLabel = new TextBlock
                    {
                        Text = capturedTask.Title,
                        Style = Ui.S("MetaTextStyle"),
                        MaxWidth = 160
                    };
                    double labelLeft = leftPx + barWidth + 6;
                    if (labelLeft + 100 > width)
                    {
                        labelLeft = Math.Max(4, leftPx - 120);
                    }
                    Canvas.SetLeft(extLabel, labelLeft);
                    Canvas.SetTop(extLabel, compact ? 10 : 20);
                    barCanvas.Children.Add(extLabel);
                    taskTextElement = extLabel;
                }

                var barEntry = new RenderedBarEntry(bar, taskTextElement, flagIconElement);
                _renderedBars[capturedRowIndex] = barEntry;

                if (barRevealPending)
                {
                    PlayBarAndTextReveal(
                        barEntry,
                        capturedBarOrder,
                        onBarCompleted: () => barRevealPending = false);
                }
            }

            barCanvas.SizeChanged += (_, args) => RenderBar(args.NewSize.Width);

            var rowGrid = new Grid();
            targetRowGrid = rowGrid;
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(248) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(leftGrid, 0);
            Grid.SetColumn(trackGrid, 1);
            rowGrid.Children.Add(leftGrid);
            rowGrid.Children.Add(trackGrid);

            var hoverOverlay = new Border
            {
                Style = Ui.S("GanttRowHoverStyle"),
                Opacity = 0,
                IsHitTestVisible = false,
                OpacityTransition = MotionHelper.CreateOpacityTransition(140)
            };
            focusBtn.OpacityTransition = MotionHelper.CreateOpacityTransition(140);

            var rowHost = new Grid { Background = Ui.TransparentBrush };
            rowHost.Children.Add(hoverOverlay);
            rowHost.Children.Add(rowGrid);
            MotionHelper.AttachPressFeedback(rowHost, 0.992f);

            rowHost.PointerEntered += (_, _) =>
            {
                hoverOverlay.Opacity = 1;
                focusBtn.Opacity = 1;
                focusBtn.IsHitTestVisible = true;
            };
            rowHost.PointerExited += (_, _) =>
            {
                hoverOverlay.Opacity = 0;
                focusBtn.Opacity = 0;
                focusBtn.IsHitTestVisible = false;
            };

            // Click anywhere on the row (excluding checkbox / focus button) opens the global Task Detail Drawer
            rowHost.Tapped += (_, e) =>
            {
                if (TaskRowFactory.IsInsideButtonBase(e.OriginalSource as DependencyObject, rowHost)) return;
                App.CurrentApp.MainWindow?.OpenTaskDetail(capturedTask.Id);
            };

            DeadlineBarsPanel.Children.Add(rowHost);
            if (rowIndex < tasksWithDdl.Count - 1)
            {
                DeadlineBarsPanel.Children.Add(new Border { Style = Ui.S("DividerStyle") });
            }
        }
    }

    private void Span1WeekButton_Click(object sender, RoutedEventArgs e)
    {
        if (_spanDays == 7) return;
        int previousSpan = _spanDays;
        _spanDays = 7;
        RefreshView();
        PlaySpanZoom(previousSpanDays: previousSpan);
    }

    private void Span2WeekButton_Click(object sender, RoutedEventArgs e)
    {
        if (_spanDays == 14) return;
        int previousSpan = _spanDays;
        _spanDays = 14;
        RefreshView();
        PlaySpanZoom(previousSpanDays: previousSpan);
    }

    /// <summary>
    /// Density switch animates the horizontal time axis, not the whole panel: switching to two
    /// weeks compresses the axis (each day column halves), switching back expands it. Starting
    /// from the density ratio keeps the first frame visually equivalent to the previous layout,
    /// so the change reads as the axis stretching rather than the view being redrawn.
    /// </summary>
    private void PlaySpanZoom(int previousSpanDays)
    {
        double ratio = (double)_spanDays / Math.Max(1, previousSpanDays);
        float fromScaleX = (float)Math.Clamp(ratio, 0.66, 1.5);
        MotionHelper.PlayScaleX(GanttContentHost, fromScaleX, durationMs: 240, origin: new Windows.Foundation.Point(0.0, 0.5));
    }

    private void HideCompletedToggle_Click(object sender, RoutedEventArgs e)
    {
        _hideCompleted = HideCompletedToggle.IsChecked == true;
        _animateBarsReveal = true;
        RefreshView();
        MotionHelper.PlaySlideFadeIn(DeadlineBarsPanel, offsetY: 6, durationMs: 150, fromOpacity: 0.45);
    }

    private void CompactRowToggle_Click(object sender, RoutedEventArgs e)
    {
        _isCompactView = CompactRowToggle.IsChecked == true;
        _animateBarsReveal = true;
        RefreshView();
        MotionHelper.PlaySlideFadeIn(DeadlineBarsPanel, offsetY: 6, durationMs: 150, fromOpacity: 0.45);
    }

    private void PrevWeekButton_Click(object sender, RoutedEventArgs e)
    {
        _weekStartDate = _weekStartDate.AddDays(-7);
        RefreshView(slideDirection: -1);
    }

    private void ThisWeekButton_Click(object sender, RoutedEventArgs e)
    {
        var oldWeekStart = _weekStartDate;
        var newMonday = GetMonday(DateOnly.FromDateTime(DateTime.Now));
        _weekStartDate = newMonday;
        int dir = Math.Sign(newMonday.DayNumber - oldWeekStart.DayNumber);
        RefreshView(slideDirection: dir);
    }

    private void NextWeekButton_Click(object sender, RoutedEventArgs e)
    {
        _weekStartDate = _weekStartDate.AddDays(7);
        RefreshView(slideDirection: 1);
    }
}
