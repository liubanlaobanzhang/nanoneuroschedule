using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace NanoNeuroSchedule.Views;

public sealed partial class SchedulePage : Page
{
    private DateOnly _weekStartDate;
    private DateOnly? _highlightedDate;
    private bool _showBacklog = true;

    public SchedulePage()
    {
        InitializeComponent();
        _weekStartDate = GetMonday(DateOnly.FromDateTime(DateTime.Now));

        Loaded += (_, _) =>
        {
            App.CurrentApp.DataService.DataChanged += OnDataChanged;
            if (App.CurrentApp.MainWindow is not null)
            {
                App.CurrentApp.MainWindow.ActiveDetailTaskChanged += OnActiveDetailTaskChanged;
            }
            RefreshView();
        };
        Unloaded += (_, _) =>
        {
            App.CurrentApp.DataService.DataChanged -= OnDataChanged;
            if (App.CurrentApp.MainWindow is not null)
            {
                App.CurrentApp.MainWindow.ActiveDetailTaskChanged -= OnActiveDetailTaskChanged;
            }
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is DateOnly targetDate)
        {
            _highlightedDate = targetDate;
            _weekStartDate = GetMonday(targetDate);
        }
    }

    private void OnDataChanged(object? sender, EventArgs e) => RefreshView();

    private void OnActiveDetailTaskChanged(object? sender, Guid? e) => RefreshView();

    private static DateOnly GetMonday(DateOnly date)
    {
        int diff = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-diff);
    }

    private void RefreshView()
    {
        var weekEnd = _weekStartDate.AddDays(6);
        RangeTitleText.Text = _weekStartDate.Year == weekEnd.Year
            ? $"{_weekStartDate:M月d日} – {weekEnd:M月d日}"
            : $"{_weekStartDate:yyyy/M/d} – {weekEnd:yyyy/M/d}";

        BacklogColumn.Width = _showBacklog ? new GridLength(228) : new GridLength(0);
        BacklogRailBorder.Visibility = _showBacklog ? Visibility.Visible : Visibility.Collapsed;

        BuildBacklogRail();
        BuildWeekBoard();
    }

    private void BuildBacklogRail()
    {
        var data = App.CurrentApp.DataService;
        var backlog = data.Store.Tasks
            .Where(t => !t.IsCompleted && !t.PlannedDate.HasValue)
            .OrderByDescending(t => t.IsImportant)
            .ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue)
            .ThenByDescending(t => t.CreatedAt)
            .ToList();

        BacklogCountText.Text = backlog.Count.ToString();
        BacklogToggleCountText.Text = backlog.Count > 0 ? backlog.Count.ToString() : string.Empty;

        BacklogTasksPanel.Children.Clear();
        if (backlog.Count == 0)
        {
            BacklogTasksPanel.Children.Add(new TextBlock
            {
                Text = "无待排期",
                Style = Ui.S("EmptyStateTextStyle"),
                Margin = new Thickness(0, 24, 0, 24)
            });
            return;
        }

        foreach (var task in backlog)
        {
            BacklogTasksPanel.Children.Add(BuildScheduleCard(task, isBacklog: true));
        }
    }

    private void BuildWeekBoard()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);
        WeekBoardGrid.Children.Clear();

        for (int i = 0; i < 7; i++)
        {
            var day = _weekStartDate.AddDays(i);
            var dayTasks = data.Store.Tasks
                .Where(t => t.PlannedDate.HasValue
                    ? DateOnly.FromDateTime(t.PlannedDate.Value.ToLocalTime().DateTime) == day
                    : (t.Deadline.HasValue && DateOnly.FromDateTime(t.Deadline.Value.ToLocalTime().DateTime) == day))
                .OrderBy(t => t.IsCompleted)
                .ThenByDescending(t => t.IsImportant)
                .ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue)
                .ToList();

            int completed = dayTasks.Count(t => t.IsCompleted);
            int total = dayTasks.Count;
            double ratio = total == 0 ? 0.0 : (double)completed / total * 100.0;

            bool isToday = day == today;
            bool isWeekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            bool isHighlighted = _highlightedDate == day;

            var colGrid = new Grid { RowSpacing = 8 };
            colGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            colGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            colGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            colGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Row 0: Weekday + Progress Ring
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
                    Spacing = 4,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                ringStack.Children.Add(new ProgressRing
                {
                    Width = 16,
                    Height = 16,
                    IsIndeterminate = false,
                    Minimum = 0,
                    Maximum = 100,
                    Value = ratio
                });
                ringStack.Children.Add(new TextBlock
                {
                    Text = $"{completed}/{total}",
                    Style = Ui.S("MetaTextStyle"),
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center
                });
                topRow.Children.Add(ringStack);
            }
            Grid.SetRow(topRow, 0);
            colGrid.Children.Add(topRow);

            // Row 1: Day number
            FrameworkElement dayNumberEl = isToday
                ? new Border
                {
                    Style = Ui.S("TodayBadgeStyle"),
                    Child = new TextBlock
                    {
                        Text = day.Day.ToString(),
                        Style = Ui.S("TodayNumberTextStyle")
                    }
                }
                : new TextBlock
                {
                    Text = day.Day.ToString(),
                    Style = Ui.S("DayNumberTextStyle")
                };
            Grid.SetRow(dayNumberEl, 1);
            colGrid.Children.Add(dayNumberEl);

            // Row 2: Full scrollable task cards for this day
            var taskStack = new StackPanel { Spacing = 6, Padding = new Thickness(0, 0, 2, 4) };
            foreach (var task in dayTasks)
            {
                taskStack.Children.Add(BuildScheduleCard(task, isBacklog: false));
            }
            var scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = taskStack
            };
            Grid.SetRow(scroller, 2);
            colGrid.Children.Add(scroller);

            // Row 3: Inline quick-add to this specific day
            var capturedDay = day;
            var quickAddPanel = new StackPanel { Spacing = 4 };
            quickAddPanel.Children.Add(new Border { Style = Ui.S("DividerStyle") });
            var quickBox = new TextBox
            {
                Style = Ui.S("BorderlessTextBoxStyle"),
                FontSize = 12,
                PlaceholderText = "+ 添加",
                Padding = new Thickness(2, 4, 2, 4)
            };
            quickBox.KeyDown += (_, args) =>
            {
                if (args.Key == VirtualKey.Enter)
                {
                    var text = quickBox.Text?.Trim();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        quickBox.Text = string.Empty;
                        var planned = new DateTimeOffset(capturedDay.ToDateTime(new TimeOnly(9, 0)));
                        App.CurrentApp.DataService.AddTask(title: text, plannedDate: planned);
                    }
                }
            };
            quickAddPanel.Children.Add(quickBox);
            Grid.SetRow(quickAddPanel, 3);
            colGrid.Children.Add(quickAddPanel);

            string normalStyle = isHighlighted
                ? "DayCardSelectedStyle"
                : (isWeekend ? "DayCardWeekendStyle" : "DayCardStyle");

            var border = new Border
            {
                Style = Ui.S(normalStyle),
                Padding = isHighlighted ? new Thickness(9) : new Thickness(10),
                AllowDrop = true,
                Child = colGrid
            };

            border.DragOver += (_, e) =>
            {
                e.AcceptedOperation = DataPackageOperation.Move;
                border.Style = Ui.S("DayCardSelectedStyle");
                border.Padding = new Thickness(9);
            };
            border.DragLeave += (_, _) =>
            {
                border.Style = Ui.S(normalStyle);
                border.Padding = isHighlighted ? new Thickness(9) : new Thickness(10);
            };
            border.Drop += async (_, e) =>
            {
                border.Style = Ui.S(normalStyle);
                border.Padding = isHighlighted ? new Thickness(9) : new Thickness(10);
                if (!e.DataView.Contains(StandardDataFormats.Text)) return;
                var raw = await e.DataView.GetTextAsync();
                if (!Guid.TryParse(raw, out var taskId)) return;
                var task = App.CurrentApp.DataService.GetTaskById(taskId);
                if (task is null) return;
                task.PlannedDate = new DateTimeOffset(capturedDay.ToDateTime(new TimeOnly(9, 0)));
                App.CurrentApp.DataService.UpdateTask(task);
            };

            Grid.SetColumn(border, i);
            WeekBoardGrid.Children.Add(border);
        }
    }

    private Border BuildScheduleCard(TaskItem task, bool isBacklog)
    {
        var data = App.CurrentApp.DataService;
        var folder = data.GetFolderById(task.FolderId);
        bool isSelected = App.CurrentApp.MainWindow?.ActiveDetailTaskId == task.Id;

        var cardGrid = new Grid { ColumnSpacing = 7 };
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var cb = Ui.RoundCheck(task.IsCompleted, completed =>
            data.ToggleTaskCompleted(task.Id, completed), small: true);
        cb.VerticalAlignment = VerticalAlignment.Top;
        cb.Margin = new Thickness(0, 1, 0, 0);

        var titleText = new TextBlock
        {
            Text = task.Title,
            Style = Ui.S(task.IsCompleted ? "SmallTaskTitleDoneStyle" : "SmallTaskTitleStyle"),
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2
        };

        var metaRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(0, 3, 0, 0)
        };
        metaRow.Children.Add(Ui.Dot(Ui.FolderColor(folder), 6));

        if (!isBacklog && !task.PlannedDate.HasValue && task.Deadline.HasValue)
        {
            // Shown on day column due to Deadline only
            metaRow.Children.Add(Ui.Icon("\uE7C1", "IconWarningStyle", 10));
        }

        if (task.Deadline.HasValue)
        {
            var urgency = Ui.DeadlineUrgency(task);
            string ddlStyle = urgency switch
            {
                "overdue" => "MetaDangerTextStyle",
                "soon" => "MetaWarningTextStyle",
                _ => "MetaTextStyle"
            };
            metaRow.Children.Add(new TextBlock
            {
                Text = $"{task.Deadline.Value.ToLocalTime():M/d HH:mm}",
                Style = Ui.S(ddlStyle),
                FontSize = 11
            });
        }

        if (task.IsImportant)
        {
            metaRow.Children.Add(Ui.Icon("\uE735", "IconStarStyle", 10));
        }

        var contentStack = new StackPanel();
        contentStack.Children.Add(titleText);
        contentStack.Children.Add(metaRow);

        Grid.SetColumn(cb, 0);
        Grid.SetColumn(contentStack, 1);
        cardGrid.Children.Add(cb);
        cardGrid.Children.Add(contentStack);

        var card = new Border
        {
            Style = Ui.S(isSelected ? "ScheduleTaskCardSelectedStyle" : "ScheduleTaskCardStyle"),
            CanDrag = true,
            Child = cardGrid,
            ContextFlyout = BuildCardContextMenu(task)
        };

        var capturedId = task.Id;
        card.DragStarting += (_, e) =>
        {
            e.Data.SetText(capturedId.ToString());
            e.Data.RequestedOperation = DataPackageOperation.Move;
        };

        card.Tapped += (_, e) =>
        {
            if (TaskRowFactory.IsInsideButtonBase(e.OriginalSource as DependencyObject, card)) return;
            App.CurrentApp.MainWindow?.OpenTaskDetail(capturedId);
        };

        return card;
    }

    private MenuFlyout BuildCardContextMenu(TaskItem task)
    {
        var data = App.CurrentApp.DataService;
        var flyout = new MenuFlyout();

        var detailItem = new MenuFlyoutItem { Text = "查看详情", Icon = Ui.Icon("\uE8AC") };
        detailItem.Click += (_, _) => App.CurrentApp.MainWindow?.OpenTaskDetail(task.Id);
        flyout.Items.Add(detailItem);

        var focusItem = new MenuFlyoutItem { Text = "开始专注", Icon = Ui.Icon("\uE916") };
        focusItem.Click += (_, _) => App.CurrentApp.MainWindow?.NavigateToFocusWithTask(task.Id);
        flyout.Items.Add(focusItem);

        var moveSub = new MenuFlyoutSubItem { Text = "安排到", Icon = Ui.Icon("\uE8BF") };
        for (int i = 0; i < 7; i++)
        {
            var day = _weekStartDate.AddDays(i);
            var capturedDay = day;
            var dayItem = new MenuFlyoutItem { Text = $"{Ui.WeekdayCn(day.DayOfWeek)} ({day:M/d})" };
            dayItem.Click += (_, _) =>
            {
                task.PlannedDate = new DateTimeOffset(capturedDay.ToDateTime(new TimeOnly(9, 0)));
                data.UpdateTask(task);
            };
            moveSub.Items.Add(dayItem);
        }
        flyout.Items.Add(moveSub);

        if (task.PlannedDate.HasValue)
        {
            var unscheduleItem = new MenuFlyoutItem { Text = "移回待排期", Icon = Ui.Icon("\uE711") };
            unscheduleItem.Click += (_, _) =>
            {
                task.PlannedDate = null;
                data.UpdateTask(task);
            };
            flyout.Items.Add(unscheduleItem);
        }

        flyout.Items.Add(new MenuFlyoutSeparator());

        var deleteItem = new MenuFlyoutItem { Text = "删除", Icon = Ui.Icon("\uE74D", "IconDangerStyle") };
        deleteItem.Click += (_, _) => data.DeleteTask(task.Id);
        flyout.Items.Add(deleteItem);

        return flyout;
    }

    private void BacklogToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _showBacklog = BacklogToggleButton.IsChecked == true;
        RefreshView();
    }

    private void BacklogRailBorder_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Move;
        BacklogRailBorder.Style = Ui.S("DayCardSelectedStyle");
        BacklogRailBorder.Padding = new Thickness(9);
    }

    private void BacklogRailBorder_DragLeave(object sender, DragEventArgs e)
    {
        BacklogRailBorder.Style = Ui.S("DayCardStyle");
        BacklogRailBorder.Padding = new Thickness(10);
    }

    private async void BacklogRailBorder_Drop(object sender, DragEventArgs e)
    {
        BacklogRailBorder.Style = Ui.S("DayCardStyle");
        BacklogRailBorder.Padding = new Thickness(10);
        if (!e.DataView.Contains(StandardDataFormats.Text)) return;
        var raw = await e.DataView.GetTextAsync();
        if (!Guid.TryParse(raw, out var taskId)) return;
        var task = App.CurrentApp.DataService.GetTaskById(taskId);
        if (task is null) return;
        task.PlannedDate = null;
        App.CurrentApp.DataService.UpdateTask(task);
    }

    private void BacklogQuickAddBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        var title = BacklogQuickAddBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(title)) return;
        BacklogQuickAddBox.Text = string.Empty;
        App.CurrentApp.DataService.AddTask(title: title, plannedDate: null);
    }

    private void PrevWeekButton_Click(object sender, RoutedEventArgs e)
    {
        _weekStartDate = _weekStartDate.AddDays(-7);
        _highlightedDate = null;
        RefreshView();
    }

    private void TodayButton_Click(object sender, RoutedEventArgs e)
    {
        _weekStartDate = GetMonday(DateOnly.FromDateTime(DateTime.Now));
        _highlightedDate = null;
        RefreshView();
    }

    private void NextWeekButton_Click(object sender, RoutedEventArgs e)
    {
        _weekStartDate = _weekStartDate.AddDays(7);
        _highlightedDate = null;
        RefreshView();
    }
}
