using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Models;
using Windows.System;

namespace NanoNeuroSchedule.Controls;

public sealed partial class TaskDetailDrawer : UserControl
{
    private Guid? _taskId;
    private bool _suppressEvents;
    private bool _isEditingNotes;
    private bool _suppressNextNotesTap;

    public Guid? CurrentTaskId => _taskId;

    public event EventHandler? CloseRequested;

    public TaskDetailDrawer()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            App.CurrentApp.DataService.DataChanged += OnDataChanged;
            MotionHelper.AttachButtonPressFeedbackToTree(this);
        };
        Unloaded += (_, _) => App.CurrentApp.DataService.DataChanged -= OnDataChanged;
    }

    public void LoadTask(Guid taskId)
    {
        if (_taskId.HasValue && _taskId.Value != taskId)
        {
            SavePendingTextEdits();
        }
        _taskId = taskId;
        ExitNotesEditMode(renderCurrent: false);
        Refresh();
    }

    public void ClearTask()
    {
        SavePendingTextEdits();
        ExitNotesEditMode(renderCurrent: false);
        _taskId = null;
    }

    private void OnDataChanged(object? sender, EventArgs e)
    {
        if (_taskId.HasValue)
        {
            Refresh();
        }
    }

    public void Refresh()
    {
        if (!_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null)
        {
            _taskId = null;
            CloseRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        _suppressEvents = true;
        try
        {
            DetailCompletedCheck.IsChecked = task.IsCompleted;
            if (DetailTitleBox.FocusState == FocusState.Unfocused)
            {
                DetailTitleBox.Text = task.Title;
            }

            DetailStarIcon.Glyph = task.IsImportant ? "\uE735" : "\uE734";
            DetailStarIcon.Style = Ui.S(task.IsImportant ? "IconStarStyle" : "IconSecondaryStyle");
            DetailStarIcon.FontSize = 15;

            RefreshStepsPanel(task);

            var today = DateOnly.FromDateTime(DateTime.Now);
            bool inMyDay = task.PlannedDate.HasValue &&
                           DateOnly.FromDateTime(task.PlannedDate.Value.ToLocalTime().DateTime) == today;
            DetailMyDayToggle.IsOn = inMyDay;

            var folders = data.Store.Folders.OrderBy(f => f.SortOrder).ToList();
            DetailFolderCombo.Items.Clear();

            var noneItem = new ComboBoxItem
            {
                Content = new TextBlock { Text = "无列表", VerticalAlignment = VerticalAlignment.Center },
                Tag = Guid.Empty
            };
            DetailFolderCombo.Items.Add(noneItem);
            ComboBoxItem? selectedItem = !task.FolderId.HasValue ? noneItem : null;

            foreach (var f in folders)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(Ui.Dot(Ui.FolderColor(f), 8));
                row.Children.Add(new TextBlock { Text = f.Name, VerticalAlignment = VerticalAlignment.Center });
                var item = new ComboBoxItem { Content = row, Tag = f.Id };
                DetailFolderCombo.Items.Add(item);
                if (f.Id == task.FolderId) selectedItem = item;
            }
            DetailFolderCombo.SelectedItem = selectedItem ?? noneItem;

            DetailStartPicker.Date = task.StartDate;
            DetailStartTimePicker.Time = task.StartDate?.LocalDateTime.TimeOfDay ?? TimeSpan.Zero;
            DetailStartTimePicker.Visibility = task.StartDate.HasValue ? Visibility.Visible : Visibility.Collapsed;
            DetailPlannedPicker.Date = task.PlannedDate;
            DetailDdlDatePicker.Date = task.Deadline;
            DetailDdlTimePicker.Time = task.Deadline?.LocalDateTime.TimeOfDay ?? new TimeSpan(23, 59, 0);
            DetailDdlTimePicker.Visibility = task.Deadline.HasValue ? Visibility.Visible : Visibility.Collapsed;

            if (DetailEstimateBox.FocusState == FocusState.Unfocused)
            {
                DetailEstimateBox.Value = task.EstimatedDurationMinutes ?? double.NaN;
            }
            if (task.FocusedSeconds > 0 || task.EstimatedDurationMinutes.HasValue)
            {
                var actual = Ui.FormatFocusedSeconds(task.FocusedSeconds);
                if (task.EstimatedDurationMinutes is int estMins)
                {
                    var expected = Ui.FormatDurationMinutes(estMins);
                    DetailFocusProgressText.Text = task.IsFocusOvertime
                        ? $"已专注 {actual} / 预期 {expected}（已超 25%）"
                        : $"已专注 {actual} / 预期 {expected}";
                }
                else
                {
                    DetailFocusProgressText.Text = $"已累计专注 {actual}";
                }
                DetailFocusProgressText.Style = Ui.S(task.IsFocusOvertime ? "MetaDangerTextStyle" : "MetaTextStyle");
                DetailFocusProgressText.Visibility = Visibility.Visible;
            }
            else
            {
                DetailFocusProgressText.Visibility = Visibility.Collapsed;
            }

            if (!_isEditingNotes && DetailNotesBox.FocusState == FocusState.Unfocused)
            {
                DetailNotesBox.Text = Ui.NormalizeLineEndingsForTextBox(task.Notes);
                RenderNotesDisplay(task.Notes);
            }
            DetailCreatedText.Text = $"{task.CreatedAt.ToLocalTime():yyyy/M/d HH:mm}";
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void SavePendingTextEdits()
    {
        if (!_taskId.HasValue) return;
        SaveTitle();
        SaveNotes();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        SavePendingTextEdits();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void DetailCompletedCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || !_taskId.HasValue) return;
        TaskCompletionAnimator.HandleToggle(
            _taskId.Value,
            DetailCompletedCheck.IsChecked == true,
            DetailCompletedCheck,
            null,
            "TaskTitleStyle",
            "TaskTitleDoneStyle",
            null);
    }

    private void DetailStarButton_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || !_taskId.HasValue) return;
        App.CurrentApp.DataService.ToggleTaskImportant(_taskId.Value);
    }

    private void DetailTitleBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            SaveTitle();
        }
    }

    private void DetailTitleBox_LostFocus(object sender, RoutedEventArgs e) => SaveTitle();

    private void SaveTitle()
    {
        if (_suppressEvents || !_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        var text = DetailTitleBox.Text?.Trim();
        if (task is null || string.IsNullOrWhiteSpace(text) || task.Title == text) return;
        task.Title = text;
        data.UpdateTask(task);
    }

    private void DetailMyDayToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || !_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null) return;
        task.PlannedDate = DetailMyDayToggle.IsOn ? new DateTimeOffset(DateTime.Now.Date) : null;
        data.UpdateTask(task);
    }

    private void DetailFolderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || !_taskId.HasValue) return;
        if (DetailFolderCombo.SelectedItem is not ComboBoxItem item || item.Tag is not Guid tagId) return;
        Guid? nextFolderId = tagId == Guid.Empty ? null : tagId;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null || task.FolderId == nextFolderId) return;
        task.FolderId = nextFolderId;
        data.UpdateTask(task);
    }

    private void DetailStartPicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (_suppressEvents || !_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null) return;
        task.StartDate = args.NewDate.HasValue
            ? new DateTimeOffset(args.NewDate.Value.Date + DetailStartTimePicker.Time)
            : null;
        data.UpdateTask(task);
    }

    private void DetailStartTimePicker_TimeChanged(object? sender, TimePickerValueChangedEventArgs e)
    {
        if (_suppressEvents || !_taskId.HasValue || !DetailStartPicker.Date.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null) return;
        task.StartDate = new DateTimeOffset(DetailStartPicker.Date.Value.Date + e.NewTime);
        data.UpdateTask(task);
    }

    private void DetailClearStart_Click(object sender, RoutedEventArgs e)
    {
        if (!_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null) return;
        task.StartDate = null;
        data.UpdateTask(task);
    }

    private void DetailPlannedPicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (_suppressEvents || !_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null) return;
        task.PlannedDate = args.NewDate;
        data.UpdateTask(task);
    }

    private void DetailClearPlanned_Click(object sender, RoutedEventArgs e)
    {
        if (!_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null) return;
        task.PlannedDate = null;
        data.UpdateTask(task);
    }

    private void DetailDdlDatePicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (_suppressEvents || !_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null) return;
        task.Deadline = args.NewDate.HasValue
            ? new DateTimeOffset(args.NewDate.Value.Date + DetailDdlTimePicker.Time)
            : null;
        data.UpdateTask(task);
    }

    private void DetailDdlTimePicker_TimeChanged(object? sender, TimePickerValueChangedEventArgs e)
    {
        if (_suppressEvents || !_taskId.HasValue || !DetailDdlDatePicker.Date.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null) return;
        task.Deadline = new DateTimeOffset(DetailDdlDatePicker.Date.Value.Date + e.NewTime);
        data.UpdateTask(task);
    }

    private void DetailClearDdl_Click(object sender, RoutedEventArgs e)
    {
        if (!_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null) return;
        task.Deadline = null;
        data.UpdateTask(task);
    }

    private void DetailEstimateBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_suppressEvents || !_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null) return;

        int? nextEstimate = !double.IsNaN(args.NewValue) && args.NewValue >= 1
            ? Math.Clamp((int)Math.Round(args.NewValue), 1, 10080)
            : null;
        if (task.EstimatedDurationMinutes == nextEstimate) return;

        task.EstimatedDurationMinutes = nextEstimate;
        data.UpdateTask(task);
    }

    private void DetailClearEstimate_Click(object sender, RoutedEventArgs e)
    {
        if (!_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        if (task is null || !task.EstimatedDurationMinutes.HasValue) return;
        task.EstimatedDurationMinutes = null;
        data.UpdateTask(task);
    }

    private void DetailNotesBox_LostFocus(object sender, RoutedEventArgs e)
    {
        SaveNotes();
        ExitNotesEditMode(renderCurrent: true);
    }

    private void DetailNotesDisplayHost_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (_suppressNextNotesTap)
        {
            _suppressNextNotesTap = false;
            return;
        }
        if (Ui.IsControlKeyDown())
        {
            return;
        }
        EnterNotesEditMode();
    }

    private void EnterNotesEditMode()
    {
        if (_isEditingNotes || !_taskId.HasValue) return;
        _isEditingNotes = true;

        var task = App.CurrentApp.DataService.GetTaskById(_taskId.Value);
        if (task is not null)
        {
            DetailNotesBox.Text = Ui.NormalizeLineEndingsForTextBox(task.Notes);
        }

        DetailNotesDisplayHost.Visibility = Visibility.Collapsed;
        DetailNotesBox.Visibility = Visibility.Visible;
        DetailNotesBox.Focus(FocusState.Programmatic);
        DetailNotesBox.SelectionStart = DetailNotesBox.Text.Length;
    }

    private void ExitNotesEditMode(bool renderCurrent)
    {
        _isEditingNotes = false;
        DetailNotesBox.Visibility = Visibility.Collapsed;
        DetailNotesDisplayHost.Visibility = Visibility.Visible;
        if (renderCurrent)
        {
            RenderNotesDisplay(DetailNotesBox.Text);
        }
    }

    private void RenderNotesDisplay(string? rawNotes)
    {
        var normalized = Ui.NormalizeLineEndingsForStorage(rawNotes);
        if (string.IsNullOrEmpty(normalized))
        {
            DetailNotesDisplay.Blocks.Clear();
            DetailNotesDisplay.Visibility = Visibility.Collapsed;
            DetailNotesPlaceholder.Visibility = Visibility.Visible;
            DetailNotesLinkHint.Visibility = Visibility.Collapsed;
            return;
        }

        DetailNotesPlaceholder.Visibility = Visibility.Collapsed;
        DetailNotesDisplay.Visibility = Visibility.Visible;
        bool hasLinks = Ui.PopulateRichTextWithLinks(
            DetailNotesDisplay,
            normalized,
            uri =>
            {
                _suppressNextNotesTap = true;
                _ = Launcher.LaunchUriAsync(uri);
            },
            EnterNotesEditMode);
        DetailNotesLinkHint.Visibility = hasLinks ? Visibility.Visible : Visibility.Collapsed;
        FontHelper.ApplyCurrentFontTo(DetailNotesDisplay);
    }

    private void SaveNotes()
    {
        if (_suppressEvents || !_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        var notes = Ui.NormalizeLineEndingsForStorage(DetailNotesBox.Text);
        if (task is null || task.Notes == notes) return;
        task.Notes = notes;
        data.UpdateTask(task);
    }

    private void DetailFocusButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_taskId.HasValue) return;
        var id = _taskId.Value;
        CloseRequested?.Invoke(this, EventArgs.Empty);
        App.CurrentApp.MainWindow?.NavigateToFocusWithTask(id);
    }

    private void RefreshStepsPanel(TaskItem task)
    {
        DetailStepsPanel.Children.Clear();
        var steps = task.Steps ?? [];
        if (steps.Count == 0)
        {
            DetailStepsCountText.Text = string.Empty;
            return;
        }

        int doneCount = steps.Count(s => s.IsCompleted);
        DetailStepsCountText.Text = $"{doneCount}/{steps.Count}";

        var capturedTaskId = task.Id;

        foreach (var step in steps)
        {
            var capturedStepId = step.Id;

            var cb = Ui.RoundCheck(step.IsCompleted, isChecked =>
                App.CurrentApp.DataService.ToggleTaskStepCompleted(capturedTaskId, capturedStepId, isChecked), small: true);
            cb.VerticalAlignment = VerticalAlignment.Center;

            var stepBox = new TextBox
            {
                Style = Ui.S(step.IsCompleted ? "BorderlessDoneTextBoxStyle" : "BorderlessTextBoxStyle"),
                Text = step.Title,
                FontSize = 13,
                Padding = new Thickness(4, 3, 4, 3),
                VerticalAlignment = VerticalAlignment.Center
            };
            stepBox.Resources["TextControlBackground"] = Ui.TransparentBrush;
            stepBox.Resources["TextControlBackgroundPointerOver"] = Ui.TransparentBrush;
            stepBox.Resources["TextControlBackgroundFocused"] = Ui.TransparentBrush;
            stepBox.Resources["TextControlBorderThemeThickness"] = new Thickness(0);
            stepBox.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);

            stepBox.LostFocus += (_, _) =>
                App.CurrentApp.DataService.UpdateTaskStepTitle(capturedTaskId, capturedStepId, stepBox.Text);
            stepBox.KeyDown += (_, args) =>
            {
                if (args.Key == VirtualKey.Enter)
                {
                    App.CurrentApp.DataService.UpdateTaskStepTitle(capturedTaskId, capturedStepId, stepBox.Text);
                }
            };

            var deleteBtn = Ui.IconButton(
                "\uE711",
                "删除步骤",
                () => App.CurrentApp.DataService.DeleteTaskStep(capturedTaskId, capturedStepId),
                "IconSecondaryStyle",
                11);
            deleteBtn.Width = 24;
            deleteBtn.Height = 24;
            deleteBtn.Opacity = 0.65;

            var row = new Grid { ColumnSpacing = 6 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(cb, 0);
            Grid.SetColumn(stepBox, 1);
            Grid.SetColumn(deleteBtn, 2);
            row.Children.Add(cb);
            row.Children.Add(stepBox);
            row.Children.Add(deleteBtn);

            DetailStepsPanel.Children.Add(row);
        }
    }

    private void DetailAddStepBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            SubmitNewStep();
        }
    }

    private void DetailAddStepButton_Click(object sender, RoutedEventArgs e) => SubmitNewStep();

    private void SubmitNewStep()
    {
        if (!_taskId.HasValue) return;
        var title = DetailAddStepBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(title)) return;

        DetailAddStepBox.Text = string.Empty;
        App.CurrentApp.DataService.AddTaskStep(_taskId.Value, title);
        DetailAddStepBox.Focus(FocusState.Programmatic);
    }

    private void DetailDeleteConfirm_Click(object sender, RoutedEventArgs e)
    {
        DeleteTaskConfirmFlyout.Hide();
        if (!_taskId.HasValue) return;
        var id = _taskId.Value;
        _taskId = null;
        CloseRequested?.Invoke(this, EventArgs.Empty);
        App.CurrentApp.DataService.DeleteTask(id);
    }
}
