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

public sealed partial class TasksPage : Page
{
    private enum SmartViewMode { MyDay, Important, All, Completed, Folder }

    private SmartViewMode _viewMode = SmartViewMode.All;
    private Guid? _selectedFolderId;
    private string _sortMode = "default";
    private string _searchKeyword = string.Empty;

    private readonly HashSet<string> _collapsedGroups = ["__completed__"];
    private bool _animateNextListRefresh;
    private bool _animateNewestTask;
    private Guid? _newlyAddedTaskId;

    private const int CompletedPageSize = 10;
    private int _completedVisibleCount = CompletedPageSize;
    private string _lastViewKey = string.Empty;

    private bool _eventsSubscribed;
    private bool _pressFeedbackAttached;
    private bool _needsRefresh = true;
    private long _lastRenderedDataVersion = -1;
    private Guid? _lastRenderedDetailTaskId;
    private DateOnly _lastRenderedDate;
    private int _lastMyDayPendingCount = -1;
    private DateOnly _myDayCelebratedDate;

    // Quick-add pending state
    private Guid? _quickAddFolderId;
    private DateTimeOffset? _quickAddDeadline;
    private DateTimeOffset? _quickAddPlannedDate;
    private int? _quickAddEstimatedMinutes;
    private readonly Ui.DoubleBackspaceDetacher _quickAddBackspaceDetacher = new();

    public TasksPage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        QuickDdlTimePicker.Time = new TimeSpan(23, 59, 0);

        Loaded += (_, _) =>
        {
            if (!_eventsSubscribed)
            {
                _eventsSubscribed = true;
                App.CurrentApp.DataService.DataChanged += OnDataChanged;
                if (App.CurrentApp.MainWindow is not null)
                {
                    App.CurrentApp.MainWindow.ActiveDetailTaskChanged += OnActiveDetailTaskChanged;
                    App.CurrentApp.MainWindow.CurrentDateChanged += OnCurrentDateChanged;
                }
            }
            if (!_pressFeedbackAttached)
            {
                _pressFeedbackAttached = true;
                MotionHelper.AttachButtonPressFeedbackToTree(this);
            }

            var data = App.CurrentApp.DataService;
            var today = DateOnly.FromDateTime(DateTime.Now);
            var activeDetailId = App.CurrentApp.MainWindow?.ActiveDetailTaskId;
            bool dirty = _needsRefresh ||
                         _lastRenderedDataVersion != data.DataVersion ||
                         _lastRenderedDetailTaskId != activeDetailId ||
                         _lastRenderedDate != today;
            if (dirty)
            {
                RefreshAll();
            }
        };
        Unloaded += (_, _) =>
        {
            if (_eventsSubscribed)
            {
                _eventsSubscribed = false;
                App.CurrentApp.DataService.DataChanged -= OnDataChanged;
                if (App.CurrentApp.MainWindow is not null)
                {
                    App.CurrentApp.MainWindow.ActiveDetailTaskChanged -= OnActiveDetailTaskChanged;
                    App.CurrentApp.MainWindow.CurrentDateChanged -= OnCurrentDateChanged;
                }
            }
            MotionHelper.StopAnimations(this);
        };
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

            _needsRefresh = true;
            if (IsLoaded)
            {
                RefreshAll();
            }
        }
    }

    private void OnDataChanged(object? sender, EventArgs e) => RefreshAll();

    private void OnActiveDetailTaskChanged(object? sender, Guid? e) => RefreshTaskList();

    private void OnCurrentDateChanged(object? sender, DateOnly today) => RefreshAll();

    private void RefreshAll()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);

        int myDayCount = 0;
        int importantCount = 0;
        int allCount = 0;
        int completedCount = 0;
        var folderPendingCounts = new Dictionary<Guid, int>();

        foreach (var task in data.Store.Tasks)
        {
            if (task.IsCompleted)
            {
                completedCount++;
                continue;
            }

            allCount++;
            if (task.IsImportant) importantCount++;
            if (task.IsAssignedToDate(today)) myDayCount++;
            if (task.FolderId.HasValue)
            {
                folderPendingCounts[task.FolderId.Value] =
                    folderPendingCounts.GetValueOrDefault(task.FolderId.Value) + 1;
            }
        }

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
            var pendingCount = folderPendingCounts.GetValueOrDefault(folder.Id);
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
                ContextFlyout = BuildFolderContextMenu(folder),
                CanDrag = true,
                AllowDrop = true
            };
            MotionHelper.AttachPressFeedback(btn, 0.98f);

            var capturedId = folder.Id;
            btn.Click += (_, _) =>
            {
                _viewMode = SmartViewMode.Folder;
                _selectedFolderId = capturedId;
                _quickAddFolderId = capturedId;
                _animateNextListRefresh = true;
                RefreshAll();
            };

            btn.DragStarting += (_, args) =>
            {
                args.Data.SetText($"folder:{capturedId}");
                args.Data.RequestedOperation = DataPackageOperation.Move;
            };
            btn.DragOver += (_, args) =>
            {
                bool hasTaskProp = args.DataView.Properties.ContainsKey("TaskId");
                if (!hasTaskProp && !args.DataView.Contains(StandardDataFormats.Text)) return;
                args.AcceptedOperation = DataPackageOperation.Move;
                btn.BorderBrush = Ui.Brush(Ui.IsCurrentThemeDark()
                    ? Windows.UI.Color.FromArgb(255, 0x7F, 0xA8, 0xDC)
                    : Windows.UI.Color.FromArgb(255, 0x2B, 0x6C, 0xB0));
                btn.BorderThickness = new Thickness(1.5);
            };
            btn.DragLeave += (_, _) =>
            {
                btn.ClearValue(Control.BorderBrushProperty);
                btn.ClearValue(Control.BorderThicknessProperty);
            };
            btn.Drop += async (_, args) =>
            {
                btn.ClearValue(Control.BorderBrushProperty);
                btn.ClearValue(Control.BorderThicknessProperty);

                if (args.DataView.Properties.TryGetValue("TaskId", out var propIdObj) && propIdObj is Guid propTaskId)
                {
                    var task = data.GetTaskById(propTaskId);
                    if (task is not null && task.FolderId != capturedId)
                    {
                        var prevFolderId = task.FolderId;
                        task.FolderId = capturedId;
                        data.UpdateTask(task);
                        App.CurrentApp.MainWindow?.ShowUndoToast(
                            $"已移至「{folder.Name}」",
                            () =>
                            {
                                var t = data.GetTaskById(propTaskId);
                                if (t is not null) { t.FolderId = prevFolderId; data.UpdateTask(t); }
                            });
                    }
                    return;
                }

                if (!args.DataView.Contains(StandardDataFormats.Text)) return;
                var payload = (await args.DataView.GetTextAsync())?.Trim();
                if (string.IsNullOrEmpty(payload)) return;

                if (payload.StartsWith("folder:", StringComparison.OrdinalIgnoreCase) &&
                    Guid.TryParse(payload[7..], out var srcFolderId) &&
                    srcFolderId != capturedId)
                {
                    data.ReorderFolder(srcFolderId, capturedId);
                }
                else if (payload.StartsWith("task:", StringComparison.OrdinalIgnoreCase) &&
                         Guid.TryParse(payload[5..], out var taskId))
                {
                    var task = data.GetTaskById(taskId);
                    if (task is not null && task.FolderId != capturedId)
                    {
                        var prevFolderId = task.FolderId;
                        task.FolderId = capturedId;
                        data.UpdateTask(task);
                        App.CurrentApp.MainWindow?.ShowUndoToast(
                            $"已移至「{folder.Name}」",
                            () =>
                            {
                                var t = data.GetTaskById(taskId);
                                if (t is not null) { t.FolderId = prevFolderId; data.UpdateTask(t); }
                            });
                    }
                }
            };

            FolderListPanel.Children.Add(btn);
        }

        FontHelper.ApplyCurrentFontTo(FolderListPanel);

        bool isFolderView = _viewMode == SmartViewMode.Folder && _selectedFolderId.HasValue;
        FolderMoreButton.Visibility = isFolderView ? Visibility.Visible : Visibility.Collapsed;

        QuickAddBar.Visibility = _viewMode == SmartViewMode.Completed ? Visibility.Collapsed : Visibility.Visible;
        if (_viewMode == SmartViewMode.Folder && _selectedFolderId.HasValue)
        {
            _quickAddFolderId = _selectedFolderId;
        }
        else if (_quickAddFolderId.HasValue && data.Store.Folders.All(f => f.Id != _quickAddFolderId.Value))
        {
            _quickAddFolderId = null;
        }
        RefreshQuickAddChips();
        RebuildQuickFolderFlyout();

        RefreshTaskList();
        _needsRefresh = false;
        _lastRenderedDataVersion = data.DataVersion;
        _lastRenderedDate = today;
    }

    private static void SetSmartButtonState(Button btn, Border indicator, bool active)
    {
        btn.Style = Ui.S(active ? "NavRowSelectedButtonStyle" : "NavRowButtonStyle");
        indicator.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
    }

    private MenuFlyout BuildFolderContextMenu(FolderItem folder)
    {
        var flyout = new MenuFlyout();
        var capturedFolder = folder;
        flyout.Opening += (_, _) =>
        {
            flyout.Items.Clear();
            PopulateFolderMenu(flyout, capturedFolder);
        };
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

        var renameItem = new MenuFlyoutItem { Text = "重命名", Icon = Ui.Icon("\uE8AC") };
        renameItem.Click += (_, _) => _ = ShowRenameFolderDialogAsync(capturedId);
        flyout.Items.Add(renameItem);

        var colorSub = new MenuFlyoutSubItem { Text = "颜色", Icon = Ui.Icon("\uE790") };
        for (int i = 0; i < Ui.FolderPalette.Length; i++)
        {
            int idx = i;
            var cItem = new MenuFlyoutItem
            {
                Text = Ui.FolderPaletteNames[idx],
                Icon = new FontIcon
                {
                    FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
                    Glyph = "\uE8FD",
                    Foreground = Ui.Brush(Ui.FolderPalette[idx]),
                    FontSize = 13
                }
            };
            cItem.Click += (_, _) => data.SetFolderColor(capturedId, idx);
            colorSub.Items.Add(cItem);
        }
        colorSub.Items.Add(new MenuFlyoutSeparator());
        var customColorItem = new MenuFlyoutItem { Text = "自定义 / 随机 (#HEX)...", Icon = Ui.Icon("\uE8B1") };
        customColorItem.Click += (_, _) => _ = ShowFolderColorDialogAsync(capturedId);
        colorSub.Items.Add(customColorItem);
        flyout.Items.Add(colorSub);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var deleteItem = new MenuFlyoutItem
        {
            Text = "删除列表",
            Icon = Ui.Icon("\uE74D", "IconDangerStyle"),
            IsEnabled = true
        };
        deleteItem.Click += (_, _) => _ = ShowDeleteFolderDialogAsync(capturedId);
        flyout.Items.Add(deleteItem);
    }

    private void RebuildQuickFolderFlyout()
    {
        var data = App.CurrentApp.DataService;
        QuickFolderOptionsPanel.Children.Clear();

        var noneBtn = new Button
        {
            Style = Ui.S("NavRowButtonStyle"),
            Content = new TextBlock { Text = "无列表", VerticalAlignment = VerticalAlignment.Center }
        };
        MotionHelper.AttachPressFeedback(noneBtn, 0.98f);
        noneBtn.Click += (_, _) =>
        {
            _quickAddFolderId = null;
            RefreshQuickAddChips();
            QuickFolderFlyout.Hide();
        };
        QuickFolderOptionsPanel.Children.Add(noneBtn);

        if (data.Store.Folders.Count > 0)
        {
            QuickFolderOptionsPanel.Children.Add(new Border
            {
                Style = Ui.S("DividerStyle"),
                Margin = new Thickness(4, 2, 4, 2)
            });
        }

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
            MotionHelper.AttachPressFeedback(btn, 0.98f);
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
        var folder = _quickAddFolderId.HasValue ? data.GetFolderById(_quickAddFolderId.Value) : null;
        if (folder is null)
        {
            QuickFolderDot.Visibility = Visibility.Collapsed;
            QuickFolderLabel.Text = "无列表";
            QuickFolderButton.Style = Ui.S("ChipButtonStyle");
        }
        else
        {
            QuickFolderDot.Visibility = Visibility.Visible;
            QuickFolderDot.Background = Ui.Brush(Ui.FolderColor(folder));
            QuickFolderLabel.Text = folder.Name;
            QuickFolderButton.Style = Ui.S("ChipAccentButtonStyle");
        }

        bool hasDdl = _quickAddDeadline.HasValue;
        QuickDdlButton.Style = Ui.S(hasDdl ? "ChipAccentButtonStyle" : "ChipButtonStyle");
        QuickDdlLabel.Text = hasDdl ? Ui.RelativeDateTimeText(_quickAddDeadline!.Value) : "截止";

        bool hasPlanned = _quickAddPlannedDate.HasValue;
        QuickPlannedButton.Style = Ui.S(hasPlanned ? "ChipAccentButtonStyle" : "ChipButtonStyle");
        QuickPlannedLabel.Text = hasPlanned ? Ui.RelativeDateText(_quickAddPlannedDate!.Value) : "排期";

        bool hasEstimate = _quickAddEstimatedMinutes is > 0;
        QuickEstimateButton.Style = Ui.S(hasEstimate ? "ChipAccentButtonStyle" : "ChipButtonStyle");
        QuickEstimateLabel.Text = hasEstimate ? Ui.FormatDurationMinutes(_quickAddEstimatedMinutes!.Value) : "预期用时";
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
            _ => source
        };
    }

    private void RefreshTaskList()
    {
        if (_animateNewestTask)
        {
            _animateNewestTask = false;
            _newlyAddedTaskId = App.CurrentApp.DataService.Store.Tasks.FirstOrDefault()?.Id;
        }
        else
        {
            _newlyAddedTaskId = null;
        }

        RefreshTaskListCore();
        _newlyAddedTaskId = null;
        _lastRenderedDetailTaskId = App.CurrentApp.MainWindow?.ActiveDetailTaskId;
        FontHelper.ApplyCurrentFontTo(TaskListPanel);

        if (_animateNextListRefresh)
        {
            _animateNextListRefresh = false;
            MotionHelper.PlaySlideFadeIn(TaskListPanel, offsetY: 12, durationMs: 170, fromOpacity: 0.35);
        }
    }

    private void RefreshTaskListCore()
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);
        ResetCompletedPagingIfViewChanged();
        TaskListPanel.Children.Clear();

        HeaderIcon.Visibility = Visibility.Visible;
        CurrentHeaderText.ClearValue(TextBlock.ForegroundProperty);

        if (_viewMode == SmartViewMode.All)
        {
            HeaderIcon.Glyph = "\uE8FD";
            HeaderIcon.Style = Ui.S("IconAccentStyle");
            HeaderIcon.FontSize = 22;
            CurrentHeaderText.Text = "全部";

            var pending = ApplySearchAndSort(data.Store.Tasks.Where(t => !t.IsCompleted)).ToList();
            if (pending.Count == 0)
            {
                TaskListPanel.Children.Add(Ui.BuildEmptyState("\uE8FD", "暂无任务"));
                return;
            }

            // Unassigned tasks appear directly with zero folder affiliation or group header
            foreach (var task in pending.Where(t => !t.FolderId.HasValue))
            {
                TaskListPanel.Children.Add(BuildTaskRow(task, showFolderBadge: false));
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
            HeaderIcon.Style = Ui.S("IconDoneStyle");
            HeaderIcon.FontSize = 22;
            CurrentHeaderText.Text = "已完成";

            var completed = ApplySearchAndSort(data.Store.Tasks.Where(t => t.IsCompleted))
                .OrderByDescending(t => t.CompletedAt ?? t.CreatedAt)
                .ToList();

            if (completed.Count == 0)
            {
                TaskListPanel.Children.Add(Ui.BuildEmptyState("\uE73E", "暂无已完成"));
                return;
            }

            int completedVisible = Math.Min(_completedVisibleCount, completed.Count);
            foreach (var task in completed.Take(completedVisible))
            {
                TaskListPanel.Children.Add(BuildTaskRow(task, showFolderBadge: true));
            }
            if (completed.Count > completedVisible)
            {
                TaskListPanel.Children.Add(BuildLoadMoreButton(completed.Count - completedVisible));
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
            if (important.Count == 0)
            {
                TaskListPanel.Children.Add(Ui.BuildEmptyState("\uE734", "暂无重要任务"));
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
            HeaderIcon.Style = Ui.S("IconAccentStyle");
            HeaderIcon.FontSize = 22;
            CurrentHeaderText.Text = "我的一天";

            var dayAll = data.Store.Tasks.Where(t => t.IsAssignedToDate(today)).ToList();
            var pending = ApplySearchAndSort(dayAll.Where(t => !t.IsCompleted)).ToList();
            var completed = dayAll.Where(t => t.IsCompleted).OrderByDescending(t => t.CompletedAt ?? t.CreatedAt).ToList();

            if (pending.Count == 0 && completed.Count == 0)
            {
                _lastMyDayPendingCount = 0;
                TaskListPanel.Children.Add(Ui.BuildEmptyState("\uE706", "今天还没有安排任务"));
                return;
            }

            if (pending.Count == 0 && completed.Count > 0)
            {
                // Restraint milestone celebration: soft glow ring + message + phase.wav
                bool justCleared = _lastMyDayPendingCount > 0 && _myDayCelebratedDate != today;
                if (justCleared)
                {
                    _myDayCelebratedDate = today;
                    App.CurrentApp.SoundService.PlayPhase();
                }

                var ringGrid = new Grid { Width = 44, Height = 44 };
                var ring = new ProgressRing
                {
                    Width = 44,
                    Height = 44,
                    IsIndeterminate = false,
                    Minimum = 0,
                    Maximum = 100,
                    Value = 100
                };
                ringGrid.Children.Add(ring);
                ringGrid.Children.Add(Ui.Icon("\uE73E", "IconAccentStyle", 18));

                var celebStack = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 14,
                    VerticalAlignment = VerticalAlignment.Center
                };
                celebStack.Children.Add(ringGrid);
                celebStack.Children.Add(new TextBlock
                {
                    Text = "今天清空了，休息一下吧",
                    Style = Ui.S("SubtitleTextStyle"),
                    VerticalAlignment = VerticalAlignment.Center
                });

                var celebCard = new Border
                {
                    Style = Ui.S("CardStyle"),
                    Padding = new Thickness(16, 14, 16, 14),
                    Child = celebStack
                };
                if (justCleared)
                {
                    MotionHelper.PlayGentleSlideFadeIn(celebCard, offsetY: 8);
                }
                TaskListPanel.Children.Add(celebCard);
            }
            _lastMyDayPendingCount = pending.Count;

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
        CurrentHeaderText.Text = folderName;
        CurrentHeaderText.Foreground = Ui.Brush(folderColor);

        var folderTasks = data.Store.Tasks.Where(t => t.FolderId == _selectedFolderId).ToList();
        var folderPending = ApplySearchAndSort(folderTasks.Where(t => !t.IsCompleted)).ToList();
        var folderCompleted = folderTasks.Where(t => t.IsCompleted).OrderByDescending(t => t.CompletedAt ?? t.CreatedAt).ToList();

        if (folderPending.Count == 0 && folderCompleted.Count == 0)
        {
            TaskListPanel.Children.Add(Ui.BuildEmptyState("\uE8FD", "空列表"));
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

        var chevron = Ui.Icon("\uE76C", "IconSecondaryStyle", 11);
        chevron.VerticalAlignment = VerticalAlignment.Center;
        MotionHelper.SetRotation(chevron, isCollapsed ? 0 : 90);
        chevron.Loaded += (_, _) =>
            MotionHelper.SetRotation(chevron, _collapsedGroups.Contains(key) ? 0 : 90);

        var headerRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerRow.Children.Add(chevron);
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
        MotionHelper.AttachPressFeedback(headerBtn, 0.98f);

        var bodyPanel = new StackPanel
        {
            Spacing = 6,
            Visibility = isCollapsed ? Visibility.Collapsed : Visibility.Visible
        };

        // The archived group is paged as well, otherwise expanding it would materialize every
        // completed row at once.
        bool isCompletedGroup = key == "__completed__";
        var visibleTasks = isCompletedGroup
            ? tasks.Take(Math.Min(_completedVisibleCount, tasks.Count)).ToList()
            : tasks;
        int hiddenTasks = tasks.Count - visibleTasks.Count;

        bool populated = false;
        void EnsureGroupPopulated()
        {
            if (populated) return;
            populated = true;
            foreach (var task in visibleTasks)
            {
                bodyPanel.Children.Add(BuildTaskRow(task, showFolderBadge));
            }
            if (hiddenTasks > 0)
            {
                bodyPanel.Children.Add(BuildLoadMoreButton(hiddenTasks));
            }
        }

        if (!isCollapsed)
        {
            EnsureGroupPopulated();
        }

        headerBtn.Click += (_, _) =>
        {
            bool nowCollapsed = _collapsedGroups.Add(key);
            if (!nowCollapsed)
            {
                _collapsedGroups.Remove(key);
            }

            MotionHelper.AnimateRotation(chevron, nowCollapsed ? 0 : 90, 160);
            if (!nowCollapsed)
            {
                bool wasPopulated = populated;
                EnsureGroupPopulated();
                if (!wasPopulated)
                {
                    FontHelper.ApplyCurrentFontTo(bodyPanel);
                }
                bodyPanel.Visibility = Visibility.Visible;
                MotionHelper.PlaySlideFadeIn(bodyPanel, offsetY: -6, durationMs: 150, fromOpacity: 0.0);
            }
            else
            {
                MotionHelper.PlaySlideFadeOut(
                    bodyPanel,
                    offsetY: -6,
                    durationMs: 140,
                    onCompleted: () =>
                    {
                        if (_collapsedGroups.Contains(key))
                        {
                            bodyPanel.Visibility = Visibility.Collapsed;
                        }
                    });
            }
        };

        TaskListPanel.Children.Add(headerBtn);
        TaskListPanel.Children.Add(bodyPanel);
    }

    private UIElement BuildTaskRow(TaskItem task, bool showFolderBadge)
    {
        var border = TaskRowFactory.BuildRow(task, new TaskRowOptions
        {
            IsSelected = App.CurrentApp.MainWindow?.ActiveDetailTaskId == task.Id,
            ShowFolderBadge = showFolderBadge,
            ShowStar = true,
            ShowNotesIndicator = true,
            EnableContextMenu = true,
            OnRowClicked = t => App.CurrentApp.MainWindow?.OpenTaskDetail(t.Id)
        });

        var capturedId = task.Id;

        // Insertion indicator: a 2px accent line on the edge the drop will land on, so manual
        // ordering reads as "insert here" instead of "repaint this row".
        var insertLine = new Border
        {
            Style = Ui.S("InsertIndicatorStyle"),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6, -1, 6, 0),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };

        var host = new Grid();
        host.Children.Add(border);
        host.Children.Add(insertLine);
        host.AllowDrop = true;
        border.AllowDrop = true;

        border.CanDrag = true;
        border.DragStarting += (_, args) =>
        {
            args.Data.SetText($"task:{capturedId}");
            args.Data.RequestedOperation = DataPackageOperation.Move;
        };

        bool insertAfter = false;
        host.DragOver += (_, args) =>
        {
            if (!args.DataView.Contains(StandardDataFormats.Text)) return;
            args.AcceptedOperation = DataPackageOperation.Move;
            args.DragUIOverride.IsCaptionVisible = true;
            args.DragUIOverride.Caption = "放到这里";

            insertAfter = args.GetPosition(host).Y > host.ActualHeight / 2;
            insertLine.VerticalAlignment = insertAfter ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            insertLine.Margin = insertAfter
                ? new Thickness(6, 0, 6, -1)
                : new Thickness(6, -1, 6, 0);
            insertLine.Visibility = Visibility.Visible;
        };
        host.DragLeave += (_, args) =>
        {
            // DragLeave bubbles from inner children; only hide the line when the pointer has
            // actually left this row.
            var p = args.GetPosition(host);
            if (p.X < 0 || p.Y < 0 || p.X > host.ActualWidth || p.Y > host.ActualHeight)
            {
                insertLine.Visibility = Visibility.Collapsed;
            }
        };
        host.Drop += async (_, args) =>
        {
            insertLine.Visibility = Visibility.Collapsed;
            if (!args.DataView.Contains(StandardDataFormats.Text)) return;
            var payload = (await args.DataView.GetTextAsync())?.Trim();
            if (string.IsNullOrEmpty(payload)) return;

            if (payload.StartsWith("task:", StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParse(payload[5..], out var srcTaskId) &&
                srcTaskId != capturedId)
            {
                if (_sortMode != "default")
                {
                    _sortMode = "default";
                    SortLabelText.Text = "默认排序";
                }
                // Pure reorder: dragging inside the list must never silently move the task
                // into another folder (use the context menu for that).
                App.CurrentApp.DataService.ReorderTask(srcTaskId, capturedId, insertAfter, syncFolder: false);
            }
        };

        if (_newlyAddedTaskId.HasValue && task.Id == _newlyAddedTaskId.Value)
        {
            MotionHelper.PlaySlideFadeIn(border, offsetY: -10, durationMs: 190, fromOpacity: 0.0);
        }

        return host;
    }

    /// <summary>
    /// Completed tasks render in pages of <see cref="CompletedPageSize"/> so a long archive does
    /// not inflate the visual tree on every refresh. "加载更多" appends the next page.
    /// </summary>
    private Button BuildLoadMoreButton(int remaining)
    {
        var btn = new Button
        {
            Style = Ui.S("GhostButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(8, 8, 8, 8),
            Margin = new Thickness(0, 4, 0, 0),
            Content = new TextBlock
            {
                Text = $"加载更多（剩余 {remaining}）",
                Style = Ui.S("MetaTextStyle")
            }
        };
        MotionHelper.AttachPressFeedback(btn, 0.98f);
        btn.Click += (_, _) =>
        {
            _completedVisibleCount += CompletedPageSize;
            RefreshTaskList();
        };
        return btn;
    }

    private void ResetCompletedPagingIfViewChanged()
    {
        string viewKey = $"{_viewMode}|{_selectedFolderId}|{_searchKeyword}";
        if (string.Equals(viewKey, _lastViewKey, StringComparison.Ordinal)) return;
        _lastViewKey = viewKey;
        _completedVisibleCount = CompletedPageSize;
    }

    private void SmartNav_DragOver(object sender, DragEventArgs e)
    {
        if (sender is Button btn && e.DataView.Contains(StandardDataFormats.Text))
        {
            e.AcceptedOperation = DataPackageOperation.Move;
            btn.BorderBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
            btn.BorderThickness = new Thickness(1.5);
        }
    }

    private void SmartNav_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is Button btn)
        {
            btn.ClearValue(Control.BorderBrushProperty);
            btn.ClearValue(Control.BorderThicknessProperty);
        }
    }

    private async void SmartNav_Drop(object sender, DragEventArgs e)
    {
        if (sender is not Button btn) return;
        btn.ClearValue(Control.BorderBrushProperty);
        btn.ClearValue(Control.BorderThicknessProperty);

        if (!e.DataView.Contains(StandardDataFormats.Text)) return;
        var payload = (await e.DataView.GetTextAsync())?.Trim();
        if (string.IsNullOrEmpty(payload) ||
            !payload.StartsWith("task:", StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParse(payload[5..], out var taskId))
        {
            return;
        }

        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(taskId);
        if (task is null) return;

        switch (btn.Tag as string)
        {
            case "myday":
                task.PlannedDate = new DateTimeOffset(DateTime.Now.Date.AddHours(9));
                data.UpdateTask(task);
                break;
            case "important":
                if (!task.IsImportant) data.ToggleTaskImportant(task.Id);
                break;
            case "all":
                if (task.FolderId.HasValue)
                {
                    task.FolderId = null;
                    data.UpdateTask(task);
                }
                break;
        }
    }

    // -------------------------------------------------------------------------
    // Sidebar Navigation & Folder Dialogs
    // -------------------------------------------------------------------------

    private void NavMyDayButton_Click(object sender, RoutedEventArgs e)
    {
        _viewMode = SmartViewMode.MyDay;
        _selectedFolderId = null;
        _quickAddFolderId = null;
        _animateNextListRefresh = true;
        RefreshAll();
    }

    private void NavImportantButton_Click(object sender, RoutedEventArgs e)
    {
        _viewMode = SmartViewMode.Important;
        _selectedFolderId = null;
        _quickAddFolderId = null;
        _animateNextListRefresh = true;
        RefreshAll();
    }

    private void NavAllButton_Click(object sender, RoutedEventArgs e)
    {
        _viewMode = SmartViewMode.All;
        _selectedFolderId = null;
        _quickAddFolderId = null;
        _animateNextListRefresh = true;
        RefreshAll();
    }

    private void NavCompletedButton_Click(object sender, RoutedEventArgs e)
    {
        _viewMode = SmartViewMode.Completed;
        _selectedFolderId = null;
        _animateNextListRefresh = true;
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
            _animateNextListRefresh = true;
            RefreshTaskList();
        }
    }

    private static StackPanel BuildFolderColorPicker(
        int initialColorIndex,
        string? initialCustomHex,
        out Func<(int ColorIndex, string? CustomHex)> getSelection)
    {
        int selectedColorIndex = initialColorIndex;
        string? customHex = !string.IsNullOrWhiteSpace(initialCustomHex) &&
                            Ui.TryParseHexColor(initialCustomHex, out var initColor)
            ? Ui.ColorToHex(initColor)
            : null;
        if (customHex is null && selectedColorIndex < 0)
        {
            customHex = Ui.GenerateRandomHexColor();
        }

        var swatchPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var swatchBorders = new List<Border>();

        var previewDot = Ui.Dot(
            customHex is not null && Ui.TryParseHexColor(customHex, out var c0)
                ? c0
                : Ui.FolderPalette[(selectedColorIndex >= 0 ? selectedColorIndex : 0) % Ui.FolderPalette.Length],
            22);

        var hexBox = new TextBox
        {
            Width = 118,
            MaxLength = 9,
            FontFamily = (FontFamily)Application.Current.Resources["MonoFontFamily"],
            PlaceholderText = "#RRGGBB",
            Text = customHex ?? Ui.ColorToHex(Ui.FolderPalette[(selectedColorIndex >= 0 ? selectedColorIndex : 0) % Ui.FolderPalette.Length])
        };

        bool suppressHexChanged = false;

        void RefreshSwatches()
        {
            for (int i = 0; i < swatchBorders.Count; i++)
            {
                swatchBorders[i].BorderThickness = new Thickness(customHex is null && i == selectedColorIndex ? 2.5 : 0);
            }

            if (customHex is not null && Ui.TryParseHexColor(customHex, out var parsed))
            {
                previewDot.Background = new SolidColorBrush(parsed);
            }
            else if (selectedColorIndex >= 0)
            {
                previewDot.Background = new SolidColorBrush(Ui.FolderPalette[selectedColorIndex % Ui.FolderPalette.Length]);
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
                customHex = null;
                suppressHexChanged = true;
                hexBox.Text = Ui.ColorToHex(Ui.FolderPalette[idx]);
                suppressHexChanged = false;
                RefreshSwatches();
            };
            swatchPanel.Children.Add(swatchBtn);
        }

        hexBox.TextChanged += (_, _) =>
        {
            if (suppressHexChanged) return;
            if (Ui.TryParseHexColor(hexBox.Text, out var parsed))
            {
                selectedColorIndex = -1;
                customHex = Ui.ColorToHex(parsed);
                RefreshSwatches();
            }
        };

        var randomBtn = new Button
        {
            Style = Ui.S("ChipButtonStyle"),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Children =
                {
                    Ui.Icon("\uE8B1", "IconSecondaryStyle", 12),
                    new TextBlock { Text = "随机", VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        randomBtn.Click += (_, _) =>
        {
            var generated = Ui.GenerateRandomHexColor();
            selectedColorIndex = -1;
            customHex = generated;
            suppressHexChanged = true;
            hexBox.Text = generated;
            suppressHexChanged = false;
            RefreshSwatches();
        };

        var hexRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };
        hexRow.Children.Add(previewDot);
        hexRow.Children.Add(hexBox);
        hexRow.Children.Add(randomBtn);

        RefreshSwatches();

        var container = new StackPanel { Spacing = 10 };
        container.Children.Add(swatchPanel);
        container.Children.Add(hexRow);

        getSelection = () => (selectedColorIndex, customHex);
        return container;
    }

    private async void NewFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox { PlaceholderText = "列表名称" };
        var picker = BuildFolderColorPicker(-1, Ui.GenerateRandomHexColor(), out var getColor);

        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(nameBox);
        body.Children.Add(picker);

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
            var (colorIndex, customHex) = getColor();
            var created = App.CurrentApp.DataService.AddFolder(nameBox.Text.Trim(), colorIndex, customHex);
            _viewMode = SmartViewMode.Folder;
            _selectedFolderId = created.Id;
            _quickAddFolderId = created.Id;
            RefreshAll();
        }
    }

    private async Task ShowFolderColorDialogAsync(Guid folderId)
    {
        var folder = App.CurrentApp.DataService.GetFolderById(folderId);
        if (folder is null) return;

        var picker = BuildFolderColorPicker(folder.ColorIndex, folder.CustomColorHex, out var getColor);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"颜色 · {folder.Name}",
            Content = picker,
            PrimaryButtonText = "应用",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            var (colorIndex, customHex) = getColor();
            App.CurrentApp.DataService.SetFolderColor(folderId, colorIndex, customHex);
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
        var folder = data.GetFolderById(folderId);
        if (folder is null) return;

        int taskCount = data.Store.Tasks.Count(t => t.FolderId == folderId);
        var message = taskCount > 0
            ? $"{taskCount} 个任务将移至「全部」且无列表归属。"
            : $"删除「{folder.Name}」？";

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

    private void ShowQuickAddChipsRow()
    {
        if (QuickAddChipsRow.Visibility == Visibility.Visible) return;
        QuickAddChipsRow.Visibility = Visibility.Visible;
        MotionHelper.PlaySlideFadeIn(QuickAddChipsRow, offsetY: 8, durationMs: 160, fromOpacity: 0.0);
    }

    private void QuickAddTitleBox_GotFocus(object sender, RoutedEventArgs e) =>
        ShowQuickAddChipsRow();

    private void QuickAddTitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!string.IsNullOrEmpty(QuickAddTitleBox.Text))
        {
            ShowQuickAddChipsRow();
            _quickAddBackspaceDetacher.Reset();
        }

        if (Ui.TryMatchFolderPrefix(QuickAddTitleBox.Text, out var matched, out _) && matched is not null)
        {
            QuickFolderTabHintDot.Background = new SolidColorBrush(Ui.FolderColor(matched));
            QuickFolderTabHintText.Text = $"Tab → {matched.Name}";
            QuickFolderTabHint.Visibility = Visibility.Visible;
        }
        else
        {
            QuickFolderTabHint.Visibility = Visibility.Collapsed;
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

    private void QuickEstimatePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag as string, out var mins) && mins > 0)
        {
            _quickAddEstimatedMinutes = mins;
            QuickEstimateMinutesBox.Value = mins;
            RefreshQuickAddChips();
            QuickEstimateFlyout.Hide();
        }
    }

    private void QuickEstimateClear_Click(object sender, RoutedEventArgs e)
    {
        _quickAddEstimatedMinutes = null;
        QuickEstimateMinutesBox.Value = double.NaN;
        RefreshQuickAddChips();
        QuickEstimateFlyout.Hide();
    }

    private void QuickEstimateApply_Click(object sender, RoutedEventArgs e)
    {
        var raw = QuickEstimateMinutesBox.Value;
        _quickAddEstimatedMinutes = !double.IsNaN(raw) && raw >= 1
            ? Math.Clamp((int)Math.Round(raw), 1, 10080)
            : null;
        RefreshQuickAddChips();
        QuickEstimateFlyout.Hide();
    }

    private bool ApplyQuickFolderPrefixMatch()
    {
        if (!Ui.TryMatchFolderPrefix(QuickAddTitleBox.Text, out var matched, out var remainder) || matched is null)
        {
            return false;
        }

        _quickAddFolderId = matched.Id;
        QuickAddTitleBox.Text = remainder;
        QuickAddTitleBox.SelectionStart = remainder.Length;
        ShowQuickAddChipsRow();
        QuickFolderTabHint.Visibility = Visibility.Collapsed;
        _quickAddBackspaceDetacher.Reset();
        RefreshQuickAddChips();
        return true;
    }

    private void QuickFolderTabHint_Click(object sender, RoutedEventArgs e)
    {
        ApplyQuickFolderPrefixMatch();
        QuickAddTitleBox.Focus(FocusState.Programmatic);
        QuickAddTitleBox.SelectionStart = QuickAddTitleBox.Text?.Length ?? 0;
    }

    private void QuickAddTitleBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var effectiveKey = e.Key == VirtualKey.Back || e.OriginalKey == VirtualKey.Back
            ? VirtualKey.Back
            : e.Key;
        if (_quickAddBackspaceDetacher.ShouldDetach(effectiveKey, QuickAddTitleBox.Text, _quickAddFolderId.HasValue))
        {
            e.Handled = true;
            _quickAddFolderId = null;
            RefreshQuickAddChips();
            return;
        }

        if (e.Key != VirtualKey.Tab && e.OriginalKey != VirtualKey.Tab) return;
        if (ApplyQuickFolderPrefixMatch())
        {
            e.Handled = true;
        }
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

        _animateNewestTask = true;
        App.CurrentApp.DataService.AddTask(
            title: title,
            folderId: _quickAddFolderId,
            plannedDate: planned,
            deadline: _quickAddDeadline,
            isImportant: _viewMode == SmartViewMode.Important,
            estimatedDurationMinutes: _quickAddEstimatedMinutes);

        QuickAddTitleBox.Text = string.Empty;
        QuickFolderTabHint.Visibility = Visibility.Collapsed;
        _quickAddBackspaceDetacher.Reset();
        _quickAddDeadline = null;
        _quickAddPlannedDate = null;
        _quickAddEstimatedMinutes = null;
        QuickDdlDatePicker.Date = null;
        QuickPlannedDatePicker.Date = null;
        QuickEstimateMinutesBox.Value = double.NaN;
        RefreshQuickAddChips();
    }
}
