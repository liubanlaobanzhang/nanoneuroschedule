using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;
using Windows.System;

namespace NanoNeuroSchedule.Views;

public sealed partial class TasksPage : Page
{
    private enum SmartViewMode { MyDay, Important, All, Completed, Folder }

    private SmartViewMode _viewMode = SmartViewMode.All;
    private Guid? _selectedFolderId;
    private Guid? _selectedTaskId;
    private string _sortMode = "default";
    private string _searchKeyword = string.Empty;
    private bool _suppressDetailEvents;

    private readonly HashSet<string> _collapsedGroups = ["__completed__"];

    // Quick-add pending state
    private Guid? _quickAddFolderId;
    private DateTimeOffset? _quickAddDeadline;
    private DateTimeOffset? _quickAddPlannedDate;

    public TasksPage()
    {
        InitializeComponent();
        QuickDdlTimePicker.Time = new TimeSpan(23, 59, 0);

        Loaded += (_, _) =>
        {
            App.CurrentApp.DataService.DataChanged += OnDataChanged;
            RefreshAll();
        };
        Unloaded += (_, _) => App.CurrentApp.DataService.DataChanged -= OnDataChanged;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string folderParam && !string.IsNullOrWhiteSpace(folderParam))
        {
            if (folderParam.Equals("completed", StringComparison.OrdinalIgnoreCase) || folderParam == "已完成")
            {
                _viewMode = SmartViewMode.Completed;
                _selectedFolderId = null;
            }
            else if (folderParam.Equals("all", StringComparison.OrdinalIgnoreCase) || folderParam == "全部任务" || folderParam == "全部")
            {
                _viewMode = SmartViewMode.All;
                _selectedFolderId = null;
            }
            else if (folderParam.Equals("myday", StringComparison.OrdinalIgnoreCase) || folderParam == "我的一天")
            {
                _viewMode = SmartViewMode.MyDay;
                _selectedFolderId = null;
            }
            else if (folderParam.Equals("important", StringComparison.OrdinalIgnoreCase) || folderParam == "重要")
            {
                _viewMode = SmartViewMode.Important;
                _selectedFolderId = null;
            }
            else
            {
                var folder = App.CurrentApp.DataService.FindFolderByNameOrId(folderParam);
                if (folder is not null)
                {
                    _viewMode = SmartViewMode.Folder;
                    _selectedFolderId = folder.Id;
                }
            }
        }
    }

    private void OnDataChanged(object? sender, EventArgs e) => RefreshAll();

    private void RefreshAll()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);

        int myDayCount = data.Store.Tasks.Count(t => !t.IsCompleted && t.IsAssignedToDate(today));
        int importantCount = data.Store.Tasks.Count(t => !t.IsCompleted && t.IsImportant);
        int allCount = data.Store.Tasks.Count(t => !t.IsCompleted);
        int completedCount = data.Store.Tasks.Count(t => t.IsCompleted);

        CountMyDayText.Text = myDayCount > 0 ? myDayCount.ToString() : string.Empty;
        CountImportantText.Text = importantCount > 0 ? importantCount.ToString() : string.Empty;
        CountAllText.Text = allCount > 0 ? allCount.ToString() : string.Empty;
        CountCompletedText.Text = completedCount > 0 ? completedCount.ToString() : string.Empty;

        SetSmartButtonState(NavMyDayButton, IndMyDay, _viewMode == SmartViewMode.MyDay);
        SetSmartButtonState(NavImportantButton, IndImportant, _viewMode == SmartViewMode.Important);
        SetSmartButtonState(NavAllButton, IndAll, _viewMode == SmartViewMode.All);
        SetSmartButtonState(NavCompletedButton, IndCompleted, _viewMode == SmartViewMode.Completed);

        // Rebuild custom folder sidebar
        FolderListPanel.Children.Clear();
        foreach (var folder in data.Store.Folders.OrderBy(f => f.SortOrder))
        {
            var pendingCount = data.Store.Tasks.Count(t => t.FolderId == folder.Id && !t.IsCompleted);
            bool isSelected = _viewMode == SmartViewMode.Folder && _selectedFolderId == folder.Id;

            var grid = new Grid { ColumnSpacing = 10 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var indicator = new Border
            {
                Style = Ui.S("NavIndicatorStyle"),
                Visibility = isSelected ? Visibility.Visible : Visibility.Collapsed
            };
            var dot = Ui.Dot(Ui.FolderColor(folder), 10);
            var nameText = new TextBlock
            {
                Text = folder.Name,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var countText = new TextBlock
            {
                Text = pendingCount > 0 ? pendingCount.ToString() : string.Empty,
                Style = Ui.S("CountTextStyle")
            };

            Grid.SetColumn(indicator, 0);
            Grid.SetColumn(dot, 1);
            Grid.SetColumn(nameText, 2);
            Grid.SetColumn(countText, 3);
            grid.Children.Add(indicator);
            grid.Children.Add(dot);
            grid.Children.Add(nameText);
            grid.Children.Add(countText);

            var btn = new Button
            {
                Style = Ui.S(isSelected ? "NavRowSelectedButtonStyle" : "NavRowButtonStyle"),
                Content = grid,
                ContextFlyout = BuildFolderContextMenu(folder)
            };

            var capturedId = folder.Id;
            btn.Click += (_, _) =>
            {
                _viewMode = SmartViewMode.Folder;
                _selectedFolderId = capturedId;
                _quickAddFolderId = capturedId;
                RefreshAll();
            };

            FolderListPanel.Children.Add(btn);
        }

        // Folder management button visible only for custom folders
        bool isFolderView = _viewMode == SmartViewMode.Folder && _selectedFolderId.HasValue;
        FolderMoreButton.Visibility = isFolderView ? Visibility.Visible : Visibility.Collapsed;

        // Sync Quick-Add bar
        QuickAddBar.Visibility = _viewMode == SmartViewMode.Completed ? Visibility.Collapsed : Visibility.Visible;
        if (_viewMode == SmartViewMode.Folder && _selectedFolderId.HasValue)
        {
            _quickAddFolderId = _selectedFolderId;
        }
        else if (!_quickAddFolderId.HasValue || data.Store.Folders.All(f => f.Id != _quickAddFolderId.Value))
        {
            _quickAddFolderId = data.Store.Folders.FirstOrDefault()?.Id;
        }
        RefreshQuickAddChips();
        RebuildQuickFolderFlyout();

        RefreshTaskList();
        RefreshDetailDrawer();
    }

    private static void SetSmartButtonState(Button btn, Border indicator, bool active)
    {
        btn.Style = Ui.S(active ? "NavRowSelectedButtonStyle" : "NavRowButtonStyle");
        indicator.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
    }

    private MenuFlyout BuildFolderContextMenu(FolderItem folder)
    {
        var flyout = new MenuFlyout();
        PopulateFolderMenu(flyout, folder);
        return flyout;
    }

    private void FolderMoreFlyout_Opening(object? sender, object e)
    {
        FolderMoreFlyout.Items.Clear();
        if (!_selectedFolderId.HasValue) return;
        var folder = App.CurrentApp.DataService.GetFolderById(_selectedFolderId.Value);
        if (folder is null) return;
        PopulateFolderMenu(FolderMoreFlyout, folder);
    }

    private void PopulateFolderMenu(MenuFlyout flyout, FolderItem folder)
    {
        var data = App.CurrentApp.DataService;
        var capturedId = folder.Id;

        var renameItem = new MenuFlyoutItem
        {
            Text = "重命名列表",
            Icon = Ui.Icon("\uE8AC")
        };
        renameItem.Click += (_, _) => _ = ShowRenameFolderDialogAsync(capturedId);
        flyout.Items.Add(renameItem);

        var colorSub = new MenuFlyoutSubItem
        {
            Text = "列表颜色",
            Icon = Ui.Icon("\uE790")
        };
        for (int i = 0; i < Ui.FolderPalette.Length; i++)
        {
            int idx = i;
            var icon = new FontIcon
            {
                FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
                Glyph = "\uE8FD",
                Foreground = new SolidColorBrush(Ui.FolderPalette[idx]),
                FontSize = 13
            };
            var cItem = new MenuFlyoutItem
            {
                Text = Ui.FolderPaletteNames[idx],
                Icon = icon
            };
            cItem.Click += (_, _) => data.SetFolderColor(capturedId, idx);
            colorSub.Items.Add(cItem);
        }
        flyout.Items.Add(colorSub);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var deleteItem = new MenuFlyoutItem
        {
            Text = "删除列表",
            Icon = Ui.Icon("\uE74D", "IconDangerStyle"),
            IsEnabled = data.Store.Folders.Count > 1
        };
        deleteItem.Click += (_, _) => _ = ShowDeleteFolderDialogAsync(capturedId);
        flyout.Items.Add(deleteItem);
    }

    private void RebuildQuickFolderFlyout()
    {
        var data = App.CurrentApp.DataService;
        QuickFolderOptionsPanel.Children.Clear();
        foreach (var folder in data.Store.Folders.OrderBy(f => f.SortOrder))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(Ui.Dot(Ui.FolderColor(folder), 9));
            row.Children.Add(new TextBlock { Text = folder.Name, VerticalAlignment = VerticalAlignment.Center });

            var btn = new Button
            {
                Style = Ui.S("NavRowButtonStyle"),
                Content = row
            };
            var capturedId = folder.Id;
            btn.Click += (_, _) =>
            {
                _quickAddFolderId = capturedId;
                RefreshQuickAddChips();
                QuickFolderFlyout.Hide();
            };
            QuickFolderOptionsPanel.Children.Add(btn);
        }
    }

    private void RefreshQuickAddChips()
    {
        var data = App.CurrentApp.DataService;
        var folder = _quickAddFolderId.HasValue ? data.GetFolderById(_quickAddFolderId.Value) : data.Store.Folders.FirstOrDefault();
        QuickFolderDot.Background = new SolidColorBrush(Ui.FolderColor(folder));
        QuickFolderLabel.Text = folder?.Name ?? "任务";

        bool hasDdl = _quickAddDeadline.HasValue;
        QuickDdlButton.Style = Ui.S(hasDdl ? "ChipAccentButtonStyle" : "ChipButtonStyle");
        QuickDdlLabel.Text = hasDdl ? Ui.RelativeDateTimeText(_quickAddDeadline!.Value) : "截止日期";

        bool hasPlanned = _quickAddPlannedDate.HasValue;
        QuickPlannedButton.Style = Ui.S(hasPlanned ? "ChipAccentButtonStyle" : "ChipButtonStyle");
        QuickPlannedLabel.Text = hasPlanned ? Ui.RelativeDateText(_quickAddPlannedDate!.Value) : "排期";
    }

    private IEnumerable<TaskItem> ApplySearchAndSort(IEnumerable<TaskItem> source)
    {
        if (!string.IsNullOrWhiteSpace(_searchKeyword))
        {
            var kw = _searchKeyword.Trim();
            source = source.Where(t =>
                t.Title.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                t.Notes.Contains(kw, StringComparison.OrdinalIgnoreCase));
        }

        return _sortMode switch
        {
            "ddl" => source.OrderBy(t => t.Deadline ?? DateTimeOffset.MaxValue).ThenByDescending(t => t.IsImportant),
            "important" => source.OrderByDescending(t => t.IsImportant).ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue),
            "created" => source.OrderByDescending(t => t.CreatedAt),
            _ => source.OrderByDescending(t => t.IsImportant).ThenByDescending(t => t.CreatedAt)
        };
    }

    private void RefreshTaskList()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var now = DateTime.Now;
        TaskListPanel.Children.Clear();

        // Reset header styling
        HeaderColorDot.Visibility = Visibility.Collapsed;
        HeaderIcon.Visibility = Visibility.Visible;
        CurrentHeaderText.ClearValue(TextBlock.ForegroundProperty);

        if (_viewMode == SmartViewMode.All)
        {
            HeaderIcon.Glyph = "\uE8FD";
            HeaderIcon.Style = Ui.S("IconAccentStyle");
            HeaderIcon.FontSize = 22;
            CurrentHeaderText.Text = "全部";

            var pending = ApplySearchAndSort(data.Store.Tasks.Where(t => !t.IsCompleted)).ToList();
            CurrentSummaryText.Text = $"{now:M月d日} {Ui.FullWeekdayCn(now.DayOfWeek)} · 待办 {pending.Count}";

            if (pending.Count == 0)
            {
                TaskListPanel.Children.Add(Ui.BuildEmptyState("\uE8FD", "暂无待办任务", "在下方输入并按 Enter 快速添加"));
                return;
            }

            foreach (var folder in data.Store.Folders.OrderBy(f => f.SortOrder))
            {
                var groupTasks = pending.Where(t => t.FolderId == folder.Id).ToList();
                if (groupTasks.Count == 0) continue;
                AddCollapsibleGroup(
                    key: $"folder_{folder.Id}",
                    title: folder.Name,
                    count: groupTasks.Count,
                    dotColor: Ui.FolderColor(folder),
                    tasks: groupTasks,
                    showFolderBadge: false);
            }
            return;
        }

        if (_viewMode == SmartViewMode.Completed)
        {
            HeaderIcon.Glyph = "\uE73E";
            HeaderIcon.Style = Ui.S("IconSuccessStyle");
            HeaderIcon.FontSize = 22;
            CurrentHeaderText.Text = "已完成";

            var completed = ApplySearchAndSort(data.Store.Tasks.Where(t => t.IsCompleted))
                .OrderByDescending(t => t.CompletedAt ?? t.CreatedAt)
                .ToList();
            CurrentSummaryText.Text = $"已完成 {completed.Count} 项";

            if (completed.Count == 0)
            {
                TaskListPanel.Children.Add(Ui.BuildEmptyState("\uE73E", "还没有已完成的任务", "勾选任意任务即可移到这里"));
                return;
            }

            foreach (var task in completed)
            {
                TaskListPanel.Children.Add(BuildTaskRow(task, showFolderBadge: true));
            }
            return;
        }

        if (_viewMode == SmartViewMode.Important)
        {
            HeaderIcon.Glyph = "\uE735";
            HeaderIcon.Style = Ui.S("IconStarStyle");
            HeaderIcon.FontSize = 22;
            CurrentHeaderText.Text = "重要";

            var important = ApplySearchAndSort(data.Store.Tasks.Where(t => t.IsImportant && !t.IsCompleted)).ToList();
            CurrentSummaryText.Text = $"重要待办 {important.Count} 项";

            if (important.Count == 0)
            {
                TaskListPanel.Children.Add(Ui.BuildEmptyState("\uE734", "没有标记为重要的任务", "点击星标将重要事项固定在这里"));
                return;
            }

            foreach (var task in important)
            {
                TaskListPanel.Children.Add(BuildTaskRow(task, showFolderBadge: true));
            }
            return;
        }

        if (_viewMode == SmartViewMode.MyDay)
        {
            HeaderIcon.Glyph = "\uE706";
            HeaderIcon.ClearValue(FrameworkElement.StyleProperty);
            HeaderIcon.FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"];
            HeaderIcon.Foreground = new SolidColorBrush(Ui.FolderPalette[3]);
            HeaderIcon.FontSize = 22;
            CurrentHeaderText.Text = "我的一天";

            var dayAll = data.Store.Tasks.Where(t => t.IsAssignedToDate(today)).ToList();
            var pending = ApplySearchAndSort(dayAll.Where(t => !t.IsCompleted)).ToList();
            var completed = dayAll.Where(t => t.IsCompleted).OrderByDescending(t => t.CompletedAt ?? t.CreatedAt).ToList();
            CurrentSummaryText.Text = $"{now:M月d日} {Ui.FullWeekdayCn(now.DayOfWeek)} · 待办 {pending.Count} · 已完成 {completed.Count}";

            if (pending.Count == 0 && completed.Count == 0)
            {
                TaskListPanel.Children.Add(Ui.BuildEmptyState("\uE706", "专注于今天", "在下方添加的任务将自动排期到今天"));
                return;
            }

            foreach (var task in pending)
            {
                TaskListPanel.Children.Add(BuildTaskRow(task, showFolderBadge: true));
            }
            if (completed.Count > 0)
            {
                AddCollapsibleGroup("__completed__", "已完成", completed.Count, null, completed, showFolderBadge: true);
            }
            return;
        }

        // Custom Folder View
        var currentFolder = _selectedFolderId.HasValue ? data.GetFolderById(_selectedFolderId.Value) : null;
        var folderName = currentFolder?.Name ?? "列表";
        var folderColor = Ui.FolderColor(currentFolder);

        HeaderIcon.Visibility = Visibility.Collapsed;
        HeaderColorDot.Background = new SolidColorBrush(folderColor);
        HeaderColorDot.Visibility = Visibility.Visible;
        CurrentHeaderText.Text = folderName;
        CurrentHeaderText.Foreground = new SolidColorBrush(folderColor);

        var folderTasks = data.Store.Tasks.Where(t => t.FolderId == _selectedFolderId).ToList();
        var folderPending = ApplySearchAndSort(folderTasks.Where(t => !t.IsCompleted)).ToList();
        var folderCompleted = folderTasks.Where(t => t.IsCompleted).OrderByDescending(t => t.CompletedAt ?? t.CreatedAt).ToList();
        CurrentSummaryText.Text = $"待办 {folderPending.Count} · 已完成 {folderCompleted.Count}";

        if (folderPending.Count == 0 && folderCompleted.Count == 0)
        {
            TaskListPanel.Children.Add(Ui.BuildEmptyState("\uE8FD", $"「{folderName}」还是空的", "在下方添加你的第一条任务"));
            return;
        }

        foreach (var task in folderPending)
        {
            TaskListPanel.Children.Add(BuildTaskRow(task, showFolderBadge: false));
        }
        if (folderCompleted.Count > 0)
        {
            AddCollapsibleGroup("__completed__", "已完成", folderCompleted.Count, null, folderCompleted, showFolderBadge: false);
        }
    }

    private void AddCollapsibleGroup(
        string key,
        string title,
        int count,
        Windows.UI.Color? dotColor,
        List<TaskItem> tasks,
        bool showFolderBadge)
    {
        bool isCollapsed = _collapsedGroups.Contains(key);

        var headerRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerRow.Children.Add(Ui.Icon(isCollapsed ? "\uE76C" : "\uE70D", "IconSecondaryStyle", 11));
        if (dotColor.HasValue)
        {
            headerRow.Children.Add(Ui.Dot(dotColor.Value, 9));
        }
        headerRow.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        });
        headerRow.Children.Add(new TextBlock
        {
            Text = count.ToString(),
            Style = Ui.S("CountTextStyle"),
            HorizontalAlignment = HorizontalAlignment.Left
        });

        var headerBtn = new Button
        {
            Style = Ui.S("GhostButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(6, 5, 10, 5),
            Margin = new Thickness(0, 6, 0, 2),
            Content = headerRow
        };
        headerBtn.Click += (_, _) =>
        {
            if (!_collapsedGroups.Add(key))
            {
                _collapsedGroups.Remove(key);
            }
            RefreshTaskList();
        };

        TaskListPanel.Children.Add(headerBtn);

        if (!isCollapsed)
        {
            foreach (var task in tasks)
            {
                TaskListPanel.Children.Add(BuildTaskRow(task, showFolderBadge));
            }
        }
    }

    private UIElement BuildTaskRow(TaskItem task, bool showFolderBadge)
    {
        return TaskRowFactory.BuildRow(task, new TaskRowOptions
        {
            IsSelected = _selectedTaskId == task.Id,
            ShowFolderBadge = showFolderBadge,
            ShowStar = true,
            ShowNotesIndicator = true,
            EnableContextMenu = true,
            OnRowClicked = t => OpenDetailDrawer(t.Id),
            OnDeleted = t =>
            {
                if (_selectedTaskId == t.Id)
                {
                    CloseDetailDrawer();
                }
            }
        });
    }

    // -------------------------------------------------------------------------
    // Right-Side Auto-Saving Detail Drawer
    // -------------------------------------------------------------------------

    private void OpenDetailDrawer(Guid taskId)
    {
        _selectedTaskId = taskId;
        DetailColumn.Width = new GridLength(360);
        DetailDrawer.Visibility = Visibility.Visible;
        RefreshTaskList();
        RefreshDetailDrawer();
    }

    private void CloseDetailDrawer()
    {
        _selectedTaskId = null;
        DetailColumn.Width = new GridLength(0);
        DetailDrawer.Visibility = Visibility.Collapsed;
        RefreshTaskList();
    }

    private void RefreshDetailDrawer()
    {
        if (!_selectedTaskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        if (task is null)
        {
            CloseDetailDrawer();
            return;
        }

        _suppressDetailEvents = true;
        try
        {
            DetailCompletedCheck.IsChecked = task.IsCompleted;
            DetailTitleBox.Text = task.Title;

            DetailStarIcon.Glyph = task.IsImportant ? "\uE735" : "\uE734";
            DetailStarIcon.Style = Ui.S(task.IsImportant ? "IconStarStyle" : "IconSecondaryStyle");
            DetailStarIcon.FontSize = 15;

            var today = DateOnly.FromDateTime(DateTime.Now);
            bool inMyDay = task.PlannedDate.HasValue &&
                           DateOnly.FromDateTime(task.PlannedDate.Value.ToLocalTime().DateTime) == today;
            DetailMyDayToggle.IsOn = inMyDay;

            var folders = data.Store.Folders.OrderBy(f => f.SortOrder).ToList();
            DetailFolderCombo.Items.Clear();
            ComboBoxItem? selectedItem = null;
            foreach (var f in folders)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(Ui.Dot(Ui.FolderColor(f), 8));
                row.Children.Add(new TextBlock { Text = f.Name, VerticalAlignment = VerticalAlignment.Center });
                var item = new ComboBoxItem { Content = row, Tag = f.Id };
                DetailFolderCombo.Items.Add(item);
                if (f.Id == task.FolderId) selectedItem = item;
            }
            DetailFolderCombo.SelectedItem = selectedItem;

            DetailStartPicker.Date = task.StartDate;
            DetailPlannedPicker.Date = task.PlannedDate;
            DetailDdlDatePicker.Date = task.Deadline;
            DetailDdlTimePicker.Time = task.Deadline?.LocalDateTime.TimeOfDay ?? new TimeSpan(23, 59, 0);
            DetailDdlTimePicker.Visibility = task.Deadline.HasValue ? Visibility.Visible : Visibility.Collapsed;

            DetailNotesBox.Text = task.Notes;
            DetailCreatedText.Text = $"创建于 {task.CreatedAt.ToLocalTime():M月d日 HH:mm}";
        }
        finally
        {
            _suppressDetailEvents = false;
        }
    }

    private void CloseDetailDrawer_Click(object sender, RoutedEventArgs e) => CloseDetailDrawer();

    private void DetailCompletedCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressDetailEvents || !_selectedTaskId.HasValue) return;
        App.CurrentApp.DataService.ToggleTaskCompleted(_selectedTaskId.Value, DetailCompletedCheck.IsChecked == true);
    }

    private void DetailStarButton_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressDetailEvents || !_selectedTaskId.HasValue) return;
        App.CurrentApp.DataService.ToggleTaskImportant(_selectedTaskId.Value);
    }

    private void DetailTitleBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            SaveDetailTitle();
        }
    }

    private void DetailTitleBox_LostFocus(object sender, RoutedEventArgs e) => SaveDetailTitle();

    private void SaveDetailTitle()
    {
        if (_suppressDetailEvents || !_selectedTaskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        var text = DetailTitleBox.Text?.Trim();
        if (task is null || string.IsNullOrWhiteSpace(text) || task.Title == text) return;
        task.Title = text;
        data.UpdateTask(task);
    }

    private void DetailMyDayToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressDetailEvents || !_selectedTaskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        if (task is null) return;
        task.PlannedDate = DetailMyDayToggle.IsOn ? new DateTimeOffset(DateTime.Now.Date) : null;
        data.UpdateTask(task);
    }

    private void DetailFolderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressDetailEvents || !_selectedTaskId.HasValue) return;
        if (DetailFolderCombo.SelectedItem is not ComboBoxItem item || item.Tag is not Guid folderId) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        if (task is null || task.FolderId == folderId) return;
        task.FolderId = folderId;
        data.UpdateTask(task);
    }

    private void DetailStartPicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (_suppressDetailEvents || !_selectedTaskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        if (task is null) return;
        task.StartDate = args.NewDate;
        data.UpdateTask(task);
    }

    private void DetailClearStart_Click(object sender, RoutedEventArgs e)
    {
        if (!_selectedTaskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        if (task is null) return;
        task.StartDate = null;
        data.UpdateTask(task);
    }

    private void DetailPlannedPicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (_suppressDetailEvents || !_selectedTaskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        if (task is null) return;
        task.PlannedDate = args.NewDate;
        data.UpdateTask(task);
    }

    private void DetailClearPlanned_Click(object sender, RoutedEventArgs e)
    {
        if (!_selectedTaskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        if (task is null) return;
        task.PlannedDate = null;
        data.UpdateTask(task);
    }

    private void DetailDdlDatePicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (_suppressDetailEvents || !_selectedTaskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        if (task is null) return;
        task.Deadline = args.NewDate.HasValue
            ? new DateTimeOffset(args.NewDate.Value.Date + DetailDdlTimePicker.Time)
            : null;
        data.UpdateTask(task);
    }

    private void DetailDdlTimePicker_TimeChanged(object? sender, TimePickerValueChangedEventArgs e)
    {
        if (_suppressDetailEvents || !_selectedTaskId.HasValue || !DetailDdlDatePicker.Date.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        if (task is null) return;
        task.Deadline = new DateTimeOffset(DetailDdlDatePicker.Date.Value.Date + e.NewTime);
        data.UpdateTask(task);
    }

    private void DetailClearDdl_Click(object sender, RoutedEventArgs e)
    {
        if (!_selectedTaskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        if (task is null) return;
        task.Deadline = null;
        data.UpdateTask(task);
    }

    private void DetailNotesBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_suppressDetailEvents || !_selectedTaskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        var notes = DetailNotesBox.Text?.Trim() ?? string.Empty;
        if (task is null || task.Notes == notes) return;
        task.Notes = notes;
        data.UpdateTask(task);
    }

    private void DetailFocusButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_selectedTaskId.HasValue) return;
        App.CurrentApp.MainWindow?.NavigateToFocusWithTask(_selectedTaskId.Value);
    }

    private void DetailDeleteConfirm_Click(object sender, RoutedEventArgs e)
    {
        DeleteTaskConfirmFlyout.Hide();
        if (!_selectedTaskId.HasValue) return;
        var id = _selectedTaskId.Value;
        CloseDetailDrawer();
        App.CurrentApp.DataService.DeleteTask(id);
    }

    // -------------------------------------------------------------------------
    // Sidebar Navigation & Folder Dialogs
    // -------------------------------------------------------------------------

    private void NavMyDayButton_Click(object sender, RoutedEventArgs e)
    {
        _viewMode = SmartViewMode.MyDay;
        _selectedFolderId = null;
        RefreshAll();
    }

    private void NavImportantButton_Click(object sender, RoutedEventArgs e)
    {
        _viewMode = SmartViewMode.Important;
        _selectedFolderId = null;
        RefreshAll();
    }

    private void NavAllButton_Click(object sender, RoutedEventArgs e)
    {
        _viewMode = SmartViewMode.All;
        _selectedFolderId = null;
        RefreshAll();
    }

    private void NavCompletedButton_Click(object sender, RoutedEventArgs e)
    {
        _viewMode = SmartViewMode.Completed;
        _selectedFolderId = null;
        RefreshAll();
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (!IsLoaded) return;
        _searchKeyword = sender.Text ?? string.Empty;
        RefreshTaskList();
    }

    private void SortOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioMenuFlyoutItem item && item.Tag is string tag)
        {
            _sortMode = tag;
            SortLabelText.Text = item.Text;
            RefreshTaskList();
        }
    }

    private async void NewFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox { PlaceholderText = "输入列表名称" };
        int selectedColorIndex = App.CurrentApp.DataService.Store.Folders.Count % Ui.FolderPalette.Length;

        var swatchPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var swatchBorders = new List<Border>();

        void RefreshSwatches()
        {
            for (int i = 0; i < swatchBorders.Count; i++)
            {
                swatchBorders[i].BorderThickness = new Thickness(i == selectedColorIndex ? 2.5 : 0);
            }
        }

        for (int i = 0; i < Ui.FolderPalette.Length; i++)
        {
            int idx = i;
            var ring = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(3),
                BorderBrush = new SolidColorBrush(Ui.FolderPalette[idx]),
                Child = Ui.Dot(Ui.FolderPalette[idx], 18)
            };
            swatchBorders.Add(ring);

            var swatchBtn = new Button
            {
                Style = Ui.S("GhostButtonStyle"),
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(14),
                Content = ring
            };
            ToolTipService.SetToolTip(swatchBtn, Ui.FolderPaletteNames[idx]);
            swatchBtn.Click += (_, _) =>
            {
                selectedColorIndex = idx;
                RefreshSwatches();
            };
            swatchPanel.Children.Add(swatchBtn);
        }
        RefreshSwatches();

        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(nameBox);
        body.Children.Add(new TextBlock { Text = "列表颜色", Style = Ui.S("MetaTextStyle") });
        body.Children.Add(swatchPanel);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "新建列表",
            Content = body,
            PrimaryButtonText = "创建",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            var created = App.CurrentApp.DataService.AddFolder(nameBox.Text.Trim(), selectedColorIndex);
            _viewMode = SmartViewMode.Folder;
            _selectedFolderId = created.Id;
            _quickAddFolderId = created.Id;
            RefreshAll();
        }
    }

    private async Task ShowRenameFolderDialogAsync(Guid folderId)
    {
        var currentName = App.CurrentApp.DataService.GetFolderName(folderId);
        var input = new TextBox { Text = currentName };

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "重命名列表",
            Content = input,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(input.Text))
        {
            App.CurrentApp.DataService.RenameFolder(folderId, input.Text);
        }
    }

    private async Task ShowDeleteFolderDialogAsync(Guid folderId)
    {
        var data = App.CurrentApp.DataService;
        if (data.Store.Folders.Count <= 1) return;

        var folder = data.GetFolderById(folderId);
        var fallback = data.Store.Folders.FirstOrDefault(f => f.Id != folderId);
        if (folder is null || fallback is null) return;

        int taskCount = data.Store.Tasks.Count(t => t.FolderId == folderId);
        var message = taskCount > 0
            ? $"列表「{folder.Name}」中的 {taskCount} 个任务将移至「{fallback.Name}」。"
            : $"确定删除空列表「{folder.Name}」吗？";

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "删除列表",
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "删除",
            CloseButtonText = "取消"
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && data.DeleteFolder(folderId))
        {
            if (_selectedFolderId == folderId)
            {
                _viewMode = SmartViewMode.All;
                _selectedFolderId = null;
            }
            RefreshAll();
        }
    }

    // -------------------------------------------------------------------------
    // Bottom Quick-Add Bar
    // -------------------------------------------------------------------------

    private void QuickAddTitleBox_GotFocus(object sender, RoutedEventArgs e)
    {
        QuickAddChipsRow.Visibility = Visibility.Visible;
    }

    private void QuickAddTitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!string.IsNullOrEmpty(QuickAddTitleBox.Text))
        {
            QuickAddChipsRow.Visibility = Visibility.Visible;
        }
    }

    private void QuickDdlPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag as string, out var offsetDays))
        {
            var d = DateTime.Now.Date.AddDays(offsetDays);
            _quickAddDeadline = new DateTimeOffset(d + QuickDdlTimePicker.Time);
            QuickDdlDatePicker.Date = _quickAddDeadline;
            RefreshQuickAddChips();
            QuickDdlFlyout.Hide();
        }
    }

    private void QuickDdlClear_Click(object sender, RoutedEventArgs e)
    {
        _quickAddDeadline = null;
        QuickDdlDatePicker.Date = null;
        RefreshQuickAddChips();
        QuickDdlFlyout.Hide();
    }

    private void QuickDdlApply_Click(object sender, RoutedEventArgs e)
    {
        _quickAddDeadline = QuickDdlDatePicker.Date.HasValue
            ? new DateTimeOffset(QuickDdlDatePicker.Date.Value.Date + QuickDdlTimePicker.Time)
            : null;
        RefreshQuickAddChips();
        QuickDdlFlyout.Hide();
    }

    private void QuickPlannedPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag as string, out var offsetDays))
        {
            _quickAddPlannedDate = new DateTimeOffset(DateTime.Now.Date.AddDays(offsetDays));
            QuickPlannedDatePicker.Date = _quickAddPlannedDate;
            RefreshQuickAddChips();
            QuickPlannedFlyout.Hide();
        }
    }

    private void QuickPlannedClear_Click(object sender, RoutedEventArgs e)
    {
        _quickAddPlannedDate = null;
        QuickPlannedDatePicker.Date = null;
        RefreshQuickAddChips();
        QuickPlannedFlyout.Hide();
    }

    private void QuickPlannedApply_Click(object sender, RoutedEventArgs e)
    {
        _quickAddPlannedDate = QuickPlannedDatePicker.Date;
        RefreshQuickAddChips();
        QuickPlannedFlyout.Hide();
    }

    private void QuickAddTitleBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            SubmitQuickAdd();
        }
    }

    private void QuickAddSubmit_Click(object sender, RoutedEventArgs e) => SubmitQuickAdd();

    private void SubmitQuickAdd()
    {
        var title = QuickAddTitleBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(title)) return;

        var planned = _quickAddPlannedDate;
        if (!planned.HasValue && _viewMode == SmartViewMode.MyDay)
        {
            planned = new DateTimeOffset(DateTime.Now.Date);
        }

        var created = App.CurrentApp.DataService.AddTask(
            title: title,
            folderId: _quickAddFolderId,
            plannedDate: planned,
            deadline: _quickAddDeadline);

        if (_viewMode == SmartViewMode.Important)
        {
            App.CurrentApp.DataService.ToggleTaskImportant(created.Id);
        }

        QuickAddTitleBox.Text = string.Empty;
        _quickAddDeadline = null;
        _quickAddPlannedDate = null;
        QuickDdlDatePicker.Date = null;
        QuickPlannedDatePicker.Date = null;
        RefreshQuickAddChips();
    }
}
