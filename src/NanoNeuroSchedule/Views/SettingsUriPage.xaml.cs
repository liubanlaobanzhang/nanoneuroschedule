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

        FontCombo.Text = settings.CustomFontFamily ?? string.Empty;

        var (apiAvailable, _, version) = auth.GetWebAuthnCapabilities();
        PasskeyStatusText.Text = auth.HasRegisteredPasskey
            ? $"已注册 · {settings.PasskeyRegisteredAt?.ToLocalTime():yyyy-MM-dd HH:mm}"
            : (apiAvailable ? $"未注册 · WebAuthn v{version}" : "不可用");

        TestPasskeyButton.IsEnabled = auth.HasRegisteredPasskey;
        ClearPasskeyButton.IsEnabled = auth.HasRegisteredPasskey;

        PinStatusText.Text = settings.IsDefaultPin ? "默认密码 123456" : "已自定义";

        StoragePathText.Text = App.CurrentApp.DataService.StorageFilePath;
    }

    private void ApplyFontButton_Click(object sender, RoutedEventArgs e)
    {
        var fontName = FontCombo.Text?.Trim();
        App.CurrentApp.DataService.Store.FocusSettings.CustomFontFamily = string.IsNullOrWhiteSpace(fontName) ? null : fontName;
        App.CurrentApp.DataService.Save();
        App.CurrentApp.MainWindow?.ApplyCustomFont(App.CurrentApp.DataService.Store.FocusSettings.CustomFontFamily);
    }

    private void ResetFontButton_Click(object sender, RoutedEventArgs e)
    {
        FontCombo.Text = string.Empty;
        App.CurrentApp.DataService.Store.FocusSettings.CustomFontFamily = null;
        App.CurrentApp.DataService.Save();
        App.CurrentApp.MainWindow?.ApplyCustomFont(null);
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
