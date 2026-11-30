using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NanoNeuroSchedule.Models;

namespace NanoNeuroSchedule.Views;

public sealed partial class DeadlinePage : Page
{
    private DateOnly _weekStartDate;
    private int _spanDays = 7;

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

    private static string ShortWeekday(DayOfWeek dow) => dow switch
    {
        DayOfWeek.Monday => "一",
        DayOfWeek.Tuesday => "二",
        DayOfWeek.Wednesday => "三",
        DayOfWeek.Thursday => "四",
        DayOfWeek.Friday => "五",
        DayOfWeek.Saturday => "六",
        DayOfWeek.Sunday => "日",
        _ => ""
    };

    private void RefreshView()
    {
        var windowEnd = _weekStartDate.AddDays(_spanDays - 1);
        EventWeekSummaryText.Text = $"大事件周区间：{_weekStartDate:yyyy-MM-dd} 至 {windowEnd:yyyy-MM-dd}（横向条表示任务开始时间至 Deadline）";

        BuildWeekHeaders();
        BuildDeadlineBars();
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

            var label = new TextBlock
            {
                Text = isToday ? $"周{ShortWeekday(day.DayOfWeek)}\n{day:MM/dd}*" : $"周{ShortWeekday(day.DayOfWeek)}\n{day:MM/dd}",
                FontSize = 12,
                TextAlignment = TextAlignment.Center,
                FontWeight = isToday ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal
            };
            Grid.SetColumn(label, i);
            WeekHeaderGrid.Children.Add(label);
        }
    }

    private void BuildDeadlineBars()
    {
        var data = App.CurrentApp.DataService;
        DeadlineBarsPanel.Children.Clear();

        var tasksWithDdl = data.Store.Tasks
            .Where(t => t.Deadline.HasValue)
            .OrderBy(t => t.IsCompleted)
            .ThenBy(t => t.Deadline)
            .ToList();

        if (tasksWithDdl.Count == 0)
        {
            DeadlineBarsPanel.Children.Add(new TextBlock
            {
                Text = "暂无设置了 Deadline 的任务。请在「项目清单」中为任务添加 DDL。",
                Margin = new Thickness(4, 12, 4, 12)
            });
            return;
        }

        var windowStartDt = new DateTimeOffset(_weekStartDate.ToDateTime(TimeOnly.MinValue));
        var windowEndDt = new DateTimeOffset(_weekStartDate.AddDays(_spanDays).ToDateTime(TimeOnly.MinValue));
        var totalWindowSeconds = (windowEndDt - windowStartDt).TotalSeconds;
        var now = DateTimeOffset.Now;

        foreach (var task in tasksWithDdl)
        {
            var start = task.EffectiveStartDate;
            var ddl = task.Deadline!.Value;
            if (start > ddl) start = ddl.AddHours(-2);

            bool intersects = ddl >= windowStartDt && start <= windowEndDt;

            // Left metadata column
            var cb = new CheckBox
            {
                IsChecked = task.IsCompleted,
                Content = task.Title,
                MinWidth = 0
            };
            cb.Click += (_, _) => data.ToggleTaskCompleted(task.Id, cb.IsChecked == true);

            var statusTag = task.IsCompleted
                ? "已完成"
                : (ddl < now ? "已逾期" : "进行中");
            var rangeText = new TextBlock
            {
                Text = $"{start.ToLocalTime():MM/dd} → {ddl.ToLocalTime():MM/dd HH:mm}  [{statusTag}]",
                FontSize = 11,
                Opacity = 0.75
            };

            var focusBtn = new Button { Content = "专注", FontSize = 11, Padding = new Thickness(6, 2, 6, 2) };
            focusBtn.Click += (_, _) => App.CurrentApp.MainWindow?.NavigateToFocusWithTask(task.Id);

            var infoStack = new StackPanel { Spacing = 2 };
            infoStack.Children.Add(cb);
            infoStack.Children.Add(rangeText);
            infoStack.Children.Add(focusBtn);

            // Right Gantt track
            var trackGrid = new Grid { Height = 44 };
            // Background day grid lines
            for (int i = 0; i < _spanDays; i++)
            {
                trackGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var cell = new Border
                {
                    BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                    BorderThickness = new Thickness(0, 0, 1, 0),
                    Opacity = 0.35
                };
                Grid.SetColumn(cell, i);
                trackGrid.Children.Add(cell);
            }

            // Proportional bar overlay using a Canvas updated on SizeChanged
            var barCanvas = new Canvas();
            Grid.SetColumnSpan(barCanvas, _spanDays);
            trackGrid.Children.Add(barCanvas);

            var capturedStart = start;
            var capturedDdl = ddl;
            var capturedTask = task;

            void RenderBar(double width)
            {
                barCanvas.Children.Clear();
                if (width <= 0) return;

                // Today vertical marker line
                if (now >= windowStartDt && now <= windowEndDt)
                {
                    double todayRatio = (now - windowStartDt).TotalSeconds / totalWindowSeconds;
                    var todayLine = new Border
                    {
                        Width = 2,
                        Height = 44,
                        Background = new SolidColorBrush(Colors.OrangeRed),
                        Opacity = 0.6
                    };
                    Canvas.SetLeft(todayLine, todayRatio * width);
                    barCanvas.Children.Add(todayLine);
                }

                if (!intersects)
                {
                    var offscreenLabel = new TextBlock
                    {
                        Text = capturedDdl < windowStartDt ? "← 早于当前视图" : "晚于当前视图 →",
                        FontSize = 11,
                        Opacity = 0.55
                    };
                    Canvas.SetLeft(offscreenLabel, 8);
                    Canvas.SetTop(offscreenLabel, 13);
                    barCanvas.Children.Add(offscreenLabel);
                    return;
                }

                var clampedStart = capturedStart < windowStartDt ? windowStartDt : capturedStart;
                var clampedEnd = capturedDdl > windowEndDt ? windowEndDt : capturedDdl;

                double leftPx = ((clampedStart - windowStartDt).TotalSeconds / totalWindowSeconds) * width;
                double rightPx = ((clampedEnd - windowStartDt).TotalSeconds / totalWindowSeconds) * width;
                double barWidth = Math.Max(24, rightPx - leftPx);
                if (leftPx + barWidth > width)
                {
                    leftPx = Math.Max(0, width - barWidth);
                }

                var barColor = capturedTask.IsCompleted
                    ? Colors.SeaGreen
                    : (capturedDdl < now ? Colors.Crimson : Colors.SteelBlue);

                var bar = new Border
                {
                    Width = barWidth,
                    Height = 26,
                    CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(barColor),
                    Padding = new Thickness(6, 0, 6, 0),
                    Child = new TextBlock
                    {
                        Text = capturedTask.Title,
                        Foreground = new SolidColorBrush(Colors.White),
                        FontSize = 11,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    }
                };
                ToolTipService.SetToolTip(bar,
                    $"{capturedTask.Title}\n开始：{capturedStart.ToLocalTime():yyyy-MM-dd HH:mm}\nDDL：{capturedDdl.ToLocalTime():yyyy-MM-dd HH:mm}");

                Canvas.SetLeft(bar, leftPx);
                Canvas.SetTop(bar, 9);
                barCanvas.Children.Add(bar);
            }

            barCanvas.SizeChanged += (_, args) => RenderBar(args.NewSize.Width);

            var rowGrid = new Grid { ColumnSpacing = 12 };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(infoStack, 0);
            Grid.SetColumn(trackGrid, 1);
            rowGrid.Children.Add(infoStack);
            rowGrid.Children.Add(trackGrid);

            DeadlineBarsPanel.Children.Add(new Border
            {
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Child = rowGrid
            });
        }
    }

    private void SpanDaysCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (SpanDaysCombo.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag as string, out var days))
        {
            _spanDays = days;
            RefreshView();
        }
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
