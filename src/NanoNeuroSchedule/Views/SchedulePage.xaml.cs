using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;
using Windows.System;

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

    private void RefreshView()
    {
        var weekEnd = _weekStartDate.AddDays(6);
        int isoWeek = ISOWeek.GetWeekOfYear(_weekStartDate.ToDateTime(TimeOnly.MinValue));
        RangeTitleText.Text = $"{_weekStartDate:yyyy年M月} · 第 {isoWeek} 周（{_weekStartDate:M/d} – {weekEnd:M/d}）";

        BuildTimelineBlocks();
        BuildSelectedDayDetails();
    }

    private void BuildTimelineBlocks()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);
        TimelineBlocksGrid.Children.Clear();

        for (int i = 0; i < 7; i++)
        {
            var day = _weekStartDate.AddDays(i);
            var dayTasks = data.Store.Tasks
                .Where(t => t.IsAssignedToDate(day))
                .OrderBy(t => t.IsCompleted)
                .ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue)
                .ToList();

            int completed = dayTasks.Count(t => t.IsCompleted);
            int total = dayTasks.Count;
            double ratio = total == 0 ? 0.0 : (double)completed / total * 100.0;

            bool isSelected = day == _selectedDate;
            bool isToday = day == today;
            bool isWeekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

            var cardGrid = new Grid { RowSpacing = 8 };
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Row 0: Weekday + Completion Ring
            var topRow = new Grid();
            topRow.Children.Add(new TextBlock
            {
                Text = Ui.WeekdayCn(day.DayOfWeek),
                Style = Ui.S(isToday ? "MetaAccentTextStyle" : "MetaTextStyle"),
                VerticalAlignment = VerticalAlignment.Center
            });

            if (total > 0)
            {
                var ringStack = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                ringStack.Children.Add(new ProgressRing
                {
                    Width = 18,
                    Height = 18,
                    IsIndeterminate = false,
                    Minimum = 0,
                    Maximum = 100,
                    Value = ratio
                });
                ringStack.Children.Add(new TextBlock
                {
                    Text = $"{completed}/{total}",
                    Style = Ui.S("MetaTextStyle"),
                    VerticalAlignment = VerticalAlignment.Center
                });
                topRow.Children.Add(ringStack);
            }
            else
            {
                topRow.Children.Add(new TextBlock
                {
                    Text = "—",
                    Style = Ui.S("MetaTextStyle"),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            Grid.SetRow(topRow, 0);
            cardGrid.Children.Add(topRow);

            // Row 1: Day number (Today in Accent circle)
            FrameworkElement dayNumberEl;
            if (isToday)
            {
                dayNumberEl = new Border
                {
                    Style = Ui.S("TodayBadgeStyle"),
                    Child = new TextBlock
                    {
                        Text = day.Day.ToString(),
                        Style = Ui.S("TodayNumberTextStyle")
                    }
                };
            }
            else
            {
                dayNumberEl = new TextBlock
                {
                    Text = day.Day.ToString(),
                    Style = Ui.S("DayNumberTextStyle")
                };
            }
            Grid.SetRow(dayNumberEl, 1);
            cardGrid.Children.Add(dayNumberEl);

            // Row 2: Task preview (up to 3 direct check-offs)
            var taskStack = new StackPanel { Spacing = 5 };
            if (dayTasks.Count == 0)
            {
                taskStack.Children.Add(new TextBlock
                {
                    Text = "空闲",
                    Style = Ui.S("EmptyStateTextStyle"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    TextAlignment = TextAlignment.Left
                });
            }
            else
            {
                foreach (var task in dayTasks.Take(3))
                {
                    var capturedId = task.Id;
                    var cb = Ui.RoundCheck(task.IsCompleted, isChecked =>
                        data.ToggleTaskCompleted(capturedId, isChecked), small: true);
                    cb.Content = new TextBlock
                    {
                        Text = task.Title,
                        Style = Ui.S(task.IsCompleted ? "SmallTaskTitleDoneStyle" : "SmallTaskTitleStyle")
                    };
                    taskStack.Children.Add(cb);
                }

                if (dayTasks.Count > 3)
                {
                    taskStack.Children.Add(new TextBlock
                    {
                        Text = $"+{dayTasks.Count - 3} 项",
                        Style = Ui.S("MetaTextStyle"),
                        Margin = new Thickness(22, 0, 0, 0)
                    });
                }
            }
            Grid.SetRow(taskStack, 2);
            cardGrid.Children.Add(taskStack);

            string styleKey = isSelected
                ? "DayCardSelectedStyle"
                : (isWeekend ? "DayCardWeekendStyle" : "DayCardStyle");

            var border = new Border
            {
                Style = Ui.S(styleKey),
                Child = cardGrid
            };

            var capturedDay = day;
            border.Tapped += (_, e) =>
            {
                if (TaskRowFactory.IsInsideButtonBase(e.OriginalSource as DependencyObject, border)) return;
                _selectedDate = capturedDay;
                RefreshView();
            };

            Grid.SetColumn(border, i);
            TimelineBlocksGrid.Children.Add(border);
        }
    }

    private void BuildSelectedDayDetails()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var dayTasks = data.Store.Tasks
            .Where(t => t.IsAssignedToDate(_selectedDate))
            .OrderBy(t => t.IsCompleted)
            .ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue)
            .ToList();

        int completed = dayTasks.Count(t => t.IsCompleted);
        int total = dayTasks.Count;
        double ratio = total == 0 ? 0.0 : (double)completed / total * 100.0;

        SelectedDayHeaderText.Text = $"{_selectedDate:M月d日} {Ui.FullWeekdayCn(_selectedDate.DayOfWeek)}";

        int diff = _selectedDate.DayNumber - today.DayNumber;
        if (diff is -1 or 0 or 1)
        {
            SelectedDayBadgeText.Text = diff == 0 ? "今天" : (diff == 1 ? "明天" : "昨天");
            SelectedDayBadge.Visibility = Visibility.Visible;
        }
        else
        {
            SelectedDayBadge.Visibility = Visibility.Collapsed;
        }

        SelectedDayRatioText.Text = total == 0 ? "暂无任务" : $"完成 {ratio:F0}% ({completed}/{total})";
        SelectedDayProgressBar.Value = ratio;

        SelectedDayTasksPanel.Children.Clear();
        if (dayTasks.Count == 0)
        {
            SelectedDayTasksPanel.Children.Add(Ui.BuildEmptyState(
                "\uE8BF",
                "这一天还没有安排",
                "在上方快速添加或从已有任务安排"));
            return;
        }

        foreach (var task in dayTasks)
        {
            var row = TaskRowFactory.BuildRow(task, new TaskRowOptions
            {
                ShowFolderBadge = true,
                ShowStar = false,
                ShowUnassignAction = true,
                EnableContextMenu = true,
                OnUnassign = t =>
                {
                    t.PlannedDate = null;
                    data.UpdateTask(t);
                }
            });
            SelectedDayTasksPanel.Children.Add(row);
        }
    }

    private void AssignExistingFlyout_Opening(object? sender, object e)
    {
        AssignExistingFlyout.Items.Clear();
        var data = App.CurrentApp.DataService;
        var candidates = data.Store.Tasks
            .Where(t => !t.IsCompleted && !t.IsAssignedToDate(_selectedDate))
            .OrderBy(t => t.Deadline ?? DateTimeOffset.MaxValue)
            .ToList();

        if (candidates.Count == 0)
        {
            AssignExistingFlyout.Items.Add(new MenuFlyoutItem
            {
                Text = "没有可安排的待办任务",
                IsEnabled = false
            });
            return;
        }

        foreach (var task in candidates.Take(15))
        {
            var folder = data.GetFolderById(task.FolderId);
            var capturedTask = task;
            var item = new MenuFlyoutItem
            {
                Text = task.Title,
                Icon = new FontIcon
                {
                    FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
                    Glyph = "\uE8FD",
                    Foreground = new SolidColorBrush(Ui.FolderColor(folder)),
                    FontSize = 13
                }
            };
            item.Click += (_, _) =>
            {
                capturedTask.PlannedDate = new DateTimeOffset(_selectedDate.ToDateTime(new TimeOnly(9, 0)));
                data.UpdateTask(capturedTask);
            };
            AssignExistingFlyout.Items.Add(item);
        }

        if (candidates.Count > 15)
        {
            AssignExistingFlyout.Items.Add(new MenuFlyoutSeparator());
            AssignExistingFlyout.Items.Add(new MenuFlyoutItem
            {
                Text = $"还有 {candidates.Count - 15} 项，请在项目清单中设置",
                IsEnabled = false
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
            AddQuickTaskToSelectedDay();
        }
    }

    private void AddDayTaskButton_Click(object sender, RoutedEventArgs e) => AddQuickTaskToSelectedDay();

    private void AddQuickTaskToSelectedDay()
    {
        var title = DayQuickTaskTitleBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(title)) return;

        var planned = new DateTimeOffset(_selectedDate.ToDateTime(new TimeOnly(9, 0)));
        App.CurrentApp.DataService.AddTask(title: title, plannedDate: planned);
        DayQuickTaskTitleBox.Text = string.Empty;
    }
}
