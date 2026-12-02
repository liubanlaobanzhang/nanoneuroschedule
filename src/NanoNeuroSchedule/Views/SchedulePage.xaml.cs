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
    private DateOnly _selectedDate = DateOnly.FromDateTime(DateTime.Now);
    private DateOnly _weekStartDate;
    private bool _isWeekMode;
    private bool _showBacklog = true;
    private Guid? _dayQuickFolderId;
    private Guid? _backlogQuickFolderId;
    private readonly Ui.DoubleBackspaceDetacher _dayQuickBackspaceDetacher = new();
    private readonly Ui.DoubleBackspaceDetacher _backlogQuickBackspaceDetacher = new();

    public SchedulePage()
    {
        InitializeComponent();
        _weekStartDate = GetMonday(_selectedDate);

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
            _selectedDate = targetDate;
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

    private List<TaskItem> GetTasksForDay(DateOnly day)
    {
        return App.CurrentApp.DataService.Store.Tasks
            .Where(t => t.IsAssignedToDate(day))
            .OrderBy(t => t.IsCompleted)
            .ThenByDescending(t => t.IsImportant)
            .ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue)
            .ToList();
    }

    private void RefreshView()
    {
        var weekEnd = _weekStartDate.AddDays(6);
        RangeTitleText.Text = _weekStartDate.Year == weekEnd.Year
            ? $"{_weekStartDate:M月d日} – {weekEnd:M月d日}"
            : $"{_weekStartDate:yyyy/M/d} – {weekEnd:yyyy/M/d}";

        ModeDayButton.Style = Ui.S(!_isWeekMode ? "ChipAccentButtonStyle" : "ChipButtonStyle");
        ModeWeekButton.Style = Ui.S(_isWeekMode ? "ChipAccentButtonStyle" : "ChipButtonStyle");

        BacklogColumn.Width = _showBacklog ? new GridLength(280) : new GridLength(0);
        BacklogRailBorder.Visibility = _showBacklog ? Visibility.Visible : Visibility.Collapsed;

        BuildWeekStrip();
        BuildAgendaPane();
        BuildBacklogRail();
    }

    private void BuildWeekStrip()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);
        WeekStripGrid.Children.Clear();

        for (int i = 0; i < 7; i++)
        {
            var day = _weekStartDate.AddDays(i);
            var dayTasks = GetTasksForDay(day);
            int completed = dayTasks.Count(t => t.IsCompleted);
            int total = dayTasks.Count;
            double ratio = total == 0 ? 0.0 : (double)completed / total * 100.0;

            bool isSelected = day == _selectedDate;
            bool isToday = day == today;
            bool isPast = day < today;
            bool isWeekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

            var tileGrid = new Grid { RowSpacing = 6 };
            if (isPast)
            {
                tileGrid.Opacity = isSelected ? 0.90 : 0.65;
            }
            tileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Row 0: Weekday + Completion ring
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
                    Width = 15,
                    Height = 15,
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
            tileGrid.Children.Add(topRow);

            // Row 1: Big day number
            FrameworkElement dayNum = isToday
                ? new Border
                {
                    Style = Ui.S("TodayBadgeStyle"),
                    Width = 28,
                    Height = 28,
                    CornerRadius = new CornerRadius(14),
                    Child = new TextBlock
                    {
                        Text = day.Day.ToString(),
                        Style = Ui.S("TodayNumberTextStyle"),
                        FontSize = 15
                    }
                }
                : new TextBlock
                {
                    Text = day.Day.ToString(),
                    Style = Ui.S(isPast ? "DayNumberPastTextStyle" : "DayNumberTextStyle"),
                    FontSize = 22
                };
            Grid.SetRow(dayNum, 1);
            tileGrid.Children.Add(dayNum);

            // Row 2: Colored task dots (never truncated text)
            var dotsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                MinHeight = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            foreach (var t in dayTasks.Take(6))
            {
                var folder = data.GetFolderById(t.FolderId);
                var dot = Ui.Dot(Ui.FolderColor(folder), 7);
                dot.Opacity = t.IsCompleted ? 0.35 : 1.0;
                ToolTipService.SetToolTip(dot, t.Title);
                dotsPanel.Children.Add(dot);
            }
            if (dayTasks.Count > 6)
            {
                dotsPanel.Children.Add(new TextBlock
                {
                    Text = $"+{dayTasks.Count - 6}",
                    Style = Ui.S("MetaTextStyle"),
                    FontSize = 10
                });
            }
            Grid.SetRow(dotsPanel, 2);
            tileGrid.Children.Add(dotsPanel);

            string normalStyle = isSelected
                ? "DayCardSelectedStyle"
                : (isPast ? "DayCardPastStyle" : (isWeekend ? "DayCardWeekendStyle" : "DayCardStyle"));

            var tile = new Border
            {
                Style = Ui.S(normalStyle),
                AllowDrop = true,
                Child = tileGrid
            };

            var capturedDay = day;
            tile.Tapped += (_, _) =>
            {
                _selectedDate = capturedDay;
                RefreshView();
            };

            tile.DragOver += (_, e) =>
            {
                e.AcceptedOperation = DataPackageOperation.Move;
                tile.Style = Ui.S("DayCardSelectedStyle");
            };
            tile.DragLeave += (_, _) => tile.Style = Ui.S(normalStyle);
            tile.Drop += async (_, e) =>
            {
                tile.Style = Ui.S(normalStyle);
                if (!e.DataView.Contains(StandardDataFormats.Text)) return;
                var raw = await e.DataView.GetTextAsync();
                if (!Guid.TryParse(raw, out var taskId)) return;
                var task = data.GetTaskById(taskId);
                if (task is null) return;
                task.PlannedDate = new DateTimeOffset(capturedDay.ToDateTime(new TimeOnly(9, 0)));
                data.UpdateTask(task);
            };

            Grid.SetColumn(tile, i);
            WeekStripGrid.Children.Add(tile);
        }
    }

    private void BuildAgendaPane()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);
        AgendaTasksPanel.Children.Clear();

        if (!_isWeekMode)
        {
            DayAgendaHeader.Visibility = Visibility.Visible;
            DayQuickAddBar.Visibility = Visibility.Visible;
            DayQuickTaskTitleBox.PlaceholderText = $"添加到 {_selectedDate:M月d日}";

            var dayTasks = GetTasksForDay(_selectedDate);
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

            SelectedDayRatioText.Text = total == 0 ? string.Empty : $"{completed}/{total}";
            SelectedDayProgressBar.Value = ratio;

            if (dayTasks.Count == 0)
            {
                AgendaTasksPanel.Children.Add(Ui.BuildEmptyState("\uE8BF", "暂无安排"));
                return;
            }

            foreach (var task in dayTasks)
            {
                AgendaTasksPanel.Children.Add(BuildDraggableAgendaRow(task));
            }
            return;
        }

        // Week mode: spacious vertical list grouped by day
        DayAgendaHeader.Visibility = Visibility.Collapsed;
        DayQuickAddBar.Visibility = Visibility.Collapsed;

        for (int i = 0; i < 7; i++)
        {
            var day = _weekStartDate.AddDays(i);
            var dayTasks = GetTasksForDay(day);
            bool isToday = day == today;
            bool isSelected = day == _selectedDate;

            var sectionHeader = new Grid
            {
                Padding = new Thickness(6, i == 0 ? 0 : 10, 6, 4),
                AllowDrop = true
            };

            var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = $"{Ui.WeekdayCn(day.DayOfWeek)} {day:M/d}",
                Style = Ui.S(isToday || isSelected ? "MetaAccentTextStyle" : "MetaTextStyle"),
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            });
            if (isToday)
            {
                left.Children.Add(new Border
                {
                    Style = Ui.S("TodayPillStyle"),
                    Padding = new Thickness(6, 1, 6, 1),
                    Child = new TextBlock { Text = "今天", Style = Ui.S("BarTextStyle"), FontSize = 10 }
                });
            }
            if (dayTasks.Count > 0)
            {
                int done = dayTasks.Count(t => t.IsCompleted);
                left.Children.Add(new TextBlock
                {
                    Text = $"{done}/{dayTasks.Count}",
                    Style = Ui.S("CountTextStyle")
                });
            }

            var capturedDay = day;
            var quickBtn = Ui.IconButton("\uE710", "添加", () =>
            {
                _selectedDate = capturedDay;
                _isWeekMode = false;
                RefreshView();
                DayQuickTaskTitleBox.Focus(FocusState.Programmatic);
            }, "IconSecondaryStyle", 12);
            quickBtn.HorizontalAlignment = HorizontalAlignment.Right;

            sectionHeader.Children.Add(left);
            sectionHeader.Children.Add(quickBtn);

            sectionHeader.DragOver += (_, e) => e.AcceptedOperation = DataPackageOperation.Move;
            sectionHeader.Drop += async (_, e) =>
            {
                if (!e.DataView.Contains(StandardDataFormats.Text)) return;
                var raw = await e.DataView.GetTextAsync();
                if (!Guid.TryParse(raw, out var taskId)) return;
                var task = data.GetTaskById(taskId);
                if (task is null) return;
                task.PlannedDate = new DateTimeOffset(capturedDay.ToDateTime(new TimeOnly(9, 0)));
                data.UpdateTask(task);
            };

            AgendaTasksPanel.Children.Add(sectionHeader);

            if (dayTasks.Count == 0)
            {
                AgendaTasksPanel.Children.Add(new Border
                {
                    Style = Ui.S("DividerStyle"),
                    Margin = new Thickness(6, 2, 6, 4)
                });
            }
            else
            {
                foreach (var task in dayTasks)
                {
                    AgendaTasksPanel.Children.Add(BuildDraggableAgendaRow(task));
                }
            }
        }
    }

    private Border BuildDraggableAgendaRow(TaskItem task)
    {
        var data = App.CurrentApp.DataService;
        var row = TaskRowFactory.BuildRow(task, new TaskRowOptions
        {
            IsSelected = App.CurrentApp.MainWindow?.ActiveDetailTaskId == task.Id,
            ShowFolderBadge = true,
            ShowStar = true,
            ShowUnassignAction = true,
            ShowNotesIndicator = true,
            EnableContextMenu = true,
            OnRowClicked = t => App.CurrentApp.MainWindow?.OpenTaskDetail(t.Id),
            OnUnassign = t =>
            {
                t.PlannedDate = null;
                data.UpdateTask(t);
            }
        });

        row.CanDrag = true;
        var capturedId = task.Id;
        row.DragStarting += (_, e) =>
        {
            e.Data.SetText(capturedId.ToString());
            e.Data.RequestedOperation = DataPackageOperation.Move;
        };
        return row;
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
            BacklogTasksPanel.Children.Add(BuildBacklogCard(task));
        }
    }

    private Border BuildBacklogCard(TaskItem task)
    {
        var data = App.CurrentApp.DataService;
        var folder = data.GetFolderById(task.FolderId);
        bool isSelected = App.CurrentApp.MainWindow?.ActiveDetailTaskId == task.Id;

        var titleText = new TextBlock
        {
            Text = task.Title,
            Style = Ui.S(task.IsCompleted ? "SmallTaskTitleDoneStyle" : "SmallTaskTitleStyle"),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2
        };

        Border? card = null;
        CheckBox checkBox = null!;
        checkBox = Ui.RoundCheck(task.IsCompleted, completed =>
            TaskCompletionAnimator.HandleToggle(
                task.Id,
                completed,
                checkBox,
                titleText,
                "SmallTaskTitleStyle",
                "SmallTaskTitleDoneStyle",
                card), small: true);
        checkBox.VerticalAlignment = VerticalAlignment.Top;
        checkBox.Margin = new Thickness(0, 2, 0, 0);

        var metaRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(0, 4, 0, 0)
        };
        if (folder is not null)
        {
            metaRow.Children.Add(Ui.Dot(Ui.FolderColor(folder), 7));
            metaRow.Children.Add(new TextBlock
            {
                Text = folder.Name,
                Style = Ui.S("MetaTextStyle"),
                FontSize = 11
            });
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
                Text = Ui.RelativeDateText(task.Deadline.Value),
                Style = Ui.S(ddlStyle),
                FontSize = 11
            });
        }

        var contentStack = new StackPanel();
        contentStack.Children.Add(titleText);
        if (metaRow.Children.Count > 0)
        {
            contentStack.Children.Add(metaRow);
        }

        var capturedTask = task;
        var quickAssignBtn = Ui.IconButton("\uE76B", $"安排到 {_selectedDate:M/d}", () =>
        {
            capturedTask.PlannedDate = new DateTimeOffset(_selectedDate.ToDateTime(new TimeOnly(9, 0)));
            data.UpdateTask(capturedTask);
        }, "IconAccentStyle", 12);
        quickAssignBtn.Opacity = 0;
        quickAssignBtn.IsHitTestVisible = false;

        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(checkBox, 0);
        Grid.SetColumn(contentStack, 1);
        Grid.SetColumn(quickAssignBtn, 2);
        grid.Children.Add(checkBox);
        grid.Children.Add(contentStack);
        grid.Children.Add(quickAssignBtn);

        card = new Border
        {
            Style = Ui.S(isSelected ? "ScheduleTaskCardSelectedStyle" : "ScheduleTaskCardStyle"),
            CanDrag = true,
            Child = grid,
            ContextFlyout = BuildBacklogContextMenu(task)
        };

        card.PointerEntered += (_, _) =>
        {
            quickAssignBtn.Opacity = 1;
            quickAssignBtn.IsHitTestVisible = true;
        };
        card.PointerExited += (_, _) =>
        {
            quickAssignBtn.Opacity = 0;
            quickAssignBtn.IsHitTestVisible = false;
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

    private MenuFlyout BuildBacklogContextMenu(TaskItem task)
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

        flyout.Items.Add(new MenuFlyoutSeparator());

        var deleteItem = new MenuFlyoutItem { Text = "删除", Icon = Ui.Icon("\uE74D", "IconDangerStyle") };
        deleteItem.Click += async (_, _) =>
        {
            if (!await Ui.ConfirmDeleteTaskAsync(XamlRoot, task)) return;
            data.DeleteTask(task.Id);
        };
        flyout.Items.Add(deleteItem);

        return flyout;
    }

    private void ModeDayButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isWeekMode) return;
        _isWeekMode = false;
        RefreshView();
    }

    private void ModeWeekButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isWeekMode) return;
        _isWeekMode = true;
        RefreshView();
    }

    private void BacklogToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _showBacklog = BacklogToggleButton.IsChecked == true;
        RefreshView();
    }

    private void AgendaCardBorder_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Move;
    }

    private void AgendaCardBorder_DragLeave(object sender, DragEventArgs e)
    {
    }

    private async void AgendaCardBorder_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.Text)) return;
        var raw = await e.DataView.GetTextAsync();
        if (!Guid.TryParse(raw, out var taskId)) return;
        var task = App.CurrentApp.DataService.GetTaskById(taskId);
        if (task is null) return;
        task.PlannedDate = new DateTimeOffset(_selectedDate.ToDateTime(new TimeOnly(9, 0)));
        App.CurrentApp.DataService.UpdateTask(task);
    }

    private void BacklogRailBorder_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Move;
        BacklogRailBorder.BorderBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
    }

    private void BacklogRailBorder_DragLeave(object sender, DragEventArgs e)
    {
        BacklogRailBorder.ClearValue(Border.BorderBrushProperty);
    }

    private async void BacklogRailBorder_Drop(object sender, DragEventArgs e)
    {
        BacklogRailBorder.ClearValue(Border.BorderBrushProperty);
        if (!e.DataView.Contains(StandardDataFormats.Text)) return;
        var raw = await e.DataView.GetTextAsync();
        if (!Guid.TryParse(raw, out var taskId)) return;
        var task = App.CurrentApp.DataService.GetTaskById(taskId);
        if (task is null) return;
        task.PlannedDate = null;
        App.CurrentApp.DataService.UpdateTask(task);
    }

    private static void UpdateQuickFolderUi(
        string? rawText,
        Guid? selectedFolderId,
        Button chipButton,
        Border dot,
        TextBlock label)
    {
        if (Ui.TryMatchFolderPrefix(rawText, out var matched, out _) && matched is not null)
        {
            dot.Background = new SolidColorBrush(Ui.FolderColor(matched));
            label.Text = $"Tab → {matched.Name}";
            chipButton.Style = Ui.S("ChipButtonStyle");
            chipButton.Visibility = Visibility.Visible;
            return;
        }

        var selected = selectedFolderId.HasValue
            ? App.CurrentApp.DataService.GetFolderById(selectedFolderId.Value)
            : null;
        if (selected is not null)
        {
            dot.Background = new SolidColorBrush(Ui.FolderColor(selected));
            label.Text = selected.Name;
            chipButton.Style = Ui.S("ChipAccentButtonStyle");
            chipButton.Visibility = Visibility.Visible;
            return;
        }

        chipButton.Visibility = Visibility.Collapsed;
    }

    private static bool TryHandleQuickTabOrDetach(
        TextBox box,
        KeyRoutedEventArgs e,
        Ui.DoubleBackspaceDetacher detacher,
        ref Guid? selectedFolderId,
        Button chipButton,
        Border dot,
        TextBlock label)
    {
        var effectiveKey = e.Key == VirtualKey.Back || e.OriginalKey == VirtualKey.Back
            ? VirtualKey.Back
            : e.Key;
        if (detacher.ShouldDetach(effectiveKey, box.Text, selectedFolderId.HasValue))
        {
            e.Handled = true;
            selectedFolderId = null;
            UpdateQuickFolderUi(box.Text, selectedFolderId, chipButton, dot, label);
            return true;
        }

        if (e.Key != VirtualKey.Tab && e.OriginalKey != VirtualKey.Tab) return false;
        if (!Ui.TryMatchFolderPrefix(box.Text, out var matched, out var remainder) || matched is null) return false;

        e.Handled = true;
        selectedFolderId = matched.Id;
        box.Text = remainder;
        box.SelectionStart = remainder.Length;
        detacher.Reset();
        UpdateQuickFolderUi(box.Text, selectedFolderId, chipButton, dot, label);
        return true;
    }

    private static void HandleQuickFolderChipClick(
        TextBox box,
        Ui.DoubleBackspaceDetacher detacher,
        ref Guid? selectedFolderId,
        Button chipButton,
        Border dot,
        TextBlock label)
    {
        if (Ui.TryMatchFolderPrefix(box.Text, out var matched, out var remainder) && matched is not null)
        {
            selectedFolderId = matched.Id;
            box.Text = remainder;
            box.SelectionStart = remainder.Length;
        }
        else
        {
            selectedFolderId = null;
        }

        detacher.Reset();
        UpdateQuickFolderUi(box.Text, selectedFolderId, chipButton, dot, label);
        box.Focus(FocusState.Programmatic);
    }

    private void DayQuickTaskTitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!string.IsNullOrEmpty(DayQuickTaskTitleBox.Text))
        {
            _dayQuickBackspaceDetacher.Reset();
        }
        UpdateQuickFolderUi(DayQuickTaskTitleBox.Text, _dayQuickFolderId, DayQuickFolderChip, DayQuickFolderDot, DayQuickFolderText);
    }

    private void DayQuickTaskTitleBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e) =>
        TryHandleQuickTabOrDetach(DayQuickTaskTitleBox, e, _dayQuickBackspaceDetacher, ref _dayQuickFolderId, DayQuickFolderChip, DayQuickFolderDot, DayQuickFolderText);

    private void DayQuickFolderChip_Click(object sender, RoutedEventArgs e) =>
        HandleQuickFolderChipClick(DayQuickTaskTitleBox, _dayQuickBackspaceDetacher, ref _dayQuickFolderId, DayQuickFolderChip, DayQuickFolderDot, DayQuickFolderText);

    private void DayQuickTaskTitleBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        var title = DayQuickTaskTitleBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(title)) return;
        var folderId = _dayQuickFolderId;
        DayQuickTaskTitleBox.Text = string.Empty;
        _dayQuickFolderId = null;
        _dayQuickBackspaceDetacher.Reset();
        UpdateQuickFolderUi(null, null, DayQuickFolderChip, DayQuickFolderDot, DayQuickFolderText);
        var planned = new DateTimeOffset(_selectedDate.ToDateTime(new TimeOnly(9, 0)));
        App.CurrentApp.DataService.AddTask(title: title, folderId: folderId, plannedDate: planned);
    }

    private void BacklogQuickAddBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!string.IsNullOrEmpty(BacklogQuickAddBox.Text))
        {
            _backlogQuickBackspaceDetacher.Reset();
        }
        UpdateQuickFolderUi(BacklogQuickAddBox.Text, _backlogQuickFolderId, BacklogQuickFolderChip, BacklogQuickFolderDot, BacklogQuickFolderText);
    }

    private void BacklogQuickAddBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e) =>
        TryHandleQuickTabOrDetach(BacklogQuickAddBox, e, _backlogQuickBackspaceDetacher, ref _backlogQuickFolderId, BacklogQuickFolderChip, BacklogQuickFolderDot, BacklogQuickFolderText);

    private void BacklogQuickFolderChip_Click(object sender, RoutedEventArgs e) =>
        HandleQuickFolderChipClick(BacklogQuickAddBox, _backlogQuickBackspaceDetacher, ref _backlogQuickFolderId, BacklogQuickFolderChip, BacklogQuickFolderDot, BacklogQuickFolderText);

    private void BacklogQuickAddBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        var title = BacklogQuickAddBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(title)) return;
        var folderId = _backlogQuickFolderId;
        BacklogQuickAddBox.Text = string.Empty;
        _backlogQuickFolderId = null;
        _backlogQuickBackspaceDetacher.Reset();
        UpdateQuickFolderUi(null, null, BacklogQuickFolderChip, BacklogQuickFolderDot, BacklogQuickFolderText);
        App.CurrentApp.DataService.AddTask(title: title, folderId: folderId, plannedDate: null);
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
}
