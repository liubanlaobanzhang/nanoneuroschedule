using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using NanoNeuroSchedule.Helpers;
using Windows.System;

namespace NanoNeuroSchedule.Controls;

public sealed partial class TaskDetailDrawer : UserControl
{
    private Guid? _taskId;
    private bool _suppressEvents;

    public Guid? CurrentTaskId => _taskId;

    public event EventHandler? CloseRequested;

    public TaskDetailDrawer()
    {
        InitializeComponent();
        Loaded += (_, _) => App.CurrentApp.DataService.DataChanged += OnDataChanged;
        Unloaded += (_, _) => App.CurrentApp.DataService.DataChanged -= OnDataChanged;
    }

    public void LoadTask(Guid taskId)
    {
        _taskId = taskId;
        Refresh();
    }

    public void ClearTask()
    {
        SavePendingTextEdits();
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
            DetailPlannedPicker.Date = task.PlannedDate;
            DetailDdlDatePicker.Date = task.Deadline;
            DetailDdlTimePicker.Time = task.Deadline?.LocalDateTime.TimeOfDay ?? new TimeSpan(23, 59, 0);
            DetailDdlTimePicker.Visibility = task.Deadline.HasValue ? Visibility.Visible : Visibility.Collapsed;

            if (DetailNotesBox.FocusState == FocusState.Unfocused)
            {
                DetailNotesBox.Text = task.Notes;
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
        task.StartDate = args.NewDate;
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

    private void DetailNotesBox_LostFocus(object sender, RoutedEventArgs e) => SaveNotes();

    private void SaveNotes()
    {
        if (_suppressEvents || !_taskId.HasValue) return;
        var data = App.CurrentApp.DataService;
        var task = data.GetTaskById(_taskId.Value);
        var notes = DetailNotesBox.Text?.Trim() ?? string.Empty;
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
