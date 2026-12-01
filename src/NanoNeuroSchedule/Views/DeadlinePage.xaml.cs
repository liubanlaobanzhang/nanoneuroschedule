using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;

namespace NanoNeuroSchedule.Views;

public sealed partial class DeadlinePage : Page
{
    private DateOnly _weekStartDate;
    private int _spanDays = 7;
    private bool _hideCompleted;

    public DeadlinePage()
    {
        InitializeComponent();
        _weekStartDate = GetMonday(DateOnly.FromDateTime(DateTime.Now));

        Loaded += (_, _) =>
        {
            App.CurrentApp.DataService.DataChanged += OnDataChanged;
            RefreshView();
        };
        Unloaded += (_, _) => App.CurrentApp.DataService.DataChanged -= OnDataChanged;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is DateOnly targetDate)
        {
            _weekStartDate = GetMonday(targetDate);
        }
    }

    private void OnDataChanged(object? sender, EventArgs e) => RefreshView();

    private static DateOnly GetMonday(DateOnly date)
    {
        int diff = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-diff);
    }

    private void RefreshView()
    {
        Span1WeekButton.Style = Ui.S(_spanDays == 7 ? "ChipAccentButtonStyle" : "ChipButtonStyle");
        Span2WeekButton.Style = Ui.S(_spanDays == 14 ? "ChipAccentButtonStyle" : "ChipButtonStyle");

        var data = App.CurrentApp.DataService;
        var allWithDdl = data.Store.Tasks.Where(t => t.Deadline.HasValue).ToList();
        var activeDdl = allWithDdl.Where(t => !t.IsCompleted).ToList();
        int overdueCount = activeDdl.Count(t => t.Deadline!.Value < DateTimeOffset.Now);

        var windowEnd = _weekStartDate.AddDays(_spanDays - 1);
        var overduePart = overdueCount > 0 ? $" · {overdueCount} 个已逾期" : string.Empty;
        EventWeekSummaryText.Text = $"{_weekStartDate:M月d日} – {windowEnd:M月d日} · {activeDdl.Count} 个待办截止{overduePart}";

        BuildWeekHeaders();
        BuildDeadlineBars(allWithDdl);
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
        DeadlineBarsPanel.Children.Clear();

        var tasksWithDdl = allWithDdl
            .Where(t => !_hideCompleted || !t.IsCompleted)
            .OrderBy(t => t.IsCompleted)
            .ThenBy(t => t.Deadline)
            .ToList();

        if (tasksWithDdl.Count == 0)
        {
            var goTasksBtn = new Button
            {
                Style = Ui.S("ChipAccentButtonStyle"),
                Content = "前往项目清单"
            };
            goTasksBtn.Click += (_, _) => App.CurrentApp.MainWindow?.NavigateToTag("tasks");

            var msg = allWithDdl.Count > 0 && _hideCompleted
                ? "所有带截止时间的任务都已完成"
                : "没有设置截止时间的任务";
            DeadlineBarsPanel.Children.Add(Ui.BuildEmptyState(
                "\uE7C1",
                msg,
                "在项目清单中为任务设置截止时间即可在这里查看",
                allWithDdl.Count == 0 ? goTasksBtn : null));
            return;
        }

        var windowStartDt = new DateTimeOffset(_weekStartDate.ToDateTime(TimeOnly.MinValue));
        var windowEndDt = new DateTimeOffset(_weekStartDate.AddDays(_spanDays).ToDateTime(TimeOnly.MinValue));
        var totalWindowSeconds = (windowEndDt - windowStartDt).TotalSeconds;
        var now = DateTimeOffset.Now;

        for (int rowIndex = 0; rowIndex < tasksWithDdl.Count; rowIndex++)
        {
            var task = tasksWithDdl[rowIndex];
            bool isFirstRow = rowIndex == 0;

            var start = task.EffectiveStartDate;
            var ddl = task.Deadline!.Value;
            if (start > ddl) start = ddl.AddHours(-2);

            bool intersects = ddl >= windowStartDt && start <= windowEndDt;
            string urgency = Ui.DeadlineUrgency(task);

            // Left column (248px)
            var capturedTask = task;
            var cb = Ui.RoundCheck(task.IsCompleted, isChecked =>
                data.ToggleTaskCompleted(capturedTask.Id, isChecked));

            var titleText = new TextBlock
            {
                Text = task.Title,
                Style = Ui.S(task.IsCompleted ? "TaskTitleDoneStyle" : "TaskTitleStyle")
            };

            string metaStyle = urgency switch
            {
                "overdue" => "MetaDangerTextStyle",
                "soon" => "MetaWarningTextStyle",
                "done" => "MetaSuccessTextStyle",
                _ => "MetaTextStyle"
            };
            var rangeText = new TextBlock
            {
                Text = $"{start.ToLocalTime():M/d} → {ddl.ToLocalTime():M/d HH:mm} · {Ui.RemainingDescription(task)}",
                Style = Ui.S(metaStyle),
                FontSize = 11
            };

            var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(titleText);
            textStack.Children.Add(rangeText);

            var focusBtn = Ui.IconButton(
                "\uE916",
                "开始专注",
                () => App.CurrentApp.MainWindow?.NavigateToFocusWithTask(capturedTask.Id),
                "IconFocusStyle",
                14);
            focusBtn.Opacity = 0;
            focusBtn.IsHitTestVisible = false;

            var leftGrid = new Grid
            {
                ColumnSpacing = 8,
                Padding = new Thickness(12, 8, 8, 8)
            };
            leftGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            leftGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            leftGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(cb, 0);
            Grid.SetColumn(textStack, 1);
            Grid.SetColumn(focusBtn, 2);
            leftGrid.Children.Add(cb);
            leftGrid.Children.Add(textStack);
            leftGrid.Children.Add(focusBtn);

            // Right Gantt track
            const double rowHeight = 56;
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

            void RenderBar(double width)
            {
                barCanvas.Children.Clear();
                if (width <= 0) return;

                // Current time line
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
                        Canvas.SetLeft(nowDot, nowX - 3);
                        Canvas.SetTop(nowDot, 0);
                        barCanvas.Children.Add(nowDot);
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
                                ? $"← 更早 {capturedDdl.ToLocalTime():M/d}"
                                : $"更晚 {capturedStart.ToLocalTime():M/d} →",
                            Style = Ui.S("MetaTextStyle")
                        }
                    };
                    Canvas.SetTop(chip, 17);
                    Canvas.SetLeft(chip, earlier ? 10 : Math.Max(10, width - 110));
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

                if (showTitleInside)
                {
                    var insideTitle = new TextBlock
                    {
                        Text = capturedTask.Title,
                        Style = Ui.S("BarTextStyle")
                    };
                    Grid.SetColumn(insideTitle, 0);
                    barContent.Children.Add(insideTitle);
                }

                if (capturedDdl <= windowEndDt)
                {
                    var flag = Ui.Icon("\uE7C1", "IconOnAccentStyle", 11);
                    flag.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(flag, 1);
                    barContent.Children.Add(flag);
                }

                var bar = new Border
                {
                    Style = Ui.S(barStyle),
                    Width = barWidth,
                    Child = barContent
                };
                ToolTipService.SetToolTip(bar,
                    $"{capturedTask.Title}\n开始：{capturedStart.ToLocalTime():yyyy-MM-dd HH:mm}\n截止：{capturedDdl.ToLocalTime():yyyy-MM-dd HH:mm}\n状态：{Ui.RemainingDescription(capturedTask)}");

                Canvas.SetLeft(bar, leftPx);
                Canvas.SetTop(bar, 15);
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
                    Canvas.SetTop(extLabel, 20);
                    barCanvas.Children.Add(extLabel);
                }
            }

            barCanvas.SizeChanged += (_, args) => RenderBar(args.NewSize.Width);

            var rowGrid = new Grid();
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
                IsHitTestVisible = false
            };

            var rowHost = new Grid();
            rowHost.Children.Add(hoverOverlay);
            rowHost.Children.Add(rowGrid);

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
        _spanDays = 7;
        RefreshView();
    }

    private void Span2WeekButton_Click(object sender, RoutedEventArgs e)
    {
        if (_spanDays == 14) return;
        _spanDays = 14;
        RefreshView();
    }

    private void HideCompletedToggle_Click(object sender, RoutedEventArgs e)
    {
        _hideCompleted = HideCompletedToggle.IsChecked == true;
        RefreshView();
    }

    private void PrevWeekButton_Click(object sender, RoutedEventArgs e)
    {
        _weekStartDate = _weekStartDate.AddDays(-7);
        RefreshView();
    }

    private void ThisWeekButton_Click(object sender, RoutedEventArgs e)
    {
        _weekStartDate = GetMonday(DateOnly.FromDateTime(DateTime.Now));
        RefreshView();
    }

    private void NextWeekButton_Click(object sender, RoutedEventArgs e)
    {
        _weekStartDate = _weekStartDate.AddDays(7);
        RefreshView();
    }
}
