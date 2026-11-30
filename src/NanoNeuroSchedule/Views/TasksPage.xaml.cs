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

public sealed partial class TasksPage : Page
{
    private enum SmartViewMode { All, Completed, MyDay, Folder }

    private SmartViewMode _viewMode = SmartViewMode.All;
    private Guid? _selectedFolderId;
    private Guid? _selectedTaskId;
    private string _sortMode = "default";
    private string _searchKeyword = string.Empty;

    private Guid? _quickAddFolderId;
    private DateTimeOffset? _quickAddDeadline;
    private DateTimeOffset? _quickAddPlannedDate;

    public TasksPage()
    {
        InitializeComponent();
        QuickDdlTimePicker.Time = new TimeSpan(23, 59, 0);

        Loaded += (_, _) =>
        {
            SortCombo.SelectedIndex = 0;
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
            else if (folderParam.Equals("all", StringComparison.OrdinalIgnoreCase) || folderParam == "全部任务")
            {
                _viewMode = SmartViewMode.All;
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

    private Brush GetBrush(string key) => (Brush)Application.Current.Resources[key];
    private Style GetStyle(string key) => (Style)Application.Current.Resources[key];

    private void RefreshAll()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);

        CountAllText.Text = data.Store.Tasks.Count(t => !t.IsCompleted).ToString();
        CountCompletedText.Text = data.Store.Tasks.Count(t => t.IsCompleted).ToString();
        CountMyDayText.Text = data.Store.Tasks.Count(t => !t.IsCompleted && t.IsAssignedToDate(today)).ToString();

        SetSmartNavActive(NavAllButton, NavAllPill, _viewMode == SmartViewMode.All);
        SetSmartNavActive(NavCompletedButton, NavCompletedPill, _viewMode == SmartViewMode.Completed);
        SetSmartNavActive(NavMyDayButton, NavMyDayPill, _viewMode == SmartViewMode.MyDay);

        // Rebuild custom folder list
        FolderListPanel.Children.Clear();
        foreach (var folder in data.Store.Folders.OrderBy(f => f.SortOrder))
        {
            var pendingCount = data.Store.Tasks.Count(t => t.FolderId == folder.Id && !t.IsCompleted);
            bool isSelected = _viewMode == SmartViewMode.Folder && _selectedFolderId == folder.Id;

            var grid = new Grid { ColumnSpacing = 10 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var pill = new Border
            {
                Width = 3,
                Height = 16,
                CornerRadius = new CornerRadius(2),
                Background = GetBrush("AccentFillColorDefaultBrush"),
                Visibility = isSelected ? Visibility.Visible : Visibility.Collapsed,
                VerticalAlignment = VerticalAlignment.Center
            };
            var icon = new FontIcon
            {
                Glyph = "\uE8FD",
                FontSize = 14,
                Foreground = isSelected ? GetBrush("AccentTextFillColorPrimaryBrush") : GetBrush("TextFillColorSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var nameText = new TextBlock
            {
                Text = folder.Name,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var countText = new TextBlock
            {
                Text = pendingCount > 0 ? pendingCount.ToString() : string.Empty,
                FontSize = 12,
                Foreground = GetBrush("TextFillColorSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center
            };

            Grid.SetColumn(pill, 0);
            Grid.SetColumn(icon, 1);
            Grid.SetColumn(nameText, 2);
            Grid.SetColumn(countText, 3);
            grid.Children.Add(pill);
            grid.Children.Add(icon);
            grid.Children.Add(nameText);
            grid.Children.Add(countText);

            var btn = new Button
            {
                Style = GetStyle("SubtleButtonStyle"),
                Content = grid,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Height = 36,
                Padding = new Thickness(8, 0, 12, 0),
                Background = isSelected ? GetBrush("SubtleFillColorSecondaryBrush") : new SolidColorBrush(Colors.Transparent)
            };

            var capturedId = folder.Id;
            btn.Click += (_, _) =>
            {
                _viewMode = SmartViewMode.Folder;
                _selectedFolderId = capturedId;
                _quickAddFolderId = capturedId;
                RefreshAll();
            };

            // Right-click context menu: Rename & Delete folder
            var menu = new MenuFlyout();
            var renameItem = new MenuFlyoutItem { Text = "重命名", Icon = new FontIcon { Glyph = "\uE8AC" } };
            renameItem.Click += async (_, _) => await RenameFolderByIdAsync(capturedId);
            menu.Items.Add(renameItem);

            var deleteItem = new MenuFlyoutItem
            {
                Text = "删除列表",
                Icon = new FontIcon { Glyph = "\uE74D" },
                IsEnabled = data.Store.Folders.Count > 1
            };
            deleteItem.Click += (_, _) => DeleteFolderById(capturedId);
            menu.Items.Add(deleteItem);

            btn.ContextFlyout = menu;

            FolderListPanel.Children.Add(btn);
        }

        bool isFolderView = _viewMode == SmartViewMode.Folder && _selectedFolderId.HasValue;
        RenameFolderButton.Visibility = isFolderView ? Visibility.Visible : Visibility.Collapsed;
        DeleteFolderButton.Visibility = isFolderView && data.Store.Folders.Count > 1
            ? Visibility.Visible
            : Visibility.Collapsed;

        QuickAddBar.Visibility = _viewMode == SmartViewMode.Completed ? Visibility.Collapsed : Visibility.Visible;
        if (_viewMode == SmartViewMode.Folder && _selectedFolderId.HasValue)
        {
            _quickAddFolderId = _selectedFolderId;
        }
        else if (!_quickAddFolderId.HasValue || data.Store.Folders.All(f => f.Id != _quickAddFolderId.Value))
        {
            _quickAddFolderId = data.Store.Folders.FirstOrDefault()?.Id;
        }
        RefreshQuickAddBadges();
        RebuildQuickFolderFlyout();

        RefreshTaskList();
        RefreshDetailDrawer();
    }

    private void SetSmartNavActive(Button btn, Border pill, bool active)
    {
        pill.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        btn.Background = active ? GetBrush("SubtleFillColorSecondaryBrush") : new SolidColorBrush(Colors.Transparent);
    }

    private void RebuildQuickFolderFlyout()
    {
        var data = App.CurrentApp.DataService;
        QuickFolderOptionsPanel.Children.Clear();
        foreach (var folder in data.Store.Folders.OrderBy(f => f.SortOrder))
        {
            var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            stack.Children.Add(new FontIcon { Glyph = "\uE8FD", FontSize = 13 });
            stack.Children.Add(new TextBlock { Text = folder.Name, VerticalAlignment = VerticalAlignment.Center });

            var btn = new Button
            {
                Style = GetStyle("SubtleButtonStyle"),
                Content = stack,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left
            };
            var capturedId = folder.Id;
            btn.Click += (_, _) =>
            {
                _quickAddFolderId = capturedId;
                RefreshQuickAddBadges();
                QuickFolderFlyout.Hide();
            };
            QuickFolderOptionsPanel.Children.Add(btn);
        }
    }

    private void RefreshQuickAddBadges()
    {
        var data = App.CurrentApp.DataService;
        QuickFolderLabel.Text = _quickAddFolderId.HasValue ? data.GetFolderName(_quickAddFolderId.Value) : "任务";

        QuickDdlLabel.Text = _quickAddDeadline.HasValue
            ? _quickAddDeadline.Value.ToLocalTime().ToString("MM/dd HH:mm")
            : "截止日期";
        QuickDdlButton.Foreground = _quickAddDeadline.HasValue
            ? GetBrush("AccentTextFillColorPrimaryBrush")
            : GetBrush("TextFillColorSecondaryBrush");

        QuickPlannedLabel.Text = _quickAddPlannedDate.HasValue
            ? _quickAddPlannedDate.Value.ToLocalTime().ToString("MM/dd")
            : "排期";
        QuickPlannedButton.Foreground = _quickAddPlannedDate.HasValue
            ? GetBrush("AccentTextFillColorPrimaryBrush")
            : GetBrush("TextFillColorSecondaryBrush");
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
            _ => source.OrderByDescending(t => t.IsImportant).ThenByDescending(t => t.CreatedAt)
        };
    }

    private void RefreshTaskList()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);
        TaskListPanel.Children.Clear();

        if (_viewMode == SmartViewMode.All)
        {
            CurrentHeaderIcon.Glyph = "\uE762";
            CurrentHeaderIcon.Foreground = GetBrush("SmartAllBrush");
            CurrentHeaderText.Text = "全部任务";
            var pending = ApplySearchAndSort(data.Store.Tasks.Where(t => !t.IsCompleted)).ToList();

            if (pending.Count == 0)
            {
                AddEmptyPlaceholder("\uE73E", "暂无待办");
                return;
            }

            foreach (var folder in data.Store.Folders.OrderBy(f => f.SortOrder))
            {
                var groupTasks = pending.Where(t => t.FolderId == folder.Id).ToList();
                if (groupTasks.Count == 0) continue;

                var groupStack = new StackPanel { Spacing = 6 };
                foreach (var task in groupTasks)
                {
                    groupStack.Children.Add(BuildTaskRow(task, showFolderBadge: false));
                }

                var headerPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                headerPanel.Children.Add(new TextBlock { Text = folder.Name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                headerPanel.Children.Add(new Border
                {
                    Style = GetStyle("PillBorderStyle"),
                    Child = new TextBlock { Text = groupTasks.Count.ToString(), FontSize = 11, Foreground = GetBrush("TextFillColorSecondaryBrush") }
                });

                var expander = new Expander
                {
                    Header = headerPanel,
                    IsExpanded = true,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(0, 6, 0, 6),
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    Content = groupStack
                };
                TaskListPanel.Children.Add(expander);
            }
            return;
        }

        if (_viewMode == SmartViewMode.Completed)
        {
            CurrentHeaderIcon.Glyph = "\uE73E";
            CurrentHeaderIcon.Foreground = GetBrush("SmartCompletedBrush");
            CurrentHeaderText.Text = "已完成";
            var completed = ApplySearchAndSort(data.Store.Tasks.Where(t => t.IsCompleted))
                .OrderByDescending(t => t.CompletedAt ?? t.CreatedAt)
                .ToList();

            if (completed.Count == 0)
            {
                AddEmptyPlaceholder("\uE73E", "暂无已完成任务");
                return;
            }

            foreach (var task in completed)
            {
                TaskListPanel.Children.Add(BuildTaskRow(task, showFolderBadge: true));
            }
            return;
        }

        if (_viewMode == SmartViewMode.MyDay)
        {
            CurrentHeaderIcon.Glyph = "\uE706";
            CurrentHeaderIcon.Foreground = GetBrush("SmartMyDayBrush");
            CurrentHeaderText.Text = "我的一天";
            var dayAll = data.Store.Tasks.Where(t => t.IsAssignedToDate(today)).ToList();
            var pending = ApplySearchAndSort(dayAll.Where(t => !t.IsCompleted)).ToList();
            var completed = dayAll.Where(t => t.IsCompleted).ToList();

            if (pending.Count == 0 && completed.Count == 0)
            {
                AddEmptyPlaceholder("\uE706", "今天暂无任务");
                return;
            }

            foreach (var task in pending)
            {
                TaskListPanel.Children.Add(BuildTaskRow(task, showFolderBadge: true));
            }
            AddCollapsibleCompletedSection(completed, showFolderBadge: true);
            return;
        }

        // Custom Folder View
        var folderName = _selectedFolderId.HasValue ? data.GetFolderName(_selectedFolderId.Value) : "列表";
        CurrentHeaderIcon.Glyph = "\uE8FD";
        CurrentHeaderIcon.Foreground = GetBrush("AccentTextFillColorPrimaryBrush");
        CurrentHeaderText.Text = folderName;

        var folderTasks = data.Store.Tasks.Where(t => t.FolderId == _selectedFolderId).ToList();
        var folderPending = ApplySearchAndSort(folderTasks.Where(t => !t.IsCompleted)).ToList();
        var folderCompleted = folderTasks.Where(t => t.IsCompleted).ToList();

        if (folderPending.Count == 0 && folderCompleted.Count == 0)
        {
            AddEmptyPlaceholder("\uE8FD", "暂无任务");
            return;
        }

        foreach (var task in folderPending)
        {
            TaskListPanel.Children.Add(BuildTaskRow(task, showFolderBadge: false));
        }
        AddCollapsibleCompletedSection(folderCompleted, showFolderBadge: false);
    }

    private void AddCollapsibleCompletedSection(List<TaskItem> completed, bool showFolderBadge)
    {
        if (completed.Count == 0) return;

        var stack = new StackPanel { Spacing = 6 };
        foreach (var task in completed.OrderByDescending(t => t.CompletedAt ?? t.CreatedAt))
        {
            stack.Children.Add(BuildTaskRow(task, showFolderBadge));
        }

        TaskListPanel.Children.Add(new Expander
        {
            Header = $"已完成 ({completed.Count})",
            IsExpanded = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Content = stack,
            Margin = new Thickness(0, 6, 0, 0)
        });
    }

    private void AddEmptyPlaceholder(string glyph, string title)
    {
        var panel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 6,
            Margin = new Thickness(0, 56, 0, 32)
        };
        panel.Children.Add(new FontIcon
        {
            Glyph = glyph,
            FontSize = 34,
            Foreground = GetBrush("TextFillColorTertiaryBrush"),
            HorizontalAlignment = HorizontalAlignment.Center
        });
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            Foreground = GetBrush("TextFillColorSecondaryBrush"),
            HorizontalAlignment = HorizontalAlignment.Center
        });
        TaskListPanel.Children.Add(panel);
    }

    private UIElement BuildTaskRow(TaskItem task, bool showFolderBadge)
    {
        var data = App.CurrentApp.DataService;
        bool isSelected = _selectedTaskId == task.Id;

        var checkBox = new CheckBox
        {
            Style = GetStyle("RoundCheckBoxStyle"),
            IsChecked = task.IsCompleted
        };
        checkBox.Click += (_, _) => data.ToggleTaskCompleted(task.Id, checkBox.IsChecked == true);

        var titleText = new TextBlock
        {
            Text = task.Title,
            FontSize = 14,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextDecorations = task.IsCompleted ? TextDecorations.Strikethrough : TextDecorations.None,
            Foreground = task.IsCompleted ? GetBrush("TextFillColorSecondaryBrush") : GetBrush("TextFillColorPrimaryBrush")
        };

        var metaPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        if (showFolderBadge)
        {
            metaPanel.Children.Add(BuildMetaChip("\uE8FD", data.GetFolderName(task.FolderId), isAlert: false));
        }
        if (task.PlannedDate.HasValue)
        {
            metaPanel.Children.Add(BuildMetaChip("\uE787", task.PlannedDate.Value.ToLocalTime().ToString("MM月dd日"), isAlert: false));
        }
        if (task.Deadline.HasValue)
        {
            bool overdue = !task.IsCompleted && task.Deadline.Value < DateTimeOffset.Now;
            var text = task.Deadline.Value.ToLocalTime().ToString("MM月dd日 HH:mm") + (overdue ? " · 已逾期" : "");
            metaPanel.Children.Add(BuildMetaChip("\uE7C1", text, isAlert: overdue));
        }
        if (!string.IsNullOrWhiteSpace(task.Notes))
        {
            metaPanel.Children.Add(BuildMetaChip("\uE70B", "含备注", isAlert: false));
        }

        var contentStack = new StackPanel { Spacing = 3 };
        contentStack.Children.Add(titleText);
        if (metaPanel.Children.Count > 0)
        {
            contentStack.Children.Add(metaPanel);
        }

        var openDetailBtn = new Button
        {
            Style = GetStyle("SubtleButtonStyle"),
            Content = contentStack,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(6, 2, 6, 2)
        };
        openDetailBtn.Click += (_, _) => OpenDetailDrawer(task.Id);

        var focusBtn = new Button
        {
            Style = GetStyle("IconButtonStyle"),
            Content = new FontIcon { Glyph = "\uE916", FontSize = 14, Foreground = GetBrush("TomatoBrush") }
        };
        ToolTipService.SetToolTip(focusBtn, "设为专注项目");
        focusBtn.Click += (_, _) => App.CurrentApp.MainWindow?.NavigateToFocusWithTask(task.Id);

        var starBtn = new Button
        {
            Style = GetStyle("IconButtonStyle"),
            Content = new FontIcon
            {
                Glyph = task.IsImportant ? "\uE735" : "\uE734",
                FontSize = 14,
                Foreground = task.IsImportant ? GetBrush("SmartMyDayBrush") : GetBrush("TextFillColorSecondaryBrush")
            }
        };
        ToolTipService.SetToolTip(starBtn, task.IsImportant ? "取消重要标记" : "标记为重要");
        starBtn.Click += (_, _) => data.ToggleTaskImportant(task.Id);

        var rowGrid = new Grid { ColumnSpacing = 8 };
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(checkBox, 0);
        Grid.SetColumn(openDetailBtn, 1);
        Grid.SetColumn(focusBtn, 2);
        Grid.SetColumn(starBtn, 3);

        rowGrid.Children.Add(checkBox);
        rowGrid.Children.Add(openDetailBtn);
        rowGrid.Children.Add(focusBtn);
        rowGrid.Children.Add(starBtn);

        return new Border
        {
            Background = isSelected
                ? GetBrush("AccentSubtleBrush")
                : GetBrush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = isSelected
                ? GetBrush("AccentFillColorDefaultBrush")
                : GetBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 9, 10, 9),
            Child = rowGrid
        };
    }

    private UIElement BuildMetaChip(string glyph, string text, bool isAlert)
    {
        var fg = isAlert ? GetBrush("TomatoBrush") : GetBrush("TextFillColorSecondaryBrush");
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        stack.Children.Add(new FontIcon { Glyph = glyph, FontSize = 11, Foreground = fg, VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(new TextBlock { Text = text, FontSize = 11, Foreground = fg, VerticalAlignment = VerticalAlignment.Center });
        return stack;
    }

    // -------------------------------------------------------------------------
    // Right-Side Detail Drawer
    // -------------------------------------------------------------------------

    private void OpenDetailDrawer(Guid taskId)
    {
        _selectedTaskId = taskId;
        DetailColumn.Width = new GridLength(336);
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

        DetailCompletedCheck.IsChecked = task.IsCompleted;
        DetailTitleBox.Text = task.Title;
        DetailStarIcon.Glyph = task.IsImportant ? "\uE735" : "\uE734";
        DetailStarIcon.Foreground = task.IsImportant ? GetBrush("SmartMyDayBrush") : GetBrush("TextFillColorSecondaryBrush");

        var today = DateOnly.FromDateTime(DateTime.Now);
        bool inMyDay = task.PlannedDate.HasValue && DateOnly.FromDateTime(task.PlannedDate.Value.LocalDateTime) == today;
        DetailMyDayLabel.Text = inMyDay ? "已添加到「我的一天」" : "添加到「我的一天」";

        var folders = data.Store.Folders.OrderBy(f => f.SortOrder).ToList();
        DetailFolderCombo.ItemsSource = folders;
        DetailFolderCombo.SelectedItem = folders.FirstOrDefault(f => f.Id == task.FolderId);

        DetailStartPicker.Date = task.StartDate;
        DetailPlannedPicker.Date = task.PlannedDate;
        DetailDdlDatePicker.Date = task.Deadline;
        DetailDdlTimePicker.Time = task.Deadline?.LocalDateTime.TimeOfDay ?? new TimeSpan(23, 59, 0);
        DetailNotesBox.Text = task.Notes;
        DetailCreatedText.Text = $"创建于 {task.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm}";
    }

    private void CloseDetailDrawer_Click(object sender, RoutedEventArgs e) => CloseDetailDrawer();

    private void DetailCompletedCheck_Click(object sender, RoutedEventArgs e)
    {
        if (!_selectedTaskId.HasValue) return;
        App.CurrentApp.DataService.ToggleTaskCompleted(_selectedTaskId.Value, DetailCompletedCheck.IsChecked == true);
    }

    private void DetailStarButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_selectedTaskId.HasValue) return;
        App.CurrentApp.DataService.ToggleTaskImportant(_selectedTaskId.Value);
    }

    private void DetailMyDayButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_selectedTaskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        if (task is null) return;

        var today = DateOnly.FromDateTime(DateTime.Now);
        bool inMyDay = task.PlannedDate.HasValue && DateOnly.FromDateTime(task.PlannedDate.Value.LocalDateTime) == today;
        task.PlannedDate = inMyDay ? null : new DateTimeOffset(DateTime.Now.Date);
        data.UpdateTask(task);
    }

    private void DetailClearStart_Click(object sender, RoutedEventArgs e) => DetailStartPicker.Date = null;
    private void DetailClearPlanned_Click(object sender, RoutedEventArgs e) => DetailPlannedPicker.Date = null;
    private void DetailClearDdl_Click(object sender, RoutedEventArgs e) => DetailDdlDatePicker.Date = null;

    private void DetailSaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_selectedTaskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_selectedTaskId.Value);
        if (task is null || string.IsNullOrWhiteSpace(DetailTitleBox.Text)) return;

        task.Title = DetailTitleBox.Text.Trim();
        task.Notes = DetailNotesBox.Text?.Trim() ?? string.Empty;
        if (DetailFolderCombo.SelectedItem is FolderItem folder)
        {
            task.FolderId = folder.Id;
        }
        task.StartDate = DetailStartPicker.Date;
        task.PlannedDate = DetailPlannedPicker.Date;
        task.Deadline = DetailDdlDatePicker.Date.HasValue
            ? new DateTimeOffset(DetailDdlDatePicker.Date.Value.Date + DetailDdlTimePicker.Time)
            : null;

        data.UpdateTask(task);
        App.CurrentApp.MainWindow?.ShowBanner("已保存", $"任务「{task.Title}」已更新。", InfoBarSeverity.Success);
    }

    private void DetailFocusButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_selectedTaskId.HasValue) return;
        App.CurrentApp.MainWindow?.NavigateToFocusWithTask(_selectedTaskId.Value);
    }

    private void DetailDeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_selectedTaskId.HasValue) return;
        var id = _selectedTaskId.Value;
        CloseDetailDrawer();
        App.CurrentApp.DataService.DeleteTask(id);
    }

    // -------------------------------------------------------------------------
    // Sidebar Navigation & Folder CRUD
    // -------------------------------------------------------------------------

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

    private void NavMyDayButton_Click(object sender, RoutedEventArgs e)
    {
        _viewMode = SmartViewMode.MyDay;
        _selectedFolderId = null;
        RefreshAll();
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (!IsLoaded) return;
        _searchKeyword = sender.Text ?? string.Empty;
        RefreshTaskList();
    }

    private void SortCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (SortCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            _sortMode = tag;
            RefreshTaskList();
        }
    }

    private async void AddFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var input = new TextBox { PlaceholderText = "列表名称" };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "新建列表",
            Content = input,
            PrimaryButtonText = "创建",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(input.Text))
        {
            var created = App.CurrentApp.DataService.AddFolder(input.Text.Trim());
            _viewMode = SmartViewMode.Folder;
            _selectedFolderId = created.Id;
            _quickAddFolderId = created.Id;
            RefreshAll();
        }
    }

    private async void RenameFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolderId.HasValue)
        {
            await RenameFolderByIdAsync(_selectedFolderId.Value);
        }
    }

    private async Task RenameFolderByIdAsync(Guid folderId)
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

    private void DeleteFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFolderId.HasValue)
        {
            DeleteFolderById(_selectedFolderId.Value);
        }
    }

    private void DeleteFolderById(Guid folderId)
    {
        if (App.CurrentApp.DataService.DeleteFolder(folderId))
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

    private void QuickDdlPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag as string, out var offsetDays))
        {
            var d = DateTime.Now.Date.AddDays(offsetDays);
            _quickAddDeadline = new DateTimeOffset(d + QuickDdlTimePicker.Time);
            QuickDdlDatePicker.Date = _quickAddDeadline;
            RefreshQuickAddBadges();
            QuickDdlFlyout.Hide();
        }
    }

    private void QuickDdlClear_Click(object sender, RoutedEventArgs e)
    {
        _quickAddDeadline = null;
        QuickDdlDatePicker.Date = null;
        RefreshQuickAddBadges();
        QuickDdlFlyout.Hide();
    }

    private void QuickDdlApply_Click(object sender, RoutedEventArgs e)
    {
        _quickAddDeadline = QuickDdlDatePicker.Date.HasValue
            ? new DateTimeOffset(QuickDdlDatePicker.Date.Value.Date + QuickDdlTimePicker.Time)
            : null;
        RefreshQuickAddBadges();
        QuickDdlFlyout.Hide();
    }

    private void QuickPlannedPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag as string, out var offsetDays))
        {
            _quickAddPlannedDate = new DateTimeOffset(DateTime.Now.Date.AddDays(offsetDays));
            QuickPlannedDatePicker.Date = _quickAddPlannedDate;
            RefreshQuickAddBadges();
            QuickPlannedFlyout.Hide();
        }
    }

    private void QuickPlannedClear_Click(object sender, RoutedEventArgs e)
    {
        _quickAddPlannedDate = null;
        QuickPlannedDatePicker.Date = null;
        RefreshQuickAddBadges();
        QuickPlannedFlyout.Hide();
    }

    private void QuickPlannedApply_Click(object sender, RoutedEventArgs e)
    {
        _quickAddPlannedDate = QuickPlannedDatePicker.Date;
        RefreshQuickAddBadges();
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

        App.CurrentApp.DataService.AddTask(
            title: title,
            folderId: _quickAddFolderId,
            plannedDate: planned,
            deadline: _quickAddDeadline);

        QuickAddTitleBox.Text = string.Empty;
        _quickAddDeadline = null;
        _quickAddPlannedDate = null;
        QuickDdlDatePicker.Date = null;
        QuickPlannedDatePicker.Date = null;
        RefreshQuickAddBadges();
    }
}
