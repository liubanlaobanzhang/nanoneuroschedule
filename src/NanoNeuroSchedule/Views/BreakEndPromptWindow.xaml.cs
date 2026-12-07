using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;

namespace NanoNeuroSchedule.Views;

public sealed partial class BreakEndPromptWindow : Window
{
    private const int CountdownSeconds = 5;
    private readonly DispatcherQueueTimer _timer;
    private readonly DateTimeOffset _deadlineUtc;
    private bool _resolved;

    public event EventHandler? Cancelled;
    public event EventHandler? Confirmed;

    public BreakEndPromptWindow(string? taskTitle)
    {
        InitializeComponent();

        SystemBackdrop = new DesktopAcrylicBackdrop();
        WindowHelper.TrySetAppIcon(this);
        WindowHelper.ResizeAndCenter(this, 360, 184);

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

        if (!string.IsNullOrWhiteSpace(taskTitle))
        {
            PromptTaskText.Text = $"当前任务：{taskTitle}";
            PromptTaskText.Visibility = Visibility.Visible;
        }

        PromptRootGrid.Loaded += (_, _) =>
        {
            ApplyTheme(App.CurrentApp.DataService.Store.AppTheme);
            ApplyFont(App.CurrentApp.DataService.Store.CustomFontFamily);
            MotionHelper.AttachButtonPressFeedbackToTree(PromptRootGrid);
        };
        PromptRootGrid.ActualThemeChanged += (_, _) =>
            WindowHelper.ApplyTitleBarColors(this, PromptRootGrid.ActualTheme);

        _deadlineUtc = DateTimeOffset.UtcNow.AddSeconds(CountdownSeconds);
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(50);
        _timer.Tick += OnTick;
        _timer.Start();

        Closed += (_, _) =>
        {
            _timer.Stop();
            if (!_resolved)
            {
                _resolved = true;
                Cancelled?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    public void ApplyTheme(string theme)
    {
        PromptRootGrid.RequestedTheme = Ui.ParseTheme(theme);
        WindowHelper.ApplyTitleBarColors(this, PromptRootGrid.ActualTheme);
    }

    public void ApplyFont(string? fontFamilyName)
    {
        var uiFont = FontHelper.CreateSafeFontFamily(fontFamilyName, FontHelper.DefaultUiFontSource);
        var displayFont = FontHelper.CreateSafeFontFamily(fontFamilyName, FontHelper.DefaultDisplayFontSource);
        FontHelper.ApplyFontToTree(PromptRootGrid, uiFont, displayFont);
    }

    private void OnTick(DispatcherQueueTimer sender, object args)
    {
        if (_resolved) return;

        var remainingMs = (_deadlineUtc - DateTimeOffset.UtcNow).TotalMilliseconds;
        if (remainingMs <= 0)
        {
            _resolved = true;
            _timer.Stop();
            CountdownProgressBar.Value = 0;
            CountdownBadgeText.Text = "0s";
            Confirmed?.Invoke(this, EventArgs.Empty);
            try { Close(); } catch { }
            return;
        }

        var progress = Math.Clamp(remainingMs / (CountdownSeconds * 1000.0) * 100.0, 0, 100);
        var secsLeft = Math.Max(1, (int)Math.Ceiling(remainingMs / 1000.0));
        CountdownProgressBar.Value = progress;
        CountdownBadgeText.Text = $"{secsLeft}s";
        PromptMessageText.Text = $"{secsLeft} 秒后将自动进入强制专注模式";
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (_resolved) return;
        _resolved = true;
        _timer.Stop();
        Cancelled?.Invoke(this, EventArgs.Empty);
        try { Close(); } catch { }
    }

    private void FocusNowButton_Click(object sender, RoutedEventArgs e)
    {
        if (_resolved) return;
        _resolved = true;
        _timer.Stop();
        Confirmed?.Invoke(this, EventArgs.Empty);
        try { Close(); } catch { }
    }
}
