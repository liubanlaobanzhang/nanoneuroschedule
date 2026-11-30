using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NanoNeuroSchedule.Helpers;

namespace NanoNeuroSchedule.Views;

public sealed partial class SettingsUriPage : Page
{
    private bool _suppressThemeEvent;

    public SettingsUriPage()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshUi();
    }

    private void RefreshUi()
    {
        var auth = App.CurrentApp.SecurityAuthService;
        var settings = App.CurrentApp.DataService.Store.FocusSettings;

        _suppressThemeEvent = true;
        var currentTheme = App.CurrentApp.MainWindow?.CurrentTheme ?? ElementTheme.Default;
        ThemeCombo.SelectedIndex = currentTheme switch
        {
            ElementTheme.Light => 1,
            ElementTheme.Dark => 2,
            _ => 0
        };
        _suppressThemeEvent = false;

        var (apiAvailable, platformAvailable, version) = auth.GetWebAuthnCapabilities();
        WebAuthnCapabilityText.Text = apiAvailable
            ? $"Windows WebAuthn API v{version} 可用 · 平台验证器 (Windows Hello)：{(platformAvailable ? "就绪" : "未检测到，可接入外部密钥")}"
            : "当前环境未检测到 webauthn.dll 支持，将自动回退至 6 位数字密码。";

        PasskeyStatusText.Text = auth.HasRegisteredPasskey
            ? $"已注册 Passkey（RP ID：{settings.PasskeyRpId} · 注册时间：{settings.PasskeyRegisteredAt?.ToLocalTime():yyyy-MM-dd HH:mm}）"
            : "当前尚未注册 Passkey";

        TestPasskeyButton.IsEnabled = auth.HasRegisteredPasskey;
        ClearPasskeyButton.IsEnabled = auth.HasRegisteredPasskey;

        PinStatusText.Text = settings.IsDefaultPin
            ? "当前仍在使用初始默认密码 123456，建议尽快修改为自定义密码。"
            : "已启用自定义 6 位数字密码（加盐 SHA-256 哈希本地保存）。";

        StoragePathText.Text = App.CurrentApp.DataService.StorageFilePath;
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _suppressThemeEvent || App.CurrentApp.MainWindow is null) return;
        if (ThemeCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            App.CurrentApp.MainWindow.CurrentTheme = tag switch
            {
                "Light" => ElementTheme.Light,
                "Dark" => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }
    }

    private async void RegisterPasskeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.CurrentApp.MainWindow is null) return;
        RegisterPasskeyButton.IsEnabled = false;
        PasskeyResultText.Text = "正在调用 Windows 安全对话框注册 Passkey...";
        try
        {
            var hwnd = WindowHelper.GetWindowHandle(App.CurrentApp.MainWindow);
            var res = await App.CurrentApp.SecurityAuthService.RegisterPasskeyAsync(hwnd);
            PasskeyResultText.Text = res.Message;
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
        PasskeyResultText.Text = "正在发起 WebAuthn Passkey 验证...";
        try
        {
            var hwnd = WindowHelper.GetWindowHandle(App.CurrentApp.MainWindow);
            var res = await App.CurrentApp.SecurityAuthService.VerifyPasskeyAsync(hwnd);
            PasskeyResultText.Text = res.Message;
        }
        finally
        {
            TestPasskeyButton.IsEnabled = App.CurrentApp.SecurityAuthService.HasRegisteredPasskey;
        }
    }

    private void ClearPasskeyButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.SecurityAuthService.ClearPasskey();
        PasskeyResultText.Text = "已清除本地 Passkey 绑定记录。";
        RefreshUi();
    }

    private void SavePinButton_Click(object sender, RoutedEventArgs e)
    {
        var p1 = NewPinBox.Password;
        var p2 = ConfirmPinBox.Password;
        if (p1 != p2)
        {
            PinResultText.Text = "两次输入的密码不一致。";
            return;
        }

        var res = App.CurrentApp.SecurityAuthService.SetCustomPin(p1);
        PinResultText.Text = res.Message;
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

    private void QuickUriPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string uri)
        {
            UriInputBox.Text = uri;
            App.CurrentApp.MainWindow?.ExecuteUri(uri);
        }
    }
}
