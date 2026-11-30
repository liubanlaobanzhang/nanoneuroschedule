using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NanoNeuroSchedule.Models;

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
        RangeTitleText.Text = $"当前时间轴区间：{_weekStartDate:yyyy-MM-dd} 至 {weekEnd:yyyy-MM-dd}（点击任意圆角日期块切换详情，或直接勾选核销）";

        BuildTimelineBlocks();
        BuildSelectedDayDetails();
    }

    private void BuildTimelineBlocks()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);
        TimelineBlocksPanel.Children.Clear();

        for (int i = 0; i < 7; i++)
        {
            var day = _weekStartDate.AddDays(i);
            var dayTasks = data.Store.Tasks.Where(t => t.IsAssignedToDate(day)).ToList();
            var completed = dayTasks.Count(t => t.IsCompleted);
            var total = dayTasks.Count;
            var ratio = total == 0 ? 0.0 : (double)completed / total * 100.0;

            bool isSelected = day == _selectedDate;
            bool isToday = day == today;

            var cardStack = new StackPanel { Spacing = 6 };

            // Date Header Button (clicking selects this day)
            var headerText = isToday
                ? $"{GetChineseWeekday(day.DayOfWeek)} · {day:MM/dd} (今天)"
                : $"{GetChineseWeekday(day.DayOfWeek)} · {day:MM/dd}";
            var selectDayBtn = new Button
            {
                Content = headerText,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left
            };
            var capturedDay = day;
            selectDayBtn.Click += (_, _) =>
            {
                _selectedDate = capturedDay;
                RefreshView();
            };
            cardStack.Children.Add(selectDayBtn);

            // Completion Ratio + ProgressBar
            cardStack.Children.Add(new TextBlock
            {
                Text = total == 0 ? "完成率：暂无任务" : $"完成率：{completed}/{total} ({ratio:F0}%)",
                FontSize = 12,
                Opacity = 0.85
            });
            cardStack.Children.Add(new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = ratio
            });

            // Assigned tasks right inside the date block (supports direct check-off!)
            if (dayTasks.Count == 0)
            {
                cardStack.Children.Add(new TextBlock
                {
                    Text = "（无分配任务）",
                    FontSize = 12,
                    Opacity = 0.55
                });
            }
            else
            {
                foreach (var task in dayTasks.Take(4))
                {
                    var cb = new CheckBox
                    {
                        IsChecked = task.IsCompleted,
                        Content = task.Title,
                        MinWidth = 0
                    };
                    var capturedTaskId = task.Id;
                    cb.Click += (_, _) => data.ToggleTaskCompleted(capturedTaskId, cb.IsChecked == true);
                    cardStack.Children.Add(cb);
                }

                if (dayTasks.Count > 4)
                {
                    cardStack.Children.Add(new TextBlock
                    {
                        Text = $"还有 {dayTasks.Count - 4} 项...",
                        FontSize = 11,
                        Opacity = 0.65
                    });
                }
            }

            // Rounded Date Block
            var border = new Border
            {
                Width = 195,
                MinHeight = 200,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(isSelected ? 2 : 1),
                BorderBrush = isSelected
                    ? new SolidColorBrush(Colors.DodgerBlue)
                    : (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                Padding = new Thickness(10),
                Child = cardStack
            };

            TimelineBlocksPanel.Children.Add(border);
        }
    }

    private void BuildSelectedDayDetails()
    {
        var data = App.CurrentApp.DataService;
        var dayTasks = data.Store.Tasks.Where(t => t.IsAssignedToDate(_selectedDate)).ToList();
        var completed = dayTasks.Count(t => t.IsCompleted);
        var total = dayTasks.Count;
        var ratio = total == 0 ? 0.0 : (double)completed / total * 100.0;

        SelectedDayHeaderText.Text = $"{_selectedDate:yyyy-MM-dd} ({GetChineseWeekday(_selectedDate.DayOfWeek)}) 的任务清单";
        SelectedDayRatioText.Text = total == 0
            ? "当天暂无分配任务"
            : $"已完成 {completed} / {total} 项（完成比例 {ratio:F0}%）";
        SelectedDayProgressBar.Value = ratio;

        // Unscheduled tasks dropdown
        UnscheduledTaskCombo.ItemsSource = data.Store.Tasks
            .Where(t => !t.IsCompleted && !t.IsAssignedToDate(_selectedDate))
            .ToList();

        SelectedDayTasksPanel.Children.Clear();
        if (dayTasks.Count == 0)
        {
            SelectedDayTasksPanel.Children.Add(new TextBlock
            {
                Text = "当天没有分配任务，可在上方直接新建或从已有任务分配。",
                Opacity = 0.7
            });
            return;
        }

        foreach (var task in dayTasks.OrderBy(t => t.IsCompleted).ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue))
        {
            var cb = new CheckBox
            {
                IsChecked = task.IsCompleted,
                Content = task.Title
            };
            cb.Click += (_, _) => data.ToggleTaskCompleted(task.Id, cb.IsChecked == true);

            var folderName = data.GetFolderName(task.FolderId);
            var ddlText = task.Deadline.HasValue ? $"DDL: {task.Deadline.Value.ToLocalTime():yyyy-MM-dd HH:mm}" : "无 DDL";
            var sub = new TextBlock
            {
                Text = $"文件夹: {folderName}  |  {ddlText}",
                FontSize = 12,
                Opacity = 0.7
            };

            var left = new StackPanel { Spacing = 2 };
            left.Children.Add(cb);
            left.Children.Add(sub);

            var focusBtn = new Button { Content = "专注" };
            focusBtn.Click += (_, _) => App.CurrentApp.MainWindow?.NavigateToFocusWithTask(task.Id);

            var unassignBtn = new Button { Content = "移出当天" };
            unassignBtn.Click += (_, _) =>
            {
                task.PlannedDate = null;
                data.UpdateTask(task);
            };

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center
            };
            actions.Children.Add(focusBtn);
            if (task.PlannedDate.HasValue)
            {
                actions.Children.Add(unassignBtn);
            }

            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(left, 0);
            Grid.SetColumn(actions, 1);
            grid.Children.Add(left);
            grid.Children.Add(actions);

            SelectedDayTasksPanel.Children.Add(new Border
            {
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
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

    private void AddDayTaskButton_Click(object sender, RoutedEventArgs e)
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
