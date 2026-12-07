using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Models;
using Windows.ApplicationModel.DataTransfer;

namespace NanoNeuroSchedule.Helpers;

public sealed class TaskRowOptions
{
    public bool IsSelected { get; init; }
    public bool ShowFolderBadge { get; init; }
    public bool ShowStar { get; init; } = true;
    public bool ShowUnassignAction { get; init; }
    public bool ShowNotesIndicator { get; init; } = true;
    public bool EnableContextMenu { get; init; } = true;
    public bool CanDrag { get; init; } = true;
    public Action<TaskItem>? OnRowClicked { get; init; }
    public Action<TaskItem>? OnUnassign { get; init; }
    public Action<TaskItem>? OnDeleted { get; init; }
}

public static class TaskRowFactory
{
    public static event Action<TaskItem>? TaskDeletedForUndo;

    public static void NotifyTaskDeletedForUndo(TaskItem snapshot) => TaskDeletedForUndo?.Invoke(snapshot);
    public static Border BuildRow(TaskItem task, TaskRowOptions options)
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);

        var titleText = new TextBlock
        {
            Text = task.Title,
            Style = Ui.S(task.IsCompleted ? "TaskTitleDoneStyle" : "TaskTitleStyle")
        };

        Border? rowBorder = null;
        CheckBox checkBox = null!;
        checkBox = Ui.RoundCheck(task.IsCompleted, completed =>
            TaskCompletionAnimator.HandleToggle(
                task.Id,
                completed,
                checkBox,
                titleText,
                "TaskTitleStyle",
                "TaskTitleDoneStyle",
                rowBorder));
        AutomationProperties.SetName(checkBox, task.IsCompleted ? $"取消完成：{task.Title}" : $"完成任务：{task.Title}");

        var metaPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12
        };

        if (options.ShowFolderBadge)
        {
            var folder = data.GetFolderById(task.FolderId);
            if (folder is not null)
            {
                var folderBadge = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                folderBadge.Children.Add(Ui.Dot(Ui.FolderColor(folder), 8));
                folderBadge.Children.Add(new TextBlock
                {
                    Text = folder.Name,
                    Style = Ui.S("MetaTextStyle")
                });
                metaPanel.Children.Add(folderBadge);
            }
        }

        if (task.PlannedDate.HasValue)
        {
            var plannedDay = DateOnly.FromDateTime(task.PlannedDate.Value.ToLocalTime().DateTime);
            if (plannedDay == today)
            {
                metaPanel.Children.Add(Ui.IconText("\uE706", "我的一天", "MetaAccentTextStyle", "IconAccentStyle", 11));
            }
            else
            {
                metaPanel.Children.Add(Ui.IconText("\uE8BF", Ui.RelativeDateText(task.PlannedDate.Value), "MetaTextStyle", "IconSecondaryStyle", 11));
            }
        }

        if (task.Deadline.HasValue)
        {
            var urgency = Ui.DeadlineUrgency(task);
            var (textStyle, iconStyle) = urgency switch
            {
                "overdue" => ("MetaDangerTextStyle", "IconDangerStyle"),
                "soon" => ("MetaWarningTextStyle", "IconWarningStyle"),
                _ => ("MetaTextStyle", "IconSecondaryStyle")
            };
            metaPanel.Children.Add(Ui.IconText("\uE787", Ui.RelativeDateTimeText(task.Deadline.Value), textStyle, iconStyle, 11));
        }

        if (task.EstimatedDurationMinutes.HasValue || task.FocusedSeconds >= 60)
        {
            string durationLabel;
            if (task.EstimatedDurationMinutes is int estMins)
            {
                var estText = Ui.FormatDurationMinutes(estMins);
                durationLabel = task.FocusedSeconds >= 60
                    ? $"{Ui.FormatFocusedSeconds(task.FocusedSeconds)}/{estText}"
                    : $"预期 {estText}";
            }
            else
            {
                durationLabel = $"专注 {Ui.FormatFocusedSeconds(task.FocusedSeconds)}";
            }

            var (durTextStyle, durIconStyle) = task.IsFocusOvertime
                ? ("MetaDangerTextStyle", "IconDangerStyle")
                : ("MetaTextStyle", "IconSecondaryStyle");
            metaPanel.Children.Add(Ui.IconText("\uE916", durationLabel, durTextStyle, durIconStyle, 11));
        }

        if (options.ShowNotesIndicator && !string.IsNullOrWhiteSpace(task.Notes))
        {
            var noteIcon = Ui.Icon("\uE70B", "IconTertiaryStyle", 11);
            noteIcon.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(noteIcon, task.Notes);
            metaPanel.Children.Add(noteIcon);
        }

        if (task.Steps is { Count: > 0 })
        {
            int doneSteps = task.Steps.Count(s => s.IsCompleted);
            bool allStepsDone = doneSteps == task.Steps.Count;
            metaPanel.Children.Add(Ui.IconText(
                "\uE762",
                $"{doneSteps}/{task.Steps.Count}",
                allStepsDone ? "MetaSuccessTextStyle" : "MetaTextStyle",
                allStepsDone ? "IconSuccessStyle" : "IconSecondaryStyle",
                11));
        }

        var contentStack = new StackPanel
        {
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center
        };
        contentStack.Children.Add(titleText);
        if (metaPanel.Children.Count > 0)
        {
            contentStack.Children.Add(metaPanel);
        }

        // Hover actions
        var hoverActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0,
            IsHitTestVisible = false,
            OpacityTransition = MotionHelper.CreateOpacityTransition(140)
        };

        var focusBtn = Ui.IconButton(
            "\uE916",
            "开始专注",
            () => App.CurrentApp.MainWindow?.NavigateToFocusWithTask(task.Id),
            "IconFocusStyle",
            14);
        hoverActions.Children.Add(focusBtn);

        if (options.ShowUnassignAction && task.PlannedDate.HasValue)
        {
            var unassignBtn = Ui.IconButton(
                "\uE711",
                "移出这一天",
                () => options.OnUnassign?.Invoke(task),
                "IconSecondaryStyle",
                12);
            hoverActions.Children.Add(unassignBtn);
        }

        Button? starBtn = null;
        if (options.ShowStar)
        {
            starBtn = Ui.IconButton(
                task.IsImportant ? "\uE735" : "\uE734",
                task.IsImportant ? "取消重要" : "标记为重要",
                () => data.ToggleTaskImportant(task.Id),
                task.IsImportant ? "IconStarStyle" : "IconSecondaryStyle",
                14);
            starBtn.OpacityTransition = MotionHelper.CreateOpacityTransition(140);
            if (!task.IsImportant)
            {
                starBtn.Opacity = 0;
                starBtn.IsHitTestVisible = false;
            }
        }

        var rowGrid = new Grid { ColumnSpacing = 10 };
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (starBtn is not null)
        {
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        Grid.SetColumn(checkBox, 0);
        Grid.SetColumn(contentStack, 1);
        Grid.SetColumn(hoverActions, 2);
        rowGrid.Children.Add(checkBox);
        rowGrid.Children.Add(contentStack);
        rowGrid.Children.Add(hoverActions);

        if (starBtn is not null)
        {
            Grid.SetColumn(starBtn, 3);
            rowGrid.Children.Add(starBtn);
        }

        var border = new Border
        {
            Style = Ui.S(options.IsSelected ? "TaskRowSelectedStyle" : "TaskRowStyle"),
            BackgroundTransition = MotionHelper.CreateBrushTransition(120),
            Child = rowGrid,
            CanDrag = options.CanDrag
        };
        AutomationProperties.SetName(border, task.Title);
        rowBorder = border;
        MotionHelper.AttachPressFeedback(border, 0.99f);

        if (options.CanDrag)
        {
            border.DragStarting += (_, e) =>
            {
                e.Data.RequestedOperation = DataPackageOperation.Move;
                e.Data.Properties["TaskId"] = task.Id;
                e.Data.SetText(task.Title);
                MotionHelper.AnimateScale(border, MotionHelper.DragLiftScale, 120);
                border.Opacity = 0.85;
            };
            border.DropCompleted += (_, _) =>
            {
                MotionHelper.AnimateScale(border, 1.0f, 180);
                border.Opacity = 1.0;
            };
        }

        border.PointerEntered += (_, _) =>
        {
            if (!options.IsSelected)
            {
                border.Style = Ui.S("TaskRowHoverStyle");
            }
            hoverActions.Opacity = 1;
            hoverActions.IsHitTestVisible = true;
            if (starBtn is not null && !task.IsImportant)
            {
                starBtn.Opacity = 1;
                starBtn.IsHitTestVisible = true;
            }
        };

        border.PointerExited += (_, _) =>
        {
            if (!options.IsSelected)
            {
                border.Style = Ui.S("TaskRowStyle");
            }
            hoverActions.Opacity = 0;
            hoverActions.IsHitTestVisible = false;
            if (starBtn is not null && !task.IsImportant)
            {
                starBtn.Opacity = 0;
                starBtn.IsHitTestVisible = false;
            }
        };

        border.Tapped += (_, e) =>
        {
            if (IsInsideButtonBase(e.OriginalSource as DependencyObject, border)) return;
            if (options.OnRowClicked is not null)
            {
                options.OnRowClicked(task);
            }
            else
            {
                App.CurrentApp.MainWindow?.OpenTaskDetail(task.Id);
            }
        };

        if (options.EnableContextMenu)
        {
            var lazyFlyout = new MenuFlyout();
            lazyFlyout.Opening += (_, _) =>
            {
                lazyFlyout.Items.Clear();
                PopulateContextMenu(lazyFlyout, task, checkBox, titleText, border, options.OnDeleted);
            };
            border.ContextFlyout = lazyFlyout;
        }

        return border;
    }

    private static void PopulateContextMenu(
        MenuFlyout flyout,
        TaskItem task,
        CheckBox checkBox,
        TextBlock titleText,
        Border border,
        Action<TaskItem>? onDeleted)
    {
        var data = App.CurrentApp.DataService;
        var today = DateOnly.FromDateTime(DateTime.Now);
        bool inMyDay = task.PlannedDate.HasValue &&
                       DateOnly.FromDateTime(task.PlannedDate.Value.ToLocalTime().DateTime) == today;

        var toggleComplete = new MenuFlyoutItem
        {
            Text = task.IsCompleted ? "标记为未完成" : "标记为已完成",
            Icon = Ui.Icon("\uE73E")
        };
        toggleComplete.Click += (_, _) =>
        {
            var nextCompleted = !task.IsCompleted;
            checkBox.IsChecked = nextCompleted;
            TaskCompletionAnimator.HandleToggle(
                task.Id,
                nextCompleted,
                checkBox,
                titleText,
                "TaskTitleStyle",
                "TaskTitleDoneStyle",
                border);
        };
        flyout.Items.Add(toggleComplete);

        var toggleImportant = new MenuFlyoutItem
        {
            Text = task.IsImportant ? "取消重要标记" : "标记为重要",
            Icon = Ui.Icon(task.IsImportant ? "\uE734" : "\uE735")
        };
        toggleImportant.Click += (_, _) => data.ToggleTaskImportant(task.Id);
        flyout.Items.Add(toggleImportant);

        var toggleMyDay = new MenuFlyoutItem
        {
            Text = inMyDay ? "移出「我的一天」" : "添加到「我的一天」",
            Icon = Ui.Icon("\uE706")
        };
        toggleMyDay.Click += (_, _) =>
        {
            task.PlannedDate = inMyDay ? null : new DateTimeOffset(DateTime.Now.Date);
            data.UpdateTask(task);
        };
        flyout.Items.Add(toggleMyDay);

        var startFocus = new MenuFlyoutItem
        {
            Text = "开始专注",
            Icon = Ui.Icon("\uE916")
        };
        startFocus.Click += (_, _) => App.CurrentApp.MainWindow?.NavigateToFocusWithTask(task.Id);
        flyout.Items.Add(startFocus);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var moveSub = new MenuFlyoutSubItem
        {
            Text = "移动到列表",
            Icon = Ui.Icon("\uE8FD")
        };
        var noneItem = new MenuFlyoutItem
        {
            Text = "无列表",
            IsEnabled = task.FolderId.HasValue
        };
        noneItem.Click += (_, _) =>
        {
            task.FolderId = null;
            data.UpdateTask(task);
        };
        moveSub.Items.Add(noneItem);

        if (data.Store.Folders.Count > 0)
        {
            moveSub.Items.Add(new MenuFlyoutSeparator());
        }

        foreach (var folder in data.Store.Folders.OrderBy(f => f.SortOrder))
        {
            var capturedFolderId = folder.Id;
            var icon = new FontIcon
            {
                FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
                Glyph = "\uE8FD",
                Foreground = Ui.Brush(Ui.FolderColor(folder)),
                FontSize = 13
            };
            var moveItem = new MenuFlyoutItem
            {
                Text = folder.Name,
                Icon = icon,
                IsEnabled = folder.Id != task.FolderId
            };
            moveItem.Click += (_, _) =>
            {
                task.FolderId = capturedFolderId;
                data.UpdateTask(task);
            };
            moveSub.Items.Add(moveItem);
        }
        flyout.Items.Add(moveSub);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var deleteItem = new MenuFlyoutItem
        {
            Text = "删除任务",
            Icon = Ui.Icon("\uE74D", "IconDangerStyle")
        };
        deleteItem.Click += (_, _) =>
        {
            var snapshot = task;
            data.DeleteTask(task.Id);
            onDeleted?.Invoke(snapshot);
            TaskDeletedForUndo?.Invoke(snapshot);
        };
        flyout.Items.Add(deleteItem);
    }

    public static bool IsInsideButtonBase(DependencyObject? source, DependencyObject stopAt)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, stopAt))
        {
            if (current is ButtonBase) return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }
}
