using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NanoNeuroSchedule.Models;
using Windows.System;

namespace NanoNeuroSchedule.Views;

public sealed partial class TasksPage : Page
{
    private enum SmartViewMode { All, Completed, MyDay, Folder }

    private SmartViewMode _viewMode = SmartViewMode.All;
    private Guid? _selectedFolderId;
    private Guid? _selectedTaskId;
    private string _sortMode = "default";
    private string _searchKeyword = string.Empty;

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

    private void RefreshAll()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);

        // Update built-in counts
        CountAllText.Text = data.Store.Tasks.Count(t => !t.IsCompleted).ToString();
        CountCompletedText.Text = data.Store.Tasks.Count(t => t.IsCompleted).ToString();
        CountMyDayText.Text = data.Store.Tasks.Count(t => !t.IsCompleted && t.IsAssignedToDate(today)).ToString();

        HighlightSidebarButton(NavAllButton, _viewMode == SmartViewMode.All);
        HighlightSidebarButton(NavCompletedButton, _viewMode == SmartViewMode.Completed);
        HighlightSidebarButton(NavMyDayButton, _viewMode == SmartViewMode.MyDay);

        // Rebuild custom folder sidebar
        FolderListPanel.Children.Clear();
        foreach (var folder in data.Store.Folders.OrderBy(f => f.SortOrder))
        {
            var pendingCount = data.Store.Tasks.Count(t => t.FolderId == folder.Id && !t.IsCompleted);
            var grid = new Grid();
            grid.Children.Add(new TextBlock { Text = $"☰  {folder.Name}", VerticalAlignment = VerticalAlignment.Center });
            grid.Children.Add(new TextBlock
            {
                Text = pendingCount > 0 ? pendingCount.ToString() : string.Empty,
                HorizontalAlignment = HorizontalAlignment.Right,
                Opacity = 0.7
            });

            var btn = new Button
            {
                Content = grid,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            bool isSelected = _viewMode == SmartViewMode.Folder && _selectedFolderId == folder.Id;
            HighlightSidebarButton(btn, isSelected);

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

        // Folder management buttons visible only for custom folders
        bool isFolderView = _viewMode == SmartViewMode.Folder && _selectedFolderId.HasValue;
        RenameFolderButton.Visibility = isFolderView ? Visibility.Visible : Visibility.Collapsed;
        DeleteFolderButton.Visibility = isFolderView && data.Store.Folders.Count > 1
            ? Visibility.Visible
            : Visibility.Collapsed;

        // Sync Quick-Add bar folder options & visibility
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

    private static void HighlightSidebarButton(Button btn, bool active)
    {
        btn.BorderThickness = new Thickness(active ? 2 : 0);
        btn.BorderBrush = active ? new SolidColorBrush(Colors.DodgerBlue) : null;
    }

    private void RebuildQuickFolderFlyout()
    {
        var data = App.CurrentApp.DataService;
        QuickFolderOptionsPanel.Children.Clear();
        foreach (var folder in data.Store.Folders.OrderBy(f => f.SortOrder))
        {
            var btn = new Button
            {
                Content = $"☰  {folder.Name}",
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
        var folderName = _quickAddFolderId.HasValue ? data.GetFolderName(_quickAddFolderId.Value) : "任务";
        QuickFolderButton.Content = $"☰ {folderName}";

        QuickDdlButton.Content = _quickAddDeadline.HasValue
            ? $"📅 {_quickAddDeadline.Value.ToLocalTime():MM/dd HH:mm}"
            : "📅 截止日期";

        QuickPlannedButton.Content = _quickAddPlannedDate.HasValue
            ? $"🗓 {_quickAddPlannedDate.Value.ToLocalTime():MM/dd}"
            : "🗓 排期";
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
            CurrentHeaderText.Text = "∞ 全部任务";
            var pending = ApplySearchAndSort(data.Store.Tasks.Where(t => !t.IsCompleted)).ToList();
            CurrentSummaryText.Text = $"待办 {pending.Count} 项 · 按列表分组展示（已完成任务请查看左侧「已完成」）";

            if (pending.Count == 0)
            {
                AddEmptyPlaceholder("当前没有待办任务，可在下方输入新任务并按 Enter 快速添加。");
                return;
            }

            // Group by folder just like Microsoft To-Do "All" view
            foreach (var folder in data.Store.Folders.OrderBy(f => f.SortOrder))
            {
                var groupTasks = pending.Where(t => t.FolderId == folder.Id).ToList();
                if (groupTasks.Count == 0) continue;

                var groupStack = new StackPanel { Spacing = 6 };
                foreach (var task in groupTasks)
                {
                    groupStack.Children.Add(BuildTaskRow(task, showFolderBadge: false));
                }

                var expander = new Expander
                {
                    Header = $"{folder.Name}  ({groupTasks.Count})",
                    IsExpanded = true,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Content = groupStack
                };
                TaskListPanel.Children.Add(expander);
            }
            return;
        }

        if (_viewMode == SmartViewMode.Completed)
        {
            CurrentHeaderText.Text = "✓ 已完成";
            var completed = ApplySearchAndSort(data.Store.Tasks.Where(t => t.IsCompleted))
                .OrderByDescending(t => t.CompletedAt ?? t.CreatedAt)
                .ToList();
            CurrentSummaryText.Text = $"共已完成 {completed.Count} 项（取消勾选即可恢复为待办）";

            if (completed.Count == 0)
            {
                AddEmptyPlaceholder("暂无已完成的任务。");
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
            CurrentHeaderText.Text = $"☀ 我的一天 ({today:MM月dd日})";
            var dayAll = data.Store.Tasks.Where(t => t.IsAssignedToDate(today)).ToList();
            var pending = ApplySearchAndSort(dayAll.Where(t => !t.IsCompleted)).ToList();
            var completed = dayAll.Where(t => t.IsCompleted).ToList();
            CurrentSummaryText.Text = $"今日待办 {pending.Count} 项 · 已完成 {completed.Count} 项";

            if (pending.Count == 0 && completed.Count == 0)
            {
                AddEmptyPlaceholder("今天还没有安排任务，在下方添加会自动排期到今天。");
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
        CurrentHeaderText.Text = $"☰ {folderName}";
        var folderTasks = data.Store.Tasks.Where(t => t.FolderId == _selectedFolderId).ToList();
        var folderPending = ApplySearchAndSort(folderTasks.Where(t => !t.IsCompleted)).ToList();
        var folderCompleted = folderTasks.Where(t => t.IsCompleted).ToList();
        CurrentSummaryText.Text = $"待办 {folderPending.Count} 项 · 已完成 {folderCompleted.Count} 项";

        if (folderPending.Count == 0 && folderCompleted.Count == 0)
        {
            AddEmptyPlaceholder($"列表「{folderName}」中暂无任务，可在下方快速添加。");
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
            Header = $"已完成  ({completed.Count})",
            IsExpanded = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = stack,
            Margin = new Thickness(0, 6, 0, 0)
        });
    }

    private void AddEmptyPlaceholder(string message)
    {
        TaskListPanel.Children.Add(new TextBlock
        {
            Text = message,
            Opacity = 0.65,
            Margin = new Thickness(4, 16, 4, 16)
        });
    }

    private UIElement BuildTaskRow(TaskItem task, bool showFolderBadge)
    {
        var data = App.CurrentApp.DataService;
        bool isSelected = _selectedTaskId == task.Id;

        var checkBox = new CheckBox
        {
            IsChecked = task.IsCompleted,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        checkBox.Click += (_, _) => data.ToggleTaskCompleted(task.Id, checkBox.IsChecked == true);

        // Title + inline compact metadata (clickable to open Right-Side Detail Drawer)
        var titleText = new TextBlock
        {
            Text = task.Title,
            FontWeight = Microsoft.UI.Text.FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Opacity = task.IsCompleted ? 0.55 : 1.0
        };

        var metaPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        if (showFolderBadge)
        {
            metaPanel.Children.Add(new TextBlock
            {
                Text = $"☰ {data.GetFolderName(task.FolderId)}",
                FontSize = 11,
                Opacity = 0.7
            });
        }
        if (task.PlannedDate.HasValue)
        {
            metaPanel.Children.Add(new TextBlock
            {
                Text = $"🗓 {task.PlannedDate.Value.ToLocalTime():MM月dd日}",
                FontSize = 11,
                Opacity = 0.75
            });
        }
        if (task.Deadline.HasValue)
        {
            bool overdue = !task.IsCompleted && task.Deadline.Value < DateTimeOffset.Now;
            metaPanel.Children.Add(new TextBlock
            {
                Text = $"📅 {task.Deadline.Value.ToLocalTime():MM月dd日 HH:mm}" + (overdue ? " (已逾期)" : ""),
                FontSize = 11,
                Foreground = overdue ? new SolidColorBrush(Colors.IndianRed) : null,
                Opacity = overdue ? 1.0 : 0.75
            });
        }

        var contentStack = new StackPanel { Spacing = 2 };
        contentStack.Children.Add(titleText);
        if (metaPanel.Children.Count > 0)
        {
            contentStack.Children.Add(metaPanel);
        }

        var openDetailBtn = new Button
        {
            Content = contentStack,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2, 4, 2)
        };
        openDetailBtn.Click += (_, _) => OpenDetailDrawer(task.Id);

        var focusBtn = new Button
        {
            Content = "🍅",
            Padding = new Thickness(8, 4, 8, 4),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTipService.SetToolTip(focusBtn, "设为专注项目");
        focusBtn.Click += (_, _) => App.CurrentApp.MainWindow?.NavigateToFocusWithTask(task.Id);

        var starBtn = new Button
        {
            Content = task.IsImportant ? "★" : "☆",
            Padding = new Thickness(8, 4, 8, 4),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTipService.SetToolTip(starBtn, task.IsImportant ? "取消重要标记" : "标记为重要");
        starBtn.Click += (_, _) => data.ToggleTaskImportant(task.Id);

        var rowGrid = new Grid { ColumnSpacing = 6 };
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
            BorderBrush = isSelected
                ? new SolidColorBrush(Colors.DodgerBlue)
                : (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(isSelected ? 1.5 : 1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6, 8, 6),
            Child = rowGrid
        };
    }

    // -------------------------------------------------------------------------
    // Right-Side Detail Drawer
    // -------------------------------------------------------------------------

    private void OpenDetailDrawer(Guid taskId)
    {
        _selectedTaskId = taskId;
        DetailColumn.Width = new GridLength(320);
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
        DetailStarButton.Content = task.IsImportant ? "★" : "☆";

        var today = DateOnly.FromDateTime(DateTime.Now);
        bool inMyDay = task.PlannedDate.HasValue && DateOnly.FromDateTime(task.PlannedDate.Value.LocalDateTime) == today;
        DetailMyDayButton.Content = inMyDay ? "☀ 已添加到「我的一天」（点击移出）" : "☀ 添加到「我的一天」";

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

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _searchKeyword = SearchBox.Text ?? string.Empty;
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

    private void NewFolderNameBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            CreateFolderFromInput();
        }
    }

    private void AddFolderButton_Click(object sender, RoutedEventArgs e) => CreateFolderFromInput();

    private void CreateFolderFromInput()
    {
        var name = NewFolderNameBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;

        var created = App.CurrentApp.DataService.AddFolder(name);
        NewFolderNameBox.Text = string.Empty;
        _viewMode = SmartViewMode.Folder;
        _selectedFolderId = created.Id;
        _quickAddFolderId = created.Id;
        RefreshAll();
    }

    private async void RenameFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_selectedFolderId.HasValue) return;
        var currentName = App.CurrentApp.DataService.GetFolderName(_selectedFolderId.Value);
        var input = new TextBox { Text = currentName };

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "重命名列表",
            Content = input,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消"
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(input.Text))
        {
            App.CurrentApp.DataService.RenameFolder(_selectedFolderId.Value, input.Text);
        }
    }

    private void DeleteFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_selectedFolderId.HasValue) return;
        if (App.CurrentApp.DataService.DeleteFolder(_selectedFolderId.Value))
        {
            _viewMode = SmartViewMode.All;
            _selectedFolderId = null;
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
