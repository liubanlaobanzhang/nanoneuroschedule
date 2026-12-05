using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Services;
using Windows.Graphics;

namespace NanoNeuroSchedule.Views;

public sealed partial class MiniTimerWindow : Window
{
    private PomodoroPhase? _lastPhase;
    private bool? _lastIsRunning;
    private bool _isDragging;
    private uint _dragPointerId;
    private POINT _dragStartCursor;
    private PointInt32 _dragStartWindowPos;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    public MiniTimerWindow()
    {
        InitializeComponent();

        SystemBackdrop = new DesktopAcrylicBackdrop();
        WindowHelper.TrySetAppIcon(this);

        WindowHelper.ResizeDip(this, 304, 78);
        var appWindow = WindowHelper.GetAppWindow(this);
        WindowHelper.TryHideFromSwitchers(this);
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = false;
        }

        MiniRootGrid.Loaded += (_, _) =>
        {
            ApplyTheme(App.CurrentApp.DataService.Store.AppTheme);
            ApplyFont(App.CurrentApp.DataService.Store.CustomFontFamily);
            MotionHelper.AttachButtonPressFeedbackToTree(MiniRootGrid);
        };
        MiniRootGrid.ActualThemeChanged += (_, _) => WindowHelper.ApplyTitleBarColors(this, MiniRootGrid.ActualTheme);

        App.CurrentApp.FocusTimerService.StateChanged += OnTimerStateChanged;
        Closed += (_, _) => App.CurrentApp.FocusTimerService.StateChanged -= OnTimerStateChanged;
        RefreshUi();
    }

    public void ApplyTheme(string theme)
    {
        MiniRootGrid.RequestedTheme = Ui.ParseTheme(theme);
        WindowHelper.ApplyTitleBarColors(this, MiniRootGrid.ActualTheme);
    }

    public void ApplyFont(string? fontFamilyName)
    {
        var uiFont = FontHelper.CreateSafeFontFamily(fontFamilyName, FontHelper.DefaultUiFontSource);
        var displayFont = FontHelper.CreateSafeFontFamily(fontFamilyName, FontHelper.DefaultDisplayFontSource);
        FontHelper.ApplyFontToTree(MiniRootGrid, uiFont, displayFont);
    }

    private void OnTimerStateChanged(object? sender, EventArgs e) => RefreshUi();

    private void RefreshUi()
    {
        var timer = App.CurrentApp.FocusTimerService;
        MiniTimeText.Text = timer.FormattedRemaining;
        MiniProgressRing.Value = timer.ProgressPercent;
        if (_lastPhase != timer.Phase)
        {
            MiniProgressRing.Style = Ui.S(timer.Phase == PomodoroPhase.Work
                ? "FocusProgressRingStyle"
                : "BreakProgressRingStyle");
            _lastPhase = timer.Phase;
        }

        MiniPhaseText.Text = timer.Phase switch
        {
            PomodoroPhase.Work => timer.IsRunning
                ? "专注中"
                : (timer.Remaining < timer.TotalDuration && timer.Remaining > TimeSpan.Zero ? "已暂停" : "专注"),
            PomodoroPhase.ShortBreak => timer.IsRunning ? "短休息" : "短休息 · 暂停",
            PomodoroPhase.LongBreak => timer.IsRunning ? "长休息" : "长休息 · 暂停",
            _ => "番茄钟"
        };

        MiniTaskTitleText.Text = timer.CurrentFocusTask?.Title ?? "未指定专注项目";
        if (_lastIsRunning != timer.IsRunning)
        {
            MiniStartPauseIcon.Glyph = timer.IsRunning ? "\uE769" : "\uE768";
            ToolTipService.SetToolTip(MiniStartPauseButton, timer.IsRunning ? "暂停" : "开始");
            _lastIsRunning = timer.IsRunning;
        }
    }

    private void MiniRootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (TaskRowFactory.IsInsideButtonBase(e.OriginalSource as DependencyObject, MiniRootGrid)) return;
        var point = e.GetCurrentPoint(MiniRootGrid);
        if (!point.Properties.IsLeftButtonPressed) return;
        if (!GetCursorPos(out _dragStartCursor)) return;

        _dragStartWindowPos = WindowHelper.GetAppWindow(this).Position;
        _dragPointerId = e.Pointer.PointerId;
        _isDragging = MiniRootGrid.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void MiniRootGrid_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging || e.Pointer.PointerId != _dragPointerId) return;

        var point = e.GetCurrentPoint(MiniRootGrid);
        if (!point.Properties.IsLeftButtonPressed)
        {
            EndDrag(e.Pointer);
            return;
        }

        if (!GetCursorPos(out var currentCursor)) return;
        int targetX = _dragStartWindowPos.X + (currentCursor.X - _dragStartCursor.X);
        int targetY = _dragStartWindowPos.Y + (currentCursor.Y - _dragStartCursor.Y);
        WindowHelper.GetAppWindow(this).Move(new PointInt32(targetX, targetY));
        e.Handled = true;
    }

    private void MiniRootGrid_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging || e.Pointer.PointerId != _dragPointerId) return;
        EndDrag(e.Pointer);
        e.Handled = true;
    }

    private void MiniRootGrid_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_isDragging && e.Pointer.PointerId == _dragPointerId)
        {
            _isDragging = false;
        }
    }

    private void EndDrag(Pointer pointer)
    {
        _isDragging = false;
        try
        {
            MiniRootGrid.ReleasePointerCapture(pointer);
        }
        catch
        {
        }
    }

    private void MiniStartPauseButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.FocusTimerService.ToggleStartPause();
    }

    private void MiniRestoreButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.RestoreFromTray();
    }

    private void MiniCloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
