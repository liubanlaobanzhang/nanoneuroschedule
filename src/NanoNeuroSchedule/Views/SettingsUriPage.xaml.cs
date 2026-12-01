using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;
using Windows.ApplicationModel.DataTransfer;

namespace NanoNeuroSchedule.Views;

public sealed partial class SettingsUriPage : Page
{
    private bool _suppressThemeEvent;

    private static readonly (string Label, string Uri)[] UriPresets =
    [
        ("打开指定列表", "nanoneuro://tasks?folder=学习与研究"),
        ("快速新增任务", "nanoneuro://task/new?title=准备周会PPT&folder=项目开发"),
        ("跳转今日时间轴", "nanoneuro://schedule"),
        ("启动 25 分钟置顶番茄钟", "nanoneuro://focus?minutes=25&topmost=true&autostart=true"),
        ("打开 Deadline 视图", "nanoneuro://deadline")
    ];

    public SettingsUriPage()
    {
        InitializeComponent();
        BuildUriPresets();
        Loaded += (_, _) => RefreshUi();
    }

    private void BuildUriPresets()
    {
        UriPresetsPanel.Children.Clear();
        var monoFont = (FontFamily)Application.Current.Resources["MonoFontFamily"];

        foreach (var (label, uri) in UriPresets)
        {
            var capturedUri = uri;

            var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(new TextBlock { Text = label, FontSize = 13 });
            textStack.Children.Add(new TextBlock
            {
                Text = uri,
                Style = Ui.S("MetaTextStyle"),
                FontFamily = monoFont,
                IsTextSelectionEnabled = true
            });

            var copyBtn = Ui.IconButton("\uE8C8", "复制 URI", () =>
            {
                var pkg = new DataPackage();
                pkg.SetText(capturedUri);
                Clipboard.SetContent(pkg);
                App.CurrentApp.MainWindow?.ShowBanner("已复制", capturedUri, InfoBarSeverity.Informational);
            }, "IconSecondaryStyle", 13);

            var runBtn = Ui.IconButton("\uE768", "运行此 URI", () =>
            {
                UriInputBox.Text = capturedUri;
                App.CurrentApp.MainWindow?.ExecuteUri(capturedUri);
            }, "IconAccentStyle", 13);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center
            };
            actions.Children.Add(copyBtn);
            actions.Children.Add(runBtn);

            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(4, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(textStack, 0);
            Grid.SetColumn(actions, 1);
            row.Children.Add(textStack);
            row.Children.Add(actions);

            UriPresetsPanel.Children.Add(row);
        }
    }

    private void RefreshUi()
    {
        var data = App.CurrentApp.DataService;
        var auth = App.CurrentApp.SecurityAuthService;
        var settings = data.Store.FocusSettings;

        _suppressThemeEvent = true;
        try
        {
            var currentTheme = data.Store.AppTheme;
            foreach (var item in ThemeCombo.Items.OfType<ComboBoxItem>())
            {
                if (string.Equals(item.Tag as string, currentTheme, StringComparison.OrdinalIgnoreCase))
                {
                    ThemeCombo.SelectedItem = item;
                    break;
                }
            }
        }
        finally
        {
            _suppressThemeEvent = false;
        }

        var (apiAvailable, platformAvailable, version) = auth.GetWebAuthnCapabilities();
        WebAuthnCapabilityText.Text = apiAvailable
            ? $"WebAuthn API v{version} 可用 · 平台验证器：{(platformAvailable ? "Windows Hello 已就绪" : "未配置，可连接外部安全密钥")}"
            : "当前环境未检测到 webauthn.dll，将使用 6 位数字密码。";

        PasskeyActiveDot.Visibility = auth.HasRegisteredPasskey ? Visibility.Visible : Visibility.Collapsed;
        PasskeyStatusText.Text = auth.HasRegisteredPasskey
            ? $"已注册（{settings.PasskeyRpId} · {settings.PasskeyRegisteredAt?.ToLocalTime():yyyy-MM-dd HH:mm}）"
            : "尚未注册 Passkey";

        TestPasskeyButton.IsEnabled = auth.HasRegisteredPasskey;
        ClearPasskeyButton.IsEnabled = auth.HasRegisteredPasskey;

        PinStatusText.Text = settings.IsDefaultPin
            ? "仍在使用默认密码 123456，建议尽快修改为自定义密码"
            : "已启用自定义 6 位数字密码（加盐 SHA-256 存储）";
        PinStatusText.Style = Ui.S(settings.IsDefaultPin ? "MetaWarningTextStyle" : "MetaTextStyle");

        StoragePathText.Text = data.StorageFilePath;
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressThemeEvent) return;
        if (ThemeCombo.SelectedItem is ComboBoxItem item && item.Tag is string theme)
        {
            App.CurrentApp.DataService.SetAppTheme(theme);
            App.CurrentApp.MainWindow?.ApplyTheme(theme);
        }
    }

    private void ShowPasskeyResult(string text, bool isError = false)
    {
        PasskeyResultText.Text = text;
        PasskeyResultText.Style = Ui.S(isError ? "MetaDangerTextStyle" : "MetaTextStyle");
        PasskeyResultText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowPinResult(string text, bool isError = false)
    {
        PinResultText.Text = text;
        PinResultText.Style = Ui.S(isError ? "MetaDangerTextStyle" : "MetaSuccessTextStyle");
        PinResultText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void RegisterPasskeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.CurrentApp.MainWindow is null) return;
        RegisterPasskeyButton.IsEnabled = false;
        ShowPasskeyResult("正在调用 Windows 安全对话框注册 Passkey...");
        try
        {
            var hwnd = WindowHelper.GetWindowHandle(App.CurrentApp.MainWindow);
            var res = await App.CurrentApp.SecurityAuthService.RegisterPasskeyAsync(hwnd);
            ShowPasskeyResult(res.Message, isError: !res.Success);
            RefreshUi();
        }
        finally
        {
            RegisterPasskeyButton.IsEnabled = true;
        }
    }

    private async void TestPasskeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.CurrentApp.MainWindow is null) return;
        TestPasskeyButton.IsEnabled = false;
        ShowPasskeyResult("正在发起 WebAuthn Passkey 验证...");
        try
        {
            var hwnd = WindowHelper.GetWindowHandle(App.CurrentApp.MainWindow);
            var res = await App.CurrentApp.SecurityAuthService.VerifyPasskeyAsync(hwnd);
            ShowPasskeyResult(res.Message, isError: !res.Success);
        }
        finally
        {
            TestPasskeyButton.IsEnabled = App.CurrentApp.SecurityAuthService.HasRegisteredPasskey;
        }
    }

    private void ClearPasskeyButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.SecurityAuthService.ClearPasskey();
        ShowPasskeyResult("已清除本地 Passkey 绑定记录。");
        RefreshUi();
    }

    private void SavePinButton_Click(object sender, RoutedEventArgs e)
    {
        var p1 = NewPinBox.Password;
        var p2 = ConfirmPinBox.Password;
        if (p1 != p2)
        {
            ShowPinResult("两次输入的密码不一致。", isError: true);
            return;
        }

        var res = App.CurrentApp.SecurityAuthService.SetCustomPin(p1);
        ShowPinResult(res.Message, isError: !res.Success);
        if (res.Success)
        {
            NewPinBox.Password = string.Empty;
            ConfirmPinBox.Password = string.Empty;
            RefreshUi();
        }
    }

    private void ExecuteUriButton_Click(object sender, RoutedEventArgs e)
    {
        var raw = UriInputBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(raw))
        {
            App.CurrentApp.MainWindow?.ExecuteUri(raw);
        }
    }

    private void OpenStorageFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = App.CurrentApp.DataService.StorageFilePath;
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            else
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
                }
            }
        }
        catch
        {
            // Ignore shell open failure.
        }
    }
}
