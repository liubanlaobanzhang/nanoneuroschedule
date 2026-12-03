using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Services;

namespace NanoNeuroSchedule.Views;

public sealed partial class MiniTimerWindow : Window
{
    private const uint WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 2;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public MiniTimerWindow()
    {
        InitializeComponent();

        SystemBackdrop = new DesktopAcrylicBackdrop();
        WindowHelper.TrySetAppIcon(this);

        WindowHelper.ResizeDip(this, 304, 78);
        var appWindow = WindowHelper.GetAppWindow(this);
        appWindow.IsShownInSwitchers = false;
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
        MiniProgressRing.Style = Ui.S(timer.Phase == PomodoroPhase.Work
            ? "FocusProgressRingStyle"
            : "BreakProgressRingStyle");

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
        MiniStartPauseIcon.Glyph = timer.IsRunning ? "\uE769" : "\uE768";
        ToolTipService.SetToolTip(MiniStartPauseButton, timer.IsRunning ? "暂停" : "开始");
    }

    private void MiniRootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (TaskRowFactory.IsInsideButtonBase(e.OriginalSource as DependencyObject, MiniRootGrid)) return;
        var point = e.GetCurrentPoint(MiniRootGrid);
        if (point.Properties.IsLeftButtonPressed)
        {
            ReleaseCapture();
            SendMessage(WindowHelper.GetWindowHandle(this), WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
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
