using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NanoNeuroSchedule.Models;
using Windows.System;
using Windows.UI.Text;

namespace NanoNeuroSchedule.Views;

public sealed partial class SchedulePage : Page
{
    private DateOnly _selectedDate = DateOnly.FromDateTime(DateTime.Now);
    private DateOnly _weekStartDate;

    public SchedulePage()
    {
        InitializeComponent();
        _weekStartDate = GetMonday(_selectedDate);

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
            _selectedDate = targetDate;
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

    private static string GetChineseWeekday(DayOfWeek dow) => dow switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        DayOfWeek.Sunday => "周日",
        _ => ""
    };

    private void RefreshView()
    {
        var weekEnd = _weekStartDate.AddDays(6);
        RangeTitleText.Text = $"{_weekStartDate:yyyy年MM月dd日} — {weekEnd:MM月dd日} · 点击圆角日期块切换详情，或直接勾选核销";

        BuildTimelineBlocks();
        BuildSelectedDayDetails();
    }

    private void BuildTimelineBlocks()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);

        TimelineGrid.ColumnDefinitions.Clear();
        TimelineGrid.Children.Clear();

        for (int i = 0; i < 7; i++)
        {
            TimelineGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var day = _weekStartDate.AddDays(i);
            var dayTasks = data.Store.Tasks.Where(t => t.IsAssignedToDate(day)).ToList();
            var completed = dayTasks.Count(t => t.IsCompleted);
            var total = dayTasks.Count;
            var ratio = total == 0 ? 0.0 : (double)completed / total * 100.0;

            bool isSelected = day == _selectedDate;
            bool isToday = day == today;
            bool isWeekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

            var cardStack = new StackPanel { Spacing = 8 };

            // Top Date Header (clickable to select day)
            var headerGrid = new Grid();
            var leftDate = new StackPanel { Spacing = 0 };
            leftDate.Children.Add(new TextBlock
            {
                Text = GetChineseWeekday(day.DayOfWeek),
                FontSize = 11,
                Foreground = isToday ? GetBrush("AccentTextFillColorPrimaryBrush") : GetBrush("TextFillColorSecondaryBrush")
            });
            leftDate.Children.Add(new TextBlock
            {
                Text = day.Day.ToString("00"),
                FontSize = 22,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = isToday ? GetBrush("AccentTextFillColorPrimaryBrush") : GetBrush("TextFillColorPrimaryBrush")
            });
            headerGrid.Children.Add(leftDate);

            if (isToday)
            {
                var todayBadge = new Border
                {
                    Background = GetBrush("AccentFillColorDefaultBrush"),
                    CornerRadius = new CornerRadius(999),
                    Padding = new Thickness(7, 2, 7, 3),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock
                    {
                        Text = "今天",
                        FontSize = 10,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = GetBrush("TextOnAccentFillColorPrimaryBrush")
                    }
                };
                headerGrid.Children.Add(todayBadge);
            }
            else
            {
                headerGrid.Children.Add(new TextBlock
                {
                    Text = day.ToString("MM月"),
                    FontSize = 11,
                    Foreground = GetBrush("TextFillColorTertiaryBrush"),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top
                });
            }

            var headerBtn = new Button
            {
                Style = GetStyle("SubtleButtonStyle"),
                Content = headerGrid,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(2)
            };
            var capturedDay = day;
            headerBtn.Click += (_, _) =>
            {
                _selectedDate = capturedDay;
                RefreshView();
            };
            cardStack.Children.Add(headerBtn);

            // Completion Ratio Bar & Caption
            var ratioStack = new StackPanel { Spacing = 4 };
            var ratioRow = new Grid();
            ratioRow.Children.Add(new TextBlock
            {
                Text = total == 0 ? "无任务" : $"{completed}/{total}",
                FontSize = 11,
                Foreground = GetBrush("TextFillColorSecondaryBrush")
            });
            ratioRow.Children.Add(new TextBlock
            {
                Text = total == 0 ? "—" : $"{ratio:F0}%",
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = total > 0 && completed == total ? GetBrush("SmartAllBrush") : GetBrush("TextFillColorSecondaryBrush"),
                HorizontalAlignment = HorizontalAlignment.Right
            });
            ratioStack.Children.Add(ratioRow);

            var progress = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = ratio
            };
            if (total > 0 && completed == total)
            {
                progress.Foreground = GetBrush("SmartAllBrush");
            }
            ratioStack.Children.Add(progress);
            cardStack.Children.Add(ratioStack);

            // Compact tasks inside the rounded date block (direct check-off!)
            var tasksStack = new StackPanel { Spacing = 5 };
            if (dayTasks.Count == 0)
            {
                tasksStack.Children.Add(new TextBlock
                {
                    Text = "点击安排任务",
                    FontSize = 11,
                    Foreground = GetBrush("TextFillColorTertiaryBrush"),
                    Margin = new Thickness(0, 6, 0, 0)
                });
            }
            else
            {
                foreach (var task in dayTasks.OrderBy(t => t.IsCompleted).Take(4))
                {
                    var miniRow = new Grid { ColumnSpacing = 6 };
                    miniRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    miniRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var cb = new CheckBox
                    {
                        Style = GetStyle("SmallRoundCheckBoxStyle"),
                        IsChecked = task.IsCompleted
                    };
                    var capturedTaskId = task.Id;
                    cb.Click += (_, _) => data.ToggleTaskCompleted(capturedTaskId, cb.IsChecked == true);

                    var lbl = new TextBlock
                    {
                        Text = task.Title,
                        FontSize = 11.5,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextDecorations = task.IsCompleted ? TextDecorations.Strikethrough : TextDecorations.None,
                        Foreground = task.IsCompleted ? GetBrush("TextFillColorTertiaryBrush") : GetBrush("TextFillColorPrimaryBrush")
                    };
                    ToolTipService.SetToolTip(lbl, task.Title);

                    Grid.SetColumn(cb, 0);
                    Grid.SetColumn(lbl, 1);
                    miniRow.Children.Add(cb);
                    miniRow.Children.Add(lbl);
                    tasksStack.Children.Add(miniRow);
                }

                if (dayTasks.Count > 4)
                {
                    tasksStack.Children.Add(new TextBlock
                    {
                        Text = $"+{dayTasks.Count - 4} 项更多...",
                        FontSize = 11,
                        Foreground = GetBrush("AccentTextFillColorPrimaryBrush")
                    });
                }
            }
            cardStack.Children.Add(tasksStack);

            // Rounded Date Block Card
            var bg = isSelected
                ? GetBrush("AccentSubtleBrush")
                : (isWeekend ? GetBrush("WeekendShadeBrush") : GetBrush("CardBackgroundFillColorDefaultBrush"));

            var border = new Border
            {
                MinHeight = 208,
                CornerRadius = new CornerRadius(16),
                Background = bg,
                BorderThickness = new Thickness(isSelected ? 1.5 : 1),
                BorderBrush = isSelected
                    ? GetBrush("AccentFillColorDefaultBrush")
                    : GetBrush("CardStrokeColorDefaultBrush"),
                Padding = new Thickness(12, 10, 12, 12),
                Child = cardStack
            };

            Grid.SetColumn(border, i);
            TimelineGrid.Children.Add(border);
        }
    }

    private void BuildSelectedDayDetails()
    {
        var data = App.CurrentApp.DataService;
        var dayTasks = data.Store.Tasks.Where(t => t.IsAssignedToDate(_selectedDate)).ToList();
        var completed = dayTasks.Count(t => t.IsCompleted);
        var total = dayTasks.Count;
        var ratio = total == 0 ? 0.0 : (double)completed / total * 100.0;

        SelectedDayHeaderText.Text = $"{_selectedDate:yyyy年MM月dd日} · {GetChineseWeekday(_selectedDate.DayOfWeek)}";
        SelectedDayRatioText.Text = total == 0
            ? "当天暂无分配任务，可在下方快速新建或从已有待办中分配"
            : $"已完成 {completed} / {total} 项任务";
        SelectedDayProgressBar.Value = ratio;
        SelectedDayPercentPill.Text = total == 0 ? "0%" : $"{ratio:F0}%";

        UnscheduledTaskCombo.ItemsSource = data.Store.Tasks
            .Where(t => !t.IsCompleted && !t.IsAssignedToDate(_selectedDate))
            .ToList();

        SelectedDayTasksPanel.Children.Clear();
        if (dayTasks.Count == 0)
        {
            SelectedDayTasksPanel.Children.Add(new TextBlock
            {
                Text = "这一天很轻松，还没有排期任务。",
                FontSize = 13,
                Foreground = GetBrush("TextFillColorSecondaryBrush"),
                Margin = new Thickness(2, 12, 0, 8)
            });
            return;
        }

        foreach (var task in dayTasks.OrderBy(t => t.IsCompleted).ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue))
        {
            var cb = new CheckBox
            {
                Style = GetStyle("RoundCheckBoxStyle"),
                IsChecked = task.IsCompleted
            };
            cb.Click += (_, _) => data.ToggleTaskCompleted(task.Id, cb.IsChecked == true);

            var title = new TextBlock
            {
                Text = task.Title,
                FontSize = 14,
                TextDecorations = task.IsCompleted ? TextDecorations.Strikethrough : TextDecorations.None,
                Foreground = task.IsCompleted ? GetBrush("TextFillColorSecondaryBrush") : GetBrush("TextFillColorPrimaryBrush")
            };

            var folderName = data.GetFolderName(task.FolderId);
            var ddlText = task.Deadline.HasValue ? $"DDL {task.Deadline.Value.ToLocalTime():MM/dd HH:mm}" : "无 DDL";
            var sub = new TextBlock
            {
                Text = $"{folderName}  ·  {ddlText}",
                FontSize = 11.5,
                Foreground = GetBrush("TextFillColorSecondaryBrush")
            };

            var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(title);
            textStack.Children.Add(sub);

            var focusBtn = new Button
            {
                Style = GetStyle("IconButtonStyle"),
                Content = new FontIcon { Glyph = "\uE916", FontSize = 14, Foreground = GetBrush("TomatoBrush") }
            };
            ToolTipService.SetToolTip(focusBtn, "设为专注项目");
            focusBtn.Click += (_, _) => App.CurrentApp.MainWindow?.NavigateToFocusWithTask(task.Id);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center
            };
            actions.Children.Add(focusBtn);

            if (task.PlannedDate.HasValue)
            {
                var unassignBtn = new Button
                {
                    Style = GetStyle("IconButtonStyle"),
                    Content = new FontIcon { Glyph = "\uE711", FontSize = 12 }
                };
                ToolTipService.SetToolTip(unassignBtn, "移出当天排期");
                unassignBtn.Click += (_, _) =>
                {
                    task.PlannedDate = null;
                    data.UpdateTask(task);
                };
                actions.Children.Add(unassignBtn);
            }

            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(cb, 0);
            Grid.SetColumn(textStack, 1);
            Grid.SetColumn(actions, 2);
            grid.Children.Add(cb);
            grid.Children.Add(textStack);
            grid.Children.Add(actions);

            SelectedDayTasksPanel.Children.Add(new Border
            {
                Background = GetBrush("CardBackgroundFillColorDefaultBrush"),
                BorderBrush = GetBrush("CardStrokeColorDefaultBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 9, 10, 9),
                Child = grid
            });
        }
    }

    private void PrevWeekButton_Click(object sender, RoutedEventArgs e)
    {
        _weekStartDate = _weekStartDate.AddDays(-7);
        _selectedDate = _selectedDate.AddDays(-7);
        RefreshView();
    }

    private void TodayButton_Click(object sender, RoutedEventArgs e)
    {
        _selectedDate = DateOnly.FromDateTime(DateTime.Now);
        _weekStartDate = GetMonday(_selectedDate);
        RefreshView();
    }

    private void NextWeekButton_Click(object sender, RoutedEventArgs e)
    {
        _weekStartDate = _weekStartDate.AddDays(7);
        _selectedDate = _selectedDate.AddDays(7);
        RefreshView();
    }

    private void DayQuickTaskTitleBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            AddDayTask();
        }
    }

    private void AddDayTaskButton_Click(object sender, RoutedEventArgs e) => AddDayTask();

    private void AddDayTask()
    {
        var title = DayQuickTaskTitleBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(title)) return;

        var planned = new DateTimeOffset(_selectedDate.ToDateTime(new TimeOnly(9, 0)));
        App.CurrentApp.DataService.AddTask(title: title, plannedDate: planned);
        DayQuickTaskTitleBox.Text = string.Empty;
    }

    private void AssignExistingTaskButton_Click(object sender, RoutedEventArgs e)
    {
        if (UnscheduledTaskCombo.SelectedItem is not TaskItem task) return;
        task.PlannedDate = new DateTimeOffset(_selectedDate.ToDateTime(new TimeOnly(9, 0)));
        App.CurrentApp.DataService.UpdateTask(task);
    }
}
