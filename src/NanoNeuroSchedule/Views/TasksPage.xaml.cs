using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NanoNeuroSchedule.Models;

namespace NanoNeuroSchedule.Views;

public sealed partial class TasksPage : Page
{
    private enum FilterMode { All, Today, HasDeadline, Folder }

    private FilterMode _filterMode = FilterMode.All;
    private Guid? _selectedFolderId;
    private bool _suppressFolderSelection;

    public TasksPage()
    {
        InitializeComponent();
        NewTaskDdlTimePicker.Time = new TimeSpan(23, 59, 0);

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
            var folder = App.CurrentApp.DataService.FindFolderByNameOrId(folderParam);
            if (folder is not null)
            {
                _filterMode = FilterMode.Folder;
                _selectedFolderId = folder.Id;
            }
        }
    }

    private void OnDataChanged(object? sender, EventArgs e) => RefreshAll();

    private void RefreshAll()
    {
        var data = App.CurrentApp.DataService;

        // Refresh folders list
        _suppressFolderSelection = true;
        FolderListView.Items.Clear();
        ListViewItem? itemToSelect = null;
        foreach (var folder in data.Store.Folders.OrderBy(f => f.SortOrder))
        {
            var pendingCount = data.Store.Tasks.Count(t => t.FolderId == folder.Id && !t.IsCompleted);
            var item = new ListViewItem
            {
                Content = $"{folder.Name} ({pendingCount})",
                Tag = folder.Id
            };
            FolderListView.Items.Add(item);
            if (_filterMode == FilterMode.Folder && _selectedFolderId == folder.Id)
            {
                itemToSelect = item;
            }
        }
        FolderListView.SelectedItem = itemToSelect;
        _suppressFolderSelection = false;

        // Refresh folder dropdown in quick add
        var prevComboFolder = (NewTaskFolderCombo.SelectedItem as FolderItem)?.Id;
        NewTaskFolderCombo.ItemsSource = data.Store.Folders.OrderBy(f => f.SortOrder).ToList();
        var preferredFolderId = _filterMode == FilterMode.Folder ? _selectedFolderId : prevComboFolder;
        NewTaskFolderCombo.SelectedItem = data.Store.Folders.FirstOrDefault(f => f.Id == preferredFolderId)
            ?? data.Store.Folders.FirstOrDefault();

        RenameFolderButton.IsEnabled = _filterMode == FilterMode.Folder && _selectedFolderId.HasValue;
        DeleteFolderButton.IsEnabled = _filterMode == FilterMode.Folder && _selectedFolderId.HasValue && data.Store.Folders.Count > 1;

        RefreshTaskList();
    }

    private void RefreshTaskList()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);
        IEnumerable<TaskItem> query = data.Store.Tasks;

        switch (_filterMode)
        {
            case FilterMode.All:
                CurrentHeaderText.Text = "全部任务";
                break;
            case FilterMode.Today:
                CurrentHeaderText.Text = $"今日计划 ({today:yyyy-MM-dd})";
                query = query.Where(t => t.IsAssignedToDate(today));
                break;
            case FilterMode.HasDeadline:
                CurrentHeaderText.Text = "包含 Deadline 的任务";
                query = query.Where(t => t.Deadline.HasValue).OrderBy(t => t.Deadline);
                break;
            case FilterMode.Folder:
                var folderName = _selectedFolderId.HasValue ? data.GetFolderName(_selectedFolderId.Value) : "文件夹";
                CurrentHeaderText.Text = $"文件夹：{folderName}";
                query = query.Where(t => t.FolderId == _selectedFolderId);
                break;
        }

        var allFiltered = query.ToList();
        var completedCount = allFiltered.Count(t => t.IsCompleted);
        CurrentSummaryText.Text = $"共 {allFiltered.Count} 项 · 已完成 {completedCount} 项 · 待办 {allFiltered.Count - completedCount} 项";

        if (ShowCompletedCheckBox.IsChecked != true)
        {
            allFiltered = allFiltered.Where(t => !t.IsCompleted).ToList();
        }

        TaskListPanel.Children.Clear();
        if (allFiltered.Count == 0)
        {
            TaskListPanel.Children.Add(new TextBlock
            {
                Text = "当前筛选下暂无任务，可在上方快速新增。",
                Margin = new Thickness(4, 12, 4, 12)
            });
            return;
        }

        foreach (var task in allFiltered.OrderBy(t => t.IsCompleted).ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue))
        {
            TaskListPanel.Children.Add(BuildTaskCard(task));
        }
    }

    private UIElement BuildTaskCard(TaskItem task)
    {
        var data = App.CurrentApp.DataService;
        var folderName = data.GetFolderName(task.FolderId);
        var metaParts = new List<string> { $"文件夹: {folderName}" };
        if (task.PlannedDate.HasValue)
        {
            metaParts.Add($"排期: {task.PlannedDate.Value.ToLocalTime():yyyy-MM-dd}");
        }
        if (task.Deadline.HasValue)
        {
            var overdueTag = !task.IsCompleted && task.Deadline.Value < DateTimeOffset.Now ? " [已逾期]" : "";
            metaParts.Add($"DDL: {task.Deadline.Value.ToLocalTime():yyyy-MM-dd HH:mm}{overdueTag}");
        }

        var checkBox = new CheckBox
        {
            IsChecked = task.IsCompleted,
            Content = task.Title,
            MinWidth = 0
        };
        checkBox.Click += (_, _) => data.ToggleTaskCompleted(task.Id, checkBox.IsChecked == true);

        var metaText = new TextBlock
        {
            Text = string.Join("  |  ", metaParts),
            FontSize = 12,
            Opacity = 0.75
        };

        var leftStack = new StackPanel { Spacing = 2 };
        leftStack.Children.Add(checkBox);
        leftStack.Children.Add(metaText);
        if (!string.IsNullOrWhiteSpace(task.Notes))
        {
            leftStack.Children.Add(new TextBlock
            {
                Text = $"备注：{task.Notes}",
                FontSize = 12,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap
            });
        }

        var focusBtn = new Button { Content = "设为专注" };
        focusBtn.Click += (_, _) => App.CurrentApp.MainWindow?.NavigateToFocusWithTask(task.Id);

        var editBtn = new Button { Content = "编辑" };
        editBtn.Click += async (_, _) => await ShowEditTaskDialogAsync(task);

        var deleteBtn = new Button { Content = "删除" };
        deleteBtn.Click += (_, _) => data.DeleteTask(task.Id);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        actions.Children.Add(focusBtn);
        actions.Children.Add(editBtn);
        actions.Children.Add(deleteBtn);

        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(leftStack, 0);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(leftStack);
        grid.Children.Add(actions);

        return new Border
        {
            BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10),
            Child = grid
        };
    }

    private void FilterAllButton_Click(object sender, RoutedEventArgs e)
    {
        _filterMode = FilterMode.All;
        _selectedFolderId = null;
        RefreshAll();
    }

    private void FilterTodayButton_Click(object sender, RoutedEventArgs e)
    {
        _filterMode = FilterMode.Today;
        _selectedFolderId = null;
        RefreshAll();
    }

    private void FilterDdlButton_Click(object sender, RoutedEventArgs e)
    {
        _filterMode = FilterMode.HasDeadline;
        _selectedFolderId = null;
        RefreshAll();
    }

    private void FolderListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFolderSelection) return;
        if (FolderListView.SelectedItem is ListViewItem item && item.Tag is Guid folderId)
        {
            _filterMode = FilterMode.Folder;
            _selectedFolderId = folderId;
            RefreshAll();
        }
    }

    private void ShowCompletedCheckBox_Changed(object sender, RoutedEventArgs e) => RefreshTaskList();

    private void AddFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var name = NewFolderNameBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;

        var created = App.CurrentApp.DataService.AddFolder(name);
        NewFolderNameBox.Text = string.Empty;
        _filterMode = FilterMode.Folder;
        _selectedFolderId = created.Id;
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
            Title = "重命名文件夹",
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
            _filterMode = FilterMode.All;
            _selectedFolderId = null;
            RefreshAll();
        }
    }

    private void AddTaskButton_Click(object sender, RoutedEventArgs e)
    {
        var title = NewTaskTitleBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            App.CurrentApp.MainWindow?.ShowBanner("提示", "请先输入任务标题。", InfoBarSeverity.Warning);
            return;
        }

        var folder = NewTaskFolderCombo.SelectedItem as FolderItem;
        DateTimeOffset? startDate = NewTaskStartPicker.Date;
        DateTimeOffset? plannedDate = NewTaskPlannedPicker.Date;
        DateTimeOffset? deadline = null;
        if (NewTaskDdlDatePicker.Date.HasValue)
        {
            var d = NewTaskDdlDatePicker.Date.Value.Date;
            deadline = new DateTimeOffset(d + NewTaskDdlTimePicker.Time);
        }

        App.CurrentApp.DataService.AddTask(
            title: title,
            folderId: folder?.Id,
            startDate: startDate,
            plannedDate: plannedDate,
            deadline: deadline,
            notes: NewTaskNotesBox.Text);

        NewTaskTitleBox.Text = string.Empty;
        NewTaskNotesBox.Text = string.Empty;
        NewTaskStartPicker.Date = null;
        NewTaskPlannedPicker.Date = null;
        NewTaskDdlDatePicker.Date = null;
    }

    private async Task ShowEditTaskDialogAsync(TaskItem task)
    {
        var data = App.CurrentApp.DataService;
        var titleBox = new TextBox { Header = "任务标题", Text = task.Title };
        var notesBox = new TextBox { Header = "备注", Text = task.Notes, AcceptsReturn = true };
        var folderCombo = new ComboBox
        {
            Header = "所属文件夹",
            ItemsSource = data.Store.Folders.OrderBy(f => f.SortOrder).ToList(),
            DisplayMemberPath = "Name",
            SelectedItem = data.Store.Folders.FirstOrDefault(f => f.Id == task.FolderId),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var startPicker = new CalendarDatePicker { Header = "开始日期", Date = task.StartDate };
        var plannedPicker = new CalendarDatePicker { Header = "时间轴排期日期", Date = task.PlannedDate };
        var ddlDatePicker = new CalendarDatePicker { Header = "Deadline 日期", Date = task.Deadline };
        var ddlTimePicker = new TimePicker
        {
            Header = "Deadline 时间",
            ClockIdentifier = "24HourClock",
            Time = task.Deadline?.LocalDateTime.TimeOfDay ?? new TimeSpan(23, 59, 0)
        };

        var panel = new StackPanel { Spacing = 8, MinWidth = 380 };
        panel.Children.Add(titleBox);
        panel.Children.Add(folderCombo);
        panel.Children.Add(startPicker);
        panel.Children.Add(plannedPicker);
        panel.Children.Add(ddlDatePicker);
        panel.Children.Add(ddlTimePicker);
        panel.Children.Add(notesBox);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "编辑任务",
            Content = new ScrollViewer { Content = panel, MaxHeight = 480 },
            PrimaryButtonText = "保存",
            CloseButtonText = "取消"
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(titleBox.Text))
        {
            task.Title = titleBox.Text.Trim();
            task.Notes = notesBox.Text?.Trim() ?? string.Empty;
            if (folderCombo.SelectedItem is FolderItem selectedFolder)
            {
                task.FolderId = selectedFolder.Id;
            }
            task.StartDate = startPicker.Date;
            task.PlannedDate = plannedPicker.Date;
            task.Deadline = ddlDatePicker.Date.HasValue
                ? new DateTimeOffset(ddlDatePicker.Date.Value.Date + ddlTimePicker.Time)
                : null;

            data.UpdateTask(task);
        }
    }
}
