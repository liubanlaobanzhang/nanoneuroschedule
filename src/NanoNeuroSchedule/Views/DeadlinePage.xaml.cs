using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using NanoNeuroSchedule.Models;
using Windows.UI;
using Windows.UI.Text;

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
            SpanDaysCombo.SelectedIndex = 0;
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

    private Brush GetBrush(string key) => (Brush)Application.Current.Resources[key];
    private Style GetStyle(string key) => (Style)Application.Current.Resources[key];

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
        EventWeekSummaryText.Text = $"{_weekStartDate:yyyy-MM-dd} 至 {windowEnd:yyyy-MM-dd}";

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

            var cellStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Spacing = 2 };
            cellStack.Children.Add(new TextBlock
            {
                Text = $"周{ShortWeekday(day.DayOfWeek)}",
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = isToday ? GetBrush("AccentTextFillColorPrimaryBrush") : GetBrush("TextFillColorSecondaryBrush")
            });

            if (isToday)
            {
                cellStack.Children.Add(new Border
                {
                    Background = GetBrush("AccentFillColorDefaultBrush"),
                    CornerRadius = new CornerRadius(999),
                    Padding = new Thickness(7, 1, 7, 2),
                    Child = new TextBlock
                    {
                        Text = day.ToString("MM/dd"),
                        FontSize = 11,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = GetBrush("TextOnAccentFillColorPrimaryBrush")
                    }
                });
            }
            else
            {
                cellStack.Children.Add(new TextBlock
                {
                    Text = day.ToString("MM/dd"),
                    FontSize = 12,
                    FontWeight = Microsoft.UI.Text.FontWeights.Medium,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            Grid.SetColumn(cellStack, i);
            WeekHeaderGrid.Children.Add(cellStack);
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
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Spacing = 6, Margin = new Thickness(0, 56, 0, 32) };
            empty.Children.Add(new FontIcon { Glyph = "\uE7C1", FontSize = 34, Foreground = GetBrush("TextFillColorTertiaryBrush"), HorizontalAlignment = HorizontalAlignment.Center });
            empty.Children.Add(new TextBlock { Text = "暂无带 Deadline 的任务", FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
            empty.Children.Add(new TextBlock { Text = "在「项目清单」中为任务设置截止日期后，将自动在这里绘制甘特条。", FontSize = 12.5, Foreground = GetBrush("TextFillColorSecondaryBrush"), HorizontalAlignment = HorizontalAlignment.Center });
            DeadlineBarsPanel.Children.Add(empty);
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
            var barColor = ResolveBarColor(task, ddl, now);

            // Left Task Info Column
            var infoGrid = new Grid { ColumnSpacing = 8 };
            infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var cb = new CheckBox
            {
                Style = GetStyle("SmallRoundCheckBoxStyle"),
                IsChecked = task.IsCompleted
            };
            cb.Click += (_, _) => data.ToggleTaskCompleted(task.Id, cb.IsChecked == true);

            var titleStack = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = task.Title,
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.Medium,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextDecorations = task.IsCompleted ? TextDecorations.Strikethrough : TextDecorations.None,
                Foreground = task.IsCompleted ? GetBrush("TextFillColorSecondaryBrush") : GetBrush("TextFillColorPrimaryBrush")
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = $"{data.GetFolderName(task.FolderId)} · {start.ToLocalTime():MM/dd} → {ddl.ToLocalTime():MM/dd HH:mm}",
                FontSize = 11,
                Foreground = GetBrush("TextFillColorSecondaryBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var focusBtn = new Button
            {
                Style = GetStyle("IconButtonStyle"),
                Width = 28,
                Height = 28,
                Content = new FontIcon { Glyph = "\uE916", FontSize = 13, Foreground = GetBrush("TomatoBrush") }
            };
            ToolTipService.SetToolTip(focusBtn, "专注此任务");
            focusBtn.Click += (_, _) => App.CurrentApp.MainWindow?.NavigateToFocusWithTask(task.Id);

            Grid.SetColumn(cb, 0);
            Grid.SetColumn(titleStack, 1);
            Grid.SetColumn(focusBtn, 2);
            infoGrid.Children.Add(cb);
            infoGrid.Children.Add(titleStack);
            infoGrid.Children.Add(focusBtn);

            // Right Gantt Track
            var trackGrid = new Grid { Height = 48 };
            for (int i = 0; i < _spanDays; i++)
            {
                trackGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var day = _weekStartDate.AddDays(i);
                bool isWeekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

                var cell = new Border
                {
                    Background = isWeekend ? GetBrush("WeekendShadeBrush") : new SolidColorBrush(Colors.Transparent),
                    BorderBrush = GetBrush("DividerStrokeColorDefaultBrush"),
                    BorderThickness = new Thickness(i == 0 ? 1 : 0, 0, 1, 0)
                };
                Grid.SetColumn(cell, i);
                trackGrid.Children.Add(cell);
            }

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

                // Today vertical indicator
                if (now >= windowStartDt && now <= windowEndDt)
                {
                    double todayX = ((now - windowStartDt).TotalSeconds / totalWindowSeconds) * width;
                    var todayLine = new Rectangle
                    {
                        Width = 1.5,
                        Height = 48,
                        Fill = GetBrush("TomatoBrush"),
                        Opacity = 0.65
                    };
                    Canvas.SetLeft(todayLine, todayX);
                    barCanvas.Children.Add(todayLine);
                }

                if (!intersects)
                {
                    var offscreenLabel = new TextBlock
                    {
                        Text = capturedDdl < windowStartDt ? "← 早于当前视图" : "晚于当前视图 →",
                        FontSize = 11,
                        Foreground = GetBrush("TextFillColorTertiaryBrush")
                    };
                    Canvas.SetLeft(offscreenLabel, 10);
                    Canvas.SetTop(offscreenLabel, 16);
                    barCanvas.Children.Add(offscreenLabel);
                    return;
                }

                var clampedStart = capturedStart < windowStartDt ? windowStartDt : capturedStart;
                var clampedEnd = capturedDdl > windowEndDt ? windowEndDt : capturedDdl;

                double leftPx = ((clampedStart - windowStartDt).TotalSeconds / totalWindowSeconds) * width;
                double rightPx = ((clampedEnd - windowStartDt).TotalSeconds / totalWindowSeconds) * width;
                double barWidth = Math.Max(32, rightPx - leftPx);
                if (leftPx + barWidth > width)
                {
                    leftPx = Math.Max(0, width - barWidth);
                }

                var bar = new Border
                {
                    Width = barWidth,
                    Height = 28,
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(barColor),
                    Opacity = capturedTask.IsCompleted ? 0.65 : 0.94,
                    Padding = new Thickness(9, 0, 9, 0),
                    Child = new TextBlock
                    {
                        Text = capturedTask.Title,
                        Foreground = new SolidColorBrush(Colors.White),
                        FontSize = 11.5,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    }
                };

                var remaining = capturedDdl - now;
                var remainLabel = capturedTask.IsCompleted
                    ? "已完成"
                    : remaining.TotalSeconds < 0
                        ? $"已逾期 {Math.Abs(remaining.TotalHours):F1} 小时"
                        : remaining.TotalDays >= 1
                            ? $"剩余 {remaining.TotalDays:F1} 天"
                            : $"剩余 {remaining.TotalHours:F1} 小时";

                ToolTipService.SetToolTip(bar,
                    $"{capturedTask.Title}\n开始：{capturedStart.ToLocalTime():yyyy-MM-dd HH:mm}\n截止：{capturedDdl.ToLocalTime():yyyy-MM-dd HH:mm}\n状态：{remainLabel}");

                Canvas.SetLeft(bar, leftPx);
                Canvas.SetTop(bar, 10);
                barCanvas.Children.Add(bar);
            }

            barCanvas.SizeChanged += (_, args) => RenderBar(args.NewSize.Width);

            var rowGrid = new Grid { ColumnSpacing = 14 };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(272) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(infoGrid, 0);
            Grid.SetColumn(trackGrid, 1);
            rowGrid.Children.Add(infoGrid);
            rowGrid.Children.Add(trackGrid);

            DeadlineBarsPanel.Children.Add(new Border
            {
                BorderBrush = GetBrush("DividerStrokeColorDefaultBrush"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 4, 0, 4),
                Child = rowGrid
            });
        }
    }

    private static Color ResolveBarColor(TaskItem task, DateTimeOffset ddl, DateTimeOffset now)
    {
        if (task.IsCompleted) return Color.FromArgb(255, 31, 138, 107);       // Calm emerald
        if (ddl < now) return Color.FromArgb(255, 216, 59, 59);              // Tomato crimson
        if ((ddl - now).TotalHours <= 24) return Color.FromArgb(255, 217, 119, 6); // Warm amber
        return Color.FromArgb(255, 79, 91, 235);                             // Brand indigo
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
