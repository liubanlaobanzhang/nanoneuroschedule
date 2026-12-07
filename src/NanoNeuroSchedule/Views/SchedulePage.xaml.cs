using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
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
    private bool _isYesterdayFolderExpanded;
    private Guid? _dayQuickFolderId;
    private Guid? _backlogQuickFolderId;
    private readonly Ui.DoubleBackspaceDetacher _dayQuickBackspaceDetacher = new();
    private readonly Ui.DoubleBackspaceDetacher _backlogQuickBackspaceDetacher = new();
    private readonly Dictionary<DateOnly, List<TaskItem>> _weekTasksByDay = new();

    private static readonly SolidColorBrush FocusTaskBorderBrush = new(Windows.UI.Color.FromArgb(0xFF, 0xF2, 0x6B, 0x4F));

    private int _lastSelectedDayIndex = -1;
    private Guid? _lastFocusTaskId;
    private Storyboard? _weekSelectionStoryboard;
    private Storyboard? _weekSlideStoryboard;
    private Storyboard? _agendaTransitionStoryboard;
    private Storyboard? _backlogStoryboard;
    private int _backlogAnimToken;
    private bool _isBacklogAnimating;
    private const double BacklogRailWidth = 280;
    private Storyboard? _progressStoryboard;
    private int _progressAnimToken;
    private DateOnly? _lastProgressDate;
    private DateOnly? _justDroppedDay;

    private bool _eventsSubscribed;
    private bool _pressFeedbackAttached;
    private bool _needsRefresh = true;
    private long _lastRenderedDataVersion = -1;
    private Guid? _lastRenderedDetailTaskId;
    private DateOnly _lastRenderedDate;

    public SchedulePage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        _weekStartDate = GetMonday(_selectedDate);

        Loaded += (_, _) =>
        {
            if (!_eventsSubscribed)
            {
                _eventsSubscribed = true;
                App.CurrentApp.DataService.DataChanged += OnDataChanged;
                App.CurrentApp.FocusTimerService.StateChanged += OnFocusTimerStateChanged;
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
            var focusId = App.CurrentApp.FocusTimerService.CurrentFocusTaskId;
            bool dirty = _needsRefresh ||
                         _lastRenderedDataVersion != data.DataVersion ||
                         _lastRenderedDetailTaskId != activeDetailId ||
                         _lastRenderedDate != today ||
                         _lastFocusTaskId != focusId;
            _lastFocusTaskId = focusId;
            if (dirty)
            {
                RefreshView();
            }
            else
            {
                UpdateWeekSelectionIndicator(animate: false);
            }
        };
        Unloaded += (_, _) =>
        {
            if (_eventsSubscribed)
            {
                _eventsSubscribed = false;
                App.CurrentApp.DataService.DataChanged -= OnDataChanged;
                App.CurrentApp.FocusTimerService.StateChanged -= OnFocusTimerStateChanged;
                if (App.CurrentApp.MainWindow is not null)
                {
                    App.CurrentApp.MainWindow.ActiveDetailTaskChanged -= OnActiveDetailTaskChanged;
                    App.CurrentApp.MainWindow.CurrentDateChanged -= OnCurrentDateChanged;
                }
            }
            _weekSelectionStoryboard?.Stop();
            _weekSelectionStoryboard = null;
            _weekSlideStoryboard?.Stop();
            _weekSlideStoryboard = null;
            _agendaTransitionStoryboard?.Stop();
            _agendaTransitionStoryboard = null;
            _backlogAnimToken++;
            _backlogStoryboard?.Stop();
            _backlogStoryboard = null;
            _isBacklogAnimating = false;
            _progressAnimToken++;
            _progressStoryboard?.Stop();
            _progressStoryboard = null;
            MotionHelper.StopAnimations(this);
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is DateOnly targetDate)
        {
            _selectedDate = targetDate;
            _weekStartDate = GetMonday(targetDate);
            _needsRefresh = true;
            if (IsLoaded)
            {
                RefreshView();
            }
        }
    }

    private void OnDataChanged(object? sender, EventArgs e) => RefreshView();

    private void OnActiveDetailTaskChanged(object? sender, Guid? e) => RefreshView();

    private void OnCurrentDateChanged(object? sender, DateOnly today)
    {
        if (_selectedDate == today.AddDays(-1))
        {
            _selectedDate = today;
            _weekStartDate = GetMonday(today);
        }
        RefreshView();
    }

    private void OnFocusTimerStateChanged(object? sender, EventArgs e)
    {
        var currentFocusId = App.CurrentApp.FocusTimerService.CurrentFocusTaskId;
        if (currentFocusId == _lastFocusTaskId) return;
        _lastFocusTaskId = currentFocusId;
        RefreshView();
    }

    private static DateOnly GetMonday(DateOnly date)
    {
        int diff = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-diff);
    }

    private void RebuildWeekTaskIndex()
    {
        _weekTasksByDay.Clear();
        for (int i = 0; i < 7; i++)
        {
            _weekTasksByDay[_weekStartDate.AddDays(i)] = [];
        }

        var weekEnd = _weekStartDate.AddDays(6);
        foreach (var task in App.CurrentApp.DataService.Store.Tasks)
        {
            DateOnly? assigned = null;
            if (task.PlannedDate.HasValue)
            {
                assigned = DateOnly.FromDateTime(task.PlannedDate.Value.LocalDateTime);
            }
            else if (task.Deadline.HasValue)
            {
                assigned = DateOnly.FromDateTime(task.Deadline.Value.LocalDateTime);
            }

            if (assigned.HasValue && assigned.Value >= _weekStartDate && assigned.Value <= weekEnd)
            {
                _weekTasksByDay[assigned.Value].Add(task);
            }
        }

        foreach (var list in _weekTasksByDay.Values)
        {
            list.Sort((a, b) => a.IsCompleted.CompareTo(b.IsCompleted));
        }
    }

    private List<TaskItem> GetTasksForDay(DateOnly day) =>
        _weekTasksByDay.TryGetValue(day, out var list) ? list : [];

    private static bool IsYesterdayPlannedOrDeadline(TaskItem task, DateOnly yesterday) =>
        (task.PlannedDate.HasValue && DateOnly.FromDateTime(task.PlannedDate.Value.ToLocalTime().DateTime) == yesterday) ||
        (task.Deadline.HasValue && DateOnly.FromDateTime(task.Deadline.Value.ToLocalTime().DateTime) == yesterday);

    private static List<TaskItem> GetYesterdayUnfinishedTasks(DateOnly today)
    {
        var yesterday = today.AddDays(-1);
        return App.CurrentApp.DataService.Store.Tasks
            .Where(t => !t.IsCompleted && !t.IsAssignedToDate(today) && IsYesterdayPlannedOrDeadline(t, yesterday))
            .OrderByDescending(t => t.IsImportant)
            .ThenBy(t => t.Deadline ?? DateTimeOffset.MaxValue)
            .ToList();
    }

    private void RefreshView() => RefreshView(weekSlideDirection: 0, animateDaySelection: false, dayDirection: 0);

    private void RefreshView(int weekSlideDirection, bool animateDaySelection, int dayDirection = 0)
    {
        var weekEnd = _weekStartDate.AddDays(6);
        RangeTitleText.Text = _weekStartDate.Year == weekEnd.Year
            ? $"{_weekStartDate:M月d日} – {weekEnd:M月d日}"
            : $"{_weekStartDate:yyyy/M/d} – {weekEnd:yyyy/M/d}";

        ModeDayButton.Style = Ui.S(!_isWeekMode ? "ChipAccentButtonStyle" : "ChipButtonStyle");
        ModeWeekButton.Style = Ui.S(_isWeekMode ? "ChipAccentButtonStyle" : "ChipButtonStyle");

        if (!_isBacklogAnimating)
        {
            _backlogAnimToken++;
            _backlogStoryboard?.Stop();
            BacklogSlideTransform.X = 0;
            BacklogRailBorder.Opacity = 1.0;
            BacklogRailBorder.Width = BacklogRailWidth;
            BacklogRailBorder.Visibility = _showBacklog ? Visibility.Visible : Visibility.Collapsed;
        }

        RebuildWeekTaskIndex();
        BuildWeekStrip();
        BuildAgendaPane();
        BuildBacklogRail();
        FontHelper.ApplyCurrentFontTo(this);

        _needsRefresh = false;
        _lastRenderedDataVersion = App.CurrentApp.DataService.DataVersion;
        _lastRenderedDetailTaskId = App.CurrentApp.MainWindow?.ActiveDetailTaskId;
        _lastRenderedDate = DateOnly.FromDateTime(DateTime.Now);
        _lastFocusTaskId = App.CurrentApp.FocusTimerService.CurrentFocusTaskId;

        if (weekSlideDirection != 0)
        {
            UpdateWeekSelectionIndicator(animate: false);
            if (Ui.AnimationsEnabled)
            {
                PlayWeekSlideAnimation(weekSlideDirection);
            }
        }
        else
        {
            UpdateWeekSelectionIndicator(animate: animateDaySelection && Ui.AnimationsEnabled);
            if (animateDaySelection && Ui.AnimationsEnabled && !_isWeekMode && dayDirection != 0)
            {
                PlayAgendaDayChangeAnimation(dayDirection);
            }
        }
    }

    private void WeekStripGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateWeekSelectionIndicator(animate: false);
    }

    private void BacklogRailBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        BacklogClipRect.Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
    }

    private void UpdateWeekSelectionIndicator(bool animate)
    {
        int selectedIdx = Math.Clamp(_selectedDate.DayNumber - _weekStartDate.DayNumber, 0, 6);
        double gridWidth = WeekStripGrid.ActualWidth;
        if (gridWidth <= 0)
        {
            DispatcherQueue.TryEnqueue(() => UpdateWeekSelectionIndicator(animate: false));
            return;
        }

        const double gap = 8.0;
        double colWidth = Math.Max(0, (gridWidth - 6 * gap) / 7.0);
        double targetX = selectedIdx * (colWidth + gap);

        WeekSelectionIndicator.Width = colWidth;
        WeekSelectionIndicator.Visibility = Visibility.Visible;

        if (animate && _lastSelectedDayIndex >= 0 && _lastSelectedDayIndex != selectedIdx)
        {
            double fromX = WeekSelectionTransform.X;
            _weekSelectionStoryboard?.Stop();

            WeekSelectionTransform.X = targetX;
            WeekSelectionIndicator.Opacity = 1.0;

            var slide = new DoubleAnimation
            {
                From = fromX,
                To = targetX,
                Duration = TimeSpan.FromMilliseconds(240),
                EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 }
            };
            Storyboard.SetTarget(slide, WeekSelectionTransform);
            Storyboard.SetTargetProperty(slide, "X");

            var fade = new DoubleAnimation
            {
                From = 0.65,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(200),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(fade, WeekSelectionIndicator);
            Storyboard.SetTargetProperty(fade, "Opacity");

            var sb = new Storyboard();
            sb.Children.Add(slide);
            sb.Children.Add(fade);
            _weekSelectionStoryboard = sb;
            sb.Begin();
        }
        else
        {
            _weekSelectionStoryboard?.Stop();
            WeekSelectionTransform.X = targetX;
            WeekSelectionIndicator.Opacity = 1.0;
        }

        _lastSelectedDayIndex = selectedIdx;
    }

    private void PlayWeekSlideAnimation(int direction)
    {
        _weekSlideStoryboard?.Stop();
        _agendaTransitionStoryboard?.Stop();

        WeekStripSlideTransform.X = 0;
        WeekStripHost.Opacity = 1.0;
        AgendaSlideTransform.X = 0;
        AgendaContentGrid.Opacity = 1.0;

        var stripSlide = new DoubleAnimation
        {
            From = direction * 48,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(260),
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 }
        };
        Storyboard.SetTarget(stripSlide, WeekStripSlideTransform);
        Storyboard.SetTargetProperty(stripSlide, "X");

        var stripFade = new DoubleAnimation
        {
            From = 0.35,
            To = 1.0,
            Duration = TimeSpan.FromMilliseconds(200),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(stripFade, WeekStripHost);
        Storyboard.SetTargetProperty(stripFade, "Opacity");

        var agendaSlide = new DoubleAnimation
        {
            From = direction * 32,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(260),
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 }
        };
        Storyboard.SetTarget(agendaSlide, AgendaSlideTransform);
        Storyboard.SetTargetProperty(agendaSlide, "X");

        var agendaFade = new DoubleAnimation
        {
            From = 0.4,
            To = 1.0,
            Duration = TimeSpan.FromMilliseconds(220),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(agendaFade, AgendaContentGrid);
        Storyboard.SetTargetProperty(agendaFade, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(stripSlide);
        sb.Children.Add(stripFade);
        sb.Children.Add(agendaSlide);
        sb.Children.Add(agendaFade);
        _weekSlideStoryboard = sb;
        sb.Begin();
    }

    private void PlayAgendaDayChangeAnimation(int dayDirection)
    {
        _agendaTransitionStoryboard?.Stop();
        AgendaSlideTransform.X = 0;
        AgendaContentGrid.Opacity = 1.0;

        var slide = new DoubleAnimation
        {
            From = dayDirection * 18,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(220),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(slide, AgendaSlideTransform);
        Storyboard.SetTargetProperty(slide, "X");

        var fade = new DoubleAnimation
        {
            From = 0.55,
            To = 1.0,
            Duration = TimeSpan.FromMilliseconds(190),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(fade, AgendaContentGrid);
        Storyboard.SetTargetProperty(fade, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(slide);
        sb.Children.Add(fade);
        _agendaTransitionStoryboard = sb;
        sb.Begin();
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

            string normalStyle = isPast ? "DayCardPastStyle" : (isWeekend ? "DayCardWeekendStyle" : "DayCardStyle");

            var tile = new Border
            {
                Style = Ui.S(normalStyle),
                BackgroundTransition = MotionHelper.CreateBrushTransition(120),
                AllowDrop = true,
                Child = tileGrid
            };
            MotionHelper.AttachPressFeedback(tile, 0.985f);

            var capturedDay = day;
            bool isDragHovering = false;
            tile.PointerEntered += (_, _) =>
            {
                // Hover reads as a subtle lift instead of a translucent fill: the day tile keeps
                // its own background/border so the date never sits under a milky overlay.
                if (!isDragHovering)
                {
                    MotionHelper.AnimateTranslate(tile, 0, -2, 120);
                }
            };
            tile.PointerExited += (_, _) =>
            {
                if (!isDragHovering)
                {
                    MotionHelper.AnimateTranslate(tile, 0, 0, 160);
                }
            };
            tile.Tapped += (_, _) =>
            {
                if (capturedDay == _selectedDate) return;
                int dir = capturedDay.DayNumber > _selectedDate.DayNumber ? 1 : -1;
                _selectedDate = capturedDay;
                RefreshView(weekSlideDirection: 0, animateDaySelection: true, dayDirection: dir);
            };

            tile.DragOver += (_, e) =>
            {
                e.AcceptedOperation = DataPackageOperation.Move;
                if (!isDragHovering)
                {
                    isDragHovering = true;
                    tile.Style = Ui.S("DayCardSelectedStyle");
                    MotionHelper.AnimateScale(tile, 1.03f, 120);
                }
            };
            tile.DragLeave += (_, _) =>
            {
                if (!isDragHovering) return;
                isDragHovering = false;
                tile.Style = Ui.S(normalStyle);
                MotionHelper.AnimateScale(tile, 1.0f, 140);
            };
            tile.Drop += async (_, e) =>
            {
                isDragHovering = false;
                tile.Style = Ui.S(normalStyle);
                if (!e.DataView.Contains(StandardDataFormats.Text))
                {
                    MotionHelper.AnimateScale(tile, 1.0f, 160);
                    return;
                }
                var raw = await e.DataView.GetTextAsync();
                if (!Guid.TryParse(raw, out var taskId))
                {
                    MotionHelper.AnimateScale(tile, 1.0f, 160);
                    return;
                }
                var task = data.GetTaskById(taskId);
                if (task is null)
                {
                    MotionHelper.AnimateScale(tile, 1.0f, 160);
                    return;
                }
                _justDroppedDay = capturedDay;
                task.PlannedDate = new DateTimeOffset(capturedDay.ToDateTime(new TimeOnly(9, 0)));
                data.UpdateTask(task);
            };

            Grid.SetColumn(tile, i);
            WeekStripGrid.Children.Add(tile);
            if (_justDroppedDay == day)
            {
                _justDroppedDay = null;
                MotionHelper.PlaySlideFadeIn(tile, durationMs: 180, fromOpacity: 1.0, fromScale: 1.03f);
            }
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
            UpdateSelectedDayProgressBar(ratio);

            var yesterdayTasks = _selectedDate == today
                ? GetYesterdayUnfinishedTasks(today)
                : [];

            if (yesterdayTasks.Count > 0)
            {
                AgendaTasksPanel.Children.Add(BuildYesterdayUnfinishedFolder(yesterdayTasks, today));
            }

            if (dayTasks.Count == 0 && yesterdayTasks.Count == 0)
            {
                AgendaTasksPanel.Children.Add(Ui.BuildEmptyState("\uE8BF", "暂无安排"));
                return;
            }

            if (dayTasks.Count == 0)
            {
                AgendaTasksPanel.Children.Add(new TextBlock
                {
                    Text = "今日暂无其他安排",
                    Style = Ui.S("EmptyStateTextStyle"),
                    Margin = new Thickness(0, 16, 0, 16)
                });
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
                _agendaTransitionStoryboard?.Stop();
                MotionHelper.PlaySlideFadeIn(AgendaContentGrid, offsetY: 10, durationMs: 180, fromOpacity: 0.35);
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

            var yesterdayTasks = isToday ? GetYesterdayUnfinishedTasks(today) : [];
            if (yesterdayTasks.Count > 0)
            {
                AgendaTasksPanel.Children.Add(BuildYesterdayUnfinishedFolder(yesterdayTasks, today));
            }

            if (dayTasks.Count == 0 && yesterdayTasks.Count == 0)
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

    private void UpdateSelectedDayProgressBar(double targetRatio)
    {
        bool sameDay = _lastProgressDate == _selectedDate;
        _lastProgressDate = _selectedDate;

        double currentValue = SelectedDayProgressBar.Value;
        int token = ++_progressAnimToken;
        _progressStoryboard?.Stop();
        _progressStoryboard = null;

        if (!sameDay || !Ui.AnimationsEnabled || Math.Abs(currentValue - targetRatio) <= 0.1)
        {
            SelectedDayProgressBar.Value = targetRatio;
            return;
        }

        SelectedDayProgressBar.Value = currentValue;

        var anim = new DoubleAnimation
        {
            From = currentValue,
            To = targetRatio,
            Duration = TimeSpan.FromMilliseconds(220),
            EnableDependentAnimation = true,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(anim, SelectedDayProgressBar);
        Storyboard.SetTargetProperty(anim, "Value");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Completed += (_, _) =>
        {
            if (token != _progressAnimToken) return;
            SelectedDayProgressBar.Value = targetRatio;
            _progressStoryboard = null;
        };
        _progressStoryboard = sb;
        sb.Begin();
    }

    private Border BuildYesterdayUnfinishedFolder(List<TaskItem> tasks, DateOnly today)
    {
        var chevron = Ui.Icon("\uE76C", "IconSecondaryStyle", 11);
        chevron.VerticalAlignment = VerticalAlignment.Center;
        MotionHelper.SetRotation(chevron, _isYesterdayFolderExpanded ? 90 : 0);
        chevron.Loaded += (_, _) =>
            MotionHelper.SetRotation(chevron, _isYesterdayFolderExpanded ? 90 : 0);

        var folderIcon = Ui.Icon(_isYesterdayFolderExpanded ? "\uE838" : "\uE8B7", "IconWarningStyle", 14);
        folderIcon.VerticalAlignment = VerticalAlignment.Center;

        var titleText = new TextBlock
        {
            Text = "前日未完成",
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };

        var countText = new TextBlock
        {
            Text = tasks.Count.ToString(),
            Style = Ui.S("MetaWarningTextStyle"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };

        var headerStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerStack.Children.Add(chevron);
        headerStack.Children.Add(folderIcon);
        headerStack.Children.Add(titleText);
        headerStack.Children.Add(countText);

        var toggleBtn = new Button
        {
            Style = Ui.S("GhostButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(4, 3, 8, 3),
            Content = headerStack
        };
        MotionHelper.AttachPressFeedback(toggleBtn, 0.985f);

        var moveAllBtn = new Button
        {
            Style = Ui.S("ChipButtonStyle"),
            Content = "全部移至今日",
            FontSize = 11,
            MinHeight = 24,
            Padding = new Thickness(8, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        MotionHelper.AttachPressFeedback(moveAllBtn, 0.96f);
        moveAllBtn.Click += (_, _) =>
        {
            var targetDt = new DateTimeOffset(today.ToDateTime(new TimeOnly(9, 0)));
            foreach (var t in tasks)
            {
                t.PlannedDate = targetDt;
            }
            App.CurrentApp.DataService.Save();
        };

        var headerGrid = new Grid { ColumnSpacing = 8 };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(toggleBtn, 0);
        Grid.SetColumn(moveAllBtn, 1);
        headerGrid.Children.Add(toggleBtn);
        headerGrid.Children.Add(moveAllBtn);

        var bodyPanel = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(0, 8, 0, 0),
            Visibility = _isYesterdayFolderExpanded ? Visibility.Visible : Visibility.Collapsed
        };

        bool populated = false;
        void EnsurePopulated()
        {
            if (populated) return;
            populated = true;
            foreach (var task in tasks)
            {
                bodyPanel.Children.Add(BuildDraggableAgendaRow(task, showUnassignAction: false));
            }
            FontHelper.ApplyCurrentFontTo(bodyPanel);
        }

        if (_isYesterdayFolderExpanded)
        {
            EnsurePopulated();
        }

        toggleBtn.Click += (_, _) =>
        {
            _isYesterdayFolderExpanded = !_isYesterdayFolderExpanded;
            MotionHelper.AnimateRotation(chevron, _isYesterdayFolderExpanded ? 90 : 0, 160);
            folderIcon.Glyph = _isYesterdayFolderExpanded ? "\uE838" : "\uE8B7";
            if (_isYesterdayFolderExpanded)
            {
                EnsurePopulated();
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
                        if (!_isYesterdayFolderExpanded)
                        {
                            bodyPanel.Visibility = Visibility.Collapsed;
                        }
                    });
            }
        };

        var rootStack = new StackPanel();
        rootStack.Children.Add(headerGrid);
        rootStack.Children.Add(bodyPanel);

        return new Border
        {
            Style = Ui.S("ScheduleTaskCardStyle"),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 4),
            Child = rootStack
        };
    }

    private static void ApplyFocusTaskBorder(Border target, bool isFocused)
    {
        if (isFocused)
        {
            target.BorderBrush = FocusTaskBorderBrush;
            target.BorderThickness = new Thickness(1.5);
        }
        else
        {
            target.ClearValue(Border.BorderBrushProperty);
            target.ClearValue(Border.BorderThicknessProperty);
        }
    }

    private Border BuildDraggableAgendaRow(TaskItem task, bool showUnassignAction = true)
    {
        var data = App.CurrentApp.DataService;
        bool isFocused = App.CurrentApp.FocusTimerService.CurrentFocusTaskId == task.Id;
        var row = TaskRowFactory.BuildRow(task, new TaskRowOptions
        {
            IsSelected = App.CurrentApp.MainWindow?.ActiveDetailTaskId == task.Id,
            ShowFolderBadge = true,
            ShowStar = true,
            ShowUnassignAction = showUnassignAction,
            ShowNotesIndicator = true,
            EnableContextMenu = true,
            OnRowClicked = t => App.CurrentApp.MainWindow?.OpenTaskDetail(t.Id),
            OnUnassign = t =>
            {
                t.PlannedDate = null;
                data.UpdateTask(t);
            }
        });

        ApplyFocusTaskBorder(row, isFocused);
        row.CanDrag = true;
        row.AllowDrop = true;

        var capturedId = task.Id;
        row.DragStarting += (_, e) =>
        {
            e.Data.SetText(capturedId.ToString());
            e.Data.RequestedOperation = DataPackageOperation.Move;
        };
        row.DragOver += (_, e) =>
        {
            if (!e.DataView.Contains(StandardDataFormats.Text)) return;
            e.AcceptedOperation = DataPackageOperation.Move;
            e.Handled = true;
            row.BorderBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
            row.BorderThickness = new Thickness(1.5);
        };
        row.DragLeave += (_, _) => ApplyFocusTaskBorder(row, isFocused);
        row.Drop += async (_, e) =>
        {
            e.Handled = true;
            ApplyFocusTaskBorder(row, isFocused);
            if (!e.DataView.Contains(StandardDataFormats.Text)) return;
            var raw = (await e.DataView.GetTextAsync())?.Trim();
            if (string.IsNullOrEmpty(raw)) return;
            if (raw.StartsWith("task:", StringComparison.OrdinalIgnoreCase))
            {
                raw = raw[5..];
            }
            if (!Guid.TryParse(raw, out var taskId) || taskId == capturedId) return;

            var srcTask = data.GetTaskById(taskId);
            var tgtTask = data.GetTaskById(capturedId);
            if (srcTask is null || tgtTask is null) return;

            if (tgtTask.PlannedDate.HasValue &&
                (!srcTask.PlannedDate.HasValue ||
                 DateOnly.FromDateTime(srcTask.PlannedDate.Value.ToLocalTime().DateTime) !=
                 DateOnly.FromDateTime(tgtTask.PlannedDate.Value.ToLocalTime().DateTime)))
            {
                srcTask.PlannedDate = tgtTask.PlannedDate;
            }
            data.ReorderTask(srcTask.Id, tgtTask.Id, syncFolder: false);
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
        quickAssignBtn.OpacityTransition = MotionHelper.CreateOpacityTransition(140);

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
            BackgroundTransition = MotionHelper.CreateBrushTransition(120),
            CanDrag = true,
            Child = grid,
            ContextFlyout = BuildBacklogContextMenu(task)
        };
        MotionHelper.AttachPressFeedback(card, 0.99f);
        ApplyFocusTaskBorder(card, App.CurrentApp.FocusTimerService.CurrentFocusTaskId == task.Id);

        card.PointerEntered += (_, _) =>
        {
            if (!isSelected)
            {
                card.Style = Ui.S("ScheduleTaskCardHoverStyle");
            }
            quickAssignBtn.Opacity = 1;
            quickAssignBtn.IsHitTestVisible = true;
        };
        card.PointerExited += (_, _) =>
        {
            if (!isSelected)
            {
                card.Style = Ui.S("ScheduleTaskCardStyle");
            }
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
        var flyout = new MenuFlyout();
        var capturedTask = task;
        flyout.Opening += (_, _) =>
        {
            flyout.Items.Clear();
            PopulateBacklogContextMenu(flyout, capturedTask);
        };
        return flyout;
    }

    private void PopulateBacklogContextMenu(MenuFlyout flyout, TaskItem task)
    {
        var data = App.CurrentApp.DataService;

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
    }

    private void ModeDayButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isWeekMode) return;
        _isWeekMode = false;
        RefreshView();
        _agendaTransitionStoryboard?.Stop();
        MotionHelper.PlaySlideFadeIn(AgendaContentGrid, offsetY: 10, durationMs: 180, fromOpacity: 0.35);
    }

    private void ModeWeekButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isWeekMode) return;
        _isWeekMode = true;
        RefreshView();
        _agendaTransitionStoryboard?.Stop();
        MotionHelper.PlaySlideFadeIn(AgendaContentGrid, offsetY: 10, durationMs: 180, fromOpacity: 0.35);
    }

    private void BacklogToggleButton_Click(object sender, RoutedEventArgs e)
    {
        bool nextShow = BacklogToggleButton.IsChecked == true;
        if (nextShow == _showBacklog) return;
        _showBacklog = nextShow;

        int token = ++_backlogAnimToken;
        _backlogStoryboard?.Stop();

        if (!Ui.AnimationsEnabled)
        {
            _isBacklogAnimating = false;
            BacklogSlideTransform.X = 0;
            BacklogRailBorder.Opacity = 1.0;
            BacklogRailBorder.Width = BacklogRailWidth;
            BacklogRailBorder.Visibility = _showBacklog ? Visibility.Visible : Visibility.Collapsed;
            RefreshView();
            return;
        }

        _isBacklogAnimating = true;
        var motionEase = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 };
        var sb = new Storyboard();

        if (_showBacklog)
        {
            BacklogRailBorder.Visibility = Visibility.Visible;
            BacklogRailBorder.Width = 0;
            BacklogRailBorder.Opacity = 0.0;
            BacklogSlideTransform.X = 28;
            RefreshView();

            var widthAnim = new DoubleAnimation
            {
                From = 0,
                To = BacklogRailWidth,
                Duration = TimeSpan.FromMilliseconds(200),
                EnableDependentAnimation = true,
                EasingFunction = motionEase
            };
            Storyboard.SetTarget(widthAnim, BacklogRailBorder);
            Storyboard.SetTargetProperty(widthAnim, "Width");
            sb.Children.Add(widthAnim);
        }
        else
        {
            BacklogRailBorder.Width = BacklogRailWidth;

            var widthAnim = new DoubleAnimation
            {
                From = BacklogRailWidth,
                To = 0,
                Duration = TimeSpan.FromMilliseconds(170),
                EnableDependentAnimation = true,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            Storyboard.SetTarget(widthAnim, BacklogRailBorder);
            Storyboard.SetTargetProperty(widthAnim, "Width");
            sb.Children.Add(widthAnim);
        }

        var slide = new DoubleAnimation
        {
            From = _showBacklog ? 28 : 0,
            To = _showBacklog ? 0 : 28,
            Duration = TimeSpan.FromMilliseconds(_showBacklog ? 200 : 160),
            EasingFunction = _showBacklog ? motionEase : new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Storyboard.SetTarget(slide, BacklogSlideTransform);
        Storyboard.SetTargetProperty(slide, "X");
        sb.Children.Add(slide);

        var fade = new DoubleAnimation
        {
            From = _showBacklog ? 0.0 : 1.0,
            To = _showBacklog ? 1.0 : 0.0,
            Duration = TimeSpan.FromMilliseconds(_showBacklog ? 180 : 150),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(fade, BacklogRailBorder);
        Storyboard.SetTargetProperty(fade, "Opacity");
        sb.Children.Add(fade);

        sb.Completed += (_, _) =>
        {
            if (token != _backlogAnimToken) return;
            _isBacklogAnimating = false;
            BacklogSlideTransform.X = 0;
            // Collapse before restoring the base width, otherwise the rail flashes at full
            // width for one frame at the end of the collapse animation.
            if (!_showBacklog)
            {
                BacklogRailBorder.Visibility = Visibility.Collapsed;
            }
            BacklogRailBorder.Width = BacklogRailWidth;
            BacklogRailBorder.Opacity = 1.0;
        };
        _backlogStoryboard = sb;
        sb.Begin();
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
            dot.Background = Ui.Brush(Ui.FolderColor(matched));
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
            dot.Background = Ui.Brush(Ui.FolderColor(selected));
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
        RefreshView(weekSlideDirection: -1, animateDaySelection: false);
    }

    private void TodayButton_Click(object sender, RoutedEventArgs e)
    {
        var oldWeek = _weekStartDate;
        var oldDate = _selectedDate;
        _selectedDate = DateOnly.FromDateTime(DateTime.Now);
        _weekStartDate = GetMonday(_selectedDate);
        int weekDir = Math.Sign(_weekStartDate.DayNumber - oldWeek.DayNumber);
        int dayDir = Math.Sign(_selectedDate.DayNumber - oldDate.DayNumber);
        RefreshView(weekSlideDirection: weekDir, animateDaySelection: weekDir == 0 && dayDir != 0, dayDirection: dayDir);
    }

    private void NextWeekButton_Click(object sender, RoutedEventArgs e)
    {
        _weekStartDate = _weekStartDate.AddDays(7);
        _selectedDate = _selectedDate.AddDays(7);
        RefreshView(weekSlideDirection: 1, animateDaySelection: false);
    }
}
