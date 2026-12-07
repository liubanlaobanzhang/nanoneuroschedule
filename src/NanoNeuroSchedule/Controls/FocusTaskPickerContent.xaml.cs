using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;
using Windows.System;

namespace NanoNeuroSchedule.Controls;

public sealed partial class FocusTaskPickerContent : UserControl
{
    private enum PickerFilterMode { All, Today, Important, Folder }

    private PickerFilterMode _filterMode = PickerFilterMode.All;
    private Guid? _selectedFolderId;
    private Guid? _currentTaskId;
    private string _searchKeyword = string.Empty;
    private bool _suppressSearchEvent;

    private readonly List<Guid> _visibleTaskIds = [];
    private readonly List<Button> _visibleRowButtons = [];
    private int _highlightedIndex;

    public event EventHandler<Guid?>? TaskSelected;
    public event EventHandler? CloseRequested;

    public FocusTaskPickerContent()
    {
        InitializeComponent();
        Loaded += (_, _) => MotionHelper.AttachButtonPressFeedbackToTree(this);
    }

    public void Prepare(Guid? currentTaskId)
    {
        _currentTaskId = currentTaskId;
        _filterMode = PickerFilterMode.All;
        _selectedFolderId = null;
        _searchKeyword = string.Empty;

        _suppressSearchEvent = true;
        try
        {
            SearchBox.Text = string.Empty;
        }
        finally
        {
            _suppressSearchEvent = false;
        }

        ClearSearchButton.Visibility = Visibility.Collapsed;
        FooterPanel.Visibility = currentTaskId.HasValue ? Visibility.Visible : Visibility.Collapsed;

        UpdateFilterPillsUi();
        RebuildTaskList();
        FontHelper.ApplyCurrentFontTo(this);
        MotionHelper.AttachButtonPressFeedbackToTree(this);
    }

    public void FocusSearchBox()
    {
        SearchBox.Focus(FocusState.Programmatic);
        SearchBox.SelectionStart = SearchBox.Text?.Length ?? 0;
    }

    private void UpdateFilterPillsUi()
    {
        FilterAllButton.Style = Ui.S(_filterMode == PickerFilterMode.All ? "ChipAccentButtonStyle" : "ChipButtonStyle");
        FilterTodayButton.Style = Ui.S(_filterMode == PickerFilterMode.Today ? "ChipAccentButtonStyle" : "ChipButtonStyle");
        FilterImportantButton.Style = Ui.S(_filterMode == PickerFilterMode.Important ? "ChipAccentButtonStyle" : "ChipButtonStyle");

        var selectedFolder = _filterMode == PickerFilterMode.Folder && _selectedFolderId.HasValue
            ? App.CurrentApp.DataService.GetFolderById(_selectedFolderId.Value)
            : null;

        if (selectedFolder is not null)
        {
            FilterFolderButton.Style = Ui.S("ChipAccentButtonStyle");
            FilterFolderDot.Background = Ui.Brush(Ui.FolderColor(selectedFolder));
            FilterFolderDot.Visibility = Visibility.Visible;
            FilterFolderText.Text = selectedFolder.Name;
        }
        else
        {
            FilterFolderButton.Style = Ui.S("ChipButtonStyle");
            FilterFolderDot.Visibility = Visibility.Collapsed;
            FilterFolderText.Text = "列表";
        }
    }

    private void RebuildTaskList()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var now = DateTimeOffset.Now;
        var urgentThreshold = now.AddHours(24);
        var kw = _searchKeyword.Trim();
        bool hasSearch = !string.IsNullOrEmpty(kw);

        IEnumerable<TaskItem> query = data.Store.Tasks.Where(t => !t.IsCompleted);

        if (hasSearch)
        {
            query = query.Where(t =>
            {
                if (t.Title.Contains(kw, StringComparison.OrdinalIgnoreCase)) return true;
                var folderName = data.GetFolderName(t.FolderId);
                return !string.IsNullOrEmpty(folderName) &&
                       folderName.Contains(kw, StringComparison.OrdinalIgnoreCase);
            });
        }
        else
        {
            query = _filterMode switch
            {
                PickerFilterMode.Today => query.Where(t => t.IsAssignedToDate(today)),
                PickerFilterMode.Important => query.Where(t => t.IsImportant),
                PickerFilterMode.Folder => query.Where(t => t.FolderId == _selectedFolderId),
                _ => query
            };
        }

        var candidates = query
            .OrderByDescending(t => t.IsAssignedToDate(today))
            .ThenByDescending(t => t.Deadline.HasValue && t.Deadline.Value <= urgentThreshold)
            .ThenByDescending(t => t.IsImportant)
            .ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue)
            .ThenByDescending(t => t.CreatedAt)
            .ToList();

        TaskItemsPanel.Children.Clear();
        _visibleTaskIds.Clear();
        _visibleRowButtons.Clear();
        _highlightedIndex = 0;

        if (candidates.Count == 0)
        {
            TaskItemsPanel.Children.Add(new TextBlock
            {
                Text = hasSearch ? "没有匹配的待办任务" : "暂无可选待办任务",
                Style = Ui.S("EmptyStateTextStyle"),
                Margin = new Thickness(0, 24, 0, 24)
            });
            return;
        }

        for (int i = 0; i < candidates.Count; i++)
        {
            var task = candidates[i];
            var rowBtn = BuildCandidateRow(task, today, isHighlighted: i == 0);
            _visibleTaskIds.Add(task.Id);
            _visibleRowButtons.Add(rowBtn);
            TaskItemsPanel.Children.Add(rowBtn);
        }

        FontHelper.ApplyCurrentFontTo(TaskItemsPanel);
    }

    private Button BuildCandidateRow(TaskItem task, DateOnly today, bool isHighlighted)
    {
        var data = App.CurrentApp.DataService;
        var folder = data.GetFolderById(task.FolderId);
        bool isCurrent = _currentTaskId == task.Id;

        var dot = Ui.Dot(folder is not null ? Ui.FolderColor(folder) : Ui.UnassignedDotColor, 8);
        dot.Margin = new Thickness(0, 4, 0, 0);
        dot.VerticalAlignment = VerticalAlignment.Top;

        var titleText = new TextBlock
        {
            Text = task.Title,
            Style = Ui.S("TaskTitleStyle"),
            FontSize = 13
        };

        var metaPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8
        };

        if (task.IsAssignedToDate(today))
        {
            metaPanel.Children.Add(new TextBlock
            {
                Text = "今日",
                Style = Ui.S("MetaAccentTextStyle"),
                FontSize = 11
            });
        }
        if (folder is not null)
        {
            metaPanel.Children.Add(new TextBlock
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
            metaPanel.Children.Add(new TextBlock
            {
                Text = Ui.RelativeDateTimeText(task.Deadline.Value),
                Style = Ui.S(ddlStyle),
                FontSize = 11
            });
        }
        if (task.IsImportant)
        {
            var star = Ui.Icon("\uE735", "IconStarStyle", 10);
            star.VerticalAlignment = VerticalAlignment.Center;
            metaPanel.Children.Add(star);
        }

        var textStack = new StackPanel { Spacing = 2 };
        textStack.Children.Add(titleText);
        if (metaPanel.Children.Count > 0)
        {
            textStack.Children.Add(metaPanel);
        }

        var grid = new Grid { ColumnSpacing = 9 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(dot, 0);
        Grid.SetColumn(textStack, 1);
        grid.Children.Add(dot);
        grid.Children.Add(textStack);

        if (isCurrent)
        {
            var check = Ui.Icon("\uE73E", "IconAccentStyle", 12);
            check.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(check, 2);
            grid.Children.Add(check);
        }

        var btn = new Button
        {
            Style = Ui.S(isHighlighted ? "NavRowSelectedButtonStyle" : "GhostButtonStyle"),
            MinHeight = 0,
            Padding = new Thickness(8, 7, 8, 7),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = grid
        };
        MotionHelper.AttachPressFeedback(btn, 0.985f);

        var capturedId = task.Id;
        btn.PointerEntered += (_, _) =>
        {
            int idx = _visibleRowButtons.IndexOf(btn);
            if (idx >= 0 && idx != _highlightedIndex)
            {
                SetHighlightedIndex(idx, bringIntoView: false);
            }
        };
        btn.Click += (_, _) => TaskSelected?.Invoke(this, capturedId);
        return btn;
    }

    private void SetHighlightedIndex(int newIndex, bool bringIntoView)
    {
        if (_visibleRowButtons.Count == 0) return;
        int clamped = Math.Clamp(newIndex, 0, _visibleRowButtons.Count - 1);

        if (_highlightedIndex >= 0 && _highlightedIndex < _visibleRowButtons.Count)
        {
            _visibleRowButtons[_highlightedIndex].Style = Ui.S("GhostButtonStyle");
        }

        _highlightedIndex = clamped;
        var target = _visibleRowButtons[clamped];
        target.Style = Ui.S("NavRowSelectedButtonStyle");
        if (bringIntoView)
        {
            target.StartBringIntoView();
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSearchEvent) return;
        _searchKeyword = SearchBox.Text ?? string.Empty;
        ClearSearchButton.Visibility = string.IsNullOrEmpty(_searchKeyword) ? Visibility.Collapsed : Visibility.Visible;
        RebuildTaskList();
    }

    private void ClearSearchButton_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        FocusSearchBox();
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Down)
        {
            if (_visibleRowButtons.Count > 0)
            {
                SetHighlightedIndex(_highlightedIndex + 1, bringIntoView: true);
            }
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Up)
        {
            if (_visibleRowButtons.Count > 0)
            {
                SetHighlightedIndex(_highlightedIndex - 1, bringIntoView: true);
            }
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Enter)
        {
            if (_visibleTaskIds.Count > 0)
            {
                int idx = Math.Clamp(_highlightedIndex, 0, _visibleTaskIds.Count - 1);
                TaskSelected?.Invoke(this, _visibleTaskIds[idx]);
                e.Handled = true;
            }
        }
        else if (e.Key == VirtualKey.Escape)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    private void FilterAllButton_Click(object sender, RoutedEventArgs e)
    {
        _filterMode = PickerFilterMode.All;
        _selectedFolderId = null;
        UpdateFilterPillsUi();
        RebuildTaskList();
        FocusSearchBox();
    }

    private void FilterTodayButton_Click(object sender, RoutedEventArgs e)
    {
        _filterMode = PickerFilterMode.Today;
        _selectedFolderId = null;
        UpdateFilterPillsUi();
        RebuildTaskList();
        FocusSearchBox();
    }

    private void FilterImportantButton_Click(object sender, RoutedEventArgs e)
    {
        _filterMode = PickerFilterMode.Important;
        _selectedFolderId = null;
        UpdateFilterPillsUi();
        RebuildTaskList();
        FocusSearchBox();
    }

    private void FolderFilterFlyout_Opening(object? sender, object e)
    {
        FolderFilterFlyout.Items.Clear();

        var allItem = new MenuFlyoutItem { Text = "全部列表" };
        allItem.Click += (_, _) =>
        {
            _filterMode = PickerFilterMode.All;
            _selectedFolderId = null;
            UpdateFilterPillsUi();
            RebuildTaskList();
            FocusSearchBox();
        };
        FolderFilterFlyout.Items.Add(allItem);

        var folders = App.CurrentApp.DataService.Store.Folders.OrderBy(f => f.SortOrder).ToList();
        if (folders.Count > 0)
        {
            FolderFilterFlyout.Items.Add(new MenuFlyoutSeparator());
        }

        foreach (var folder in folders)
        {
            var capturedId = folder.Id;
            var icon = new FontIcon
            {
                FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
                Glyph = "\uE8FD",
                Foreground = Ui.Brush(Ui.FolderColor(folder)),
                FontSize = 13
            };
            var item = new MenuFlyoutItem
            {
                Text = folder.Name,
                Icon = icon
            };
            item.Click += (_, _) =>
            {
                _filterMode = PickerFilterMode.Folder;
                _selectedFolderId = capturedId;
                UpdateFilterPillsUi();
                RebuildTaskList();
                FocusSearchBox();
            };
            FolderFilterFlyout.Items.Add(item);
        }
    }

    private void UnbindButton_Click(object sender, RoutedEventArgs e)
    {
        TaskSelected?.Invoke(this, null);
    }
}
