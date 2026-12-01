using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace NanoNeuroSchedule.Views;

public sealed partial class SettingsUriPage : Page
{
    private bool _suppressAppearanceEvents;

    private static readonly (string Label, string Uri)[] UriPresets =
    [
        ("打开列表", "nanoneuro://tasks?folder=学习与研究"),
        ("新建任务", "nanoneuro://task/new?title=准备周会PPT&folder=项目开发"),
        ("时间安排", "nanoneuro://schedule"),
        ("置顶番茄钟", "nanoneuro://focus?minutes=25&topmost=true&autostart=true"),
        ("Deadline", "nanoneuro://deadline")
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

            var textStack = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(new TextBlock { Text = label, FontSize = 13, LineHeight = 21 });
            textStack.Children.Add(new TextBlock
            {
                Text = uri,
                Tag = "MonoFont",
                Style = Ui.S("MetaTextStyle"),
                FontFamily = monoFont,
                IsTextSelectionEnabled = true
            });

            var copyBtn = Ui.IconButton("\uE8C8", "复制", () =>
            {
                var pkg = new DataPackage();
                pkg.SetText(capturedUri);
                Clipboard.SetContent(pkg);
                App.CurrentApp.MainWindow?.ShowBanner("已复制", capturedUri, InfoBarSeverity.Informational);
            }, "IconSecondaryStyle", 13);

            var runBtn = Ui.IconButton("\uE768", "执行", () =>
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

        _suppressAppearanceEvents = true;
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

            FontSearchBox.Text = data.Store.CustomFontFamily ?? string.Empty;
            ResetFontButton.IsEnabled = !string.IsNullOrWhiteSpace(data.Store.CustomFontFamily);

            CompletionSoundToggle.IsOn = data.Store.CompletionSoundEnabled;
            var customSoundPath = App.CurrentApp.SoundService.ResolvedCustomSoundPath;
            SoundFileNameText.Text = customSoundPath is not null
                ? Path.GetFileName(customSoundPath)
                : "默认";
            ResetSoundButton.IsEnabled = !string.IsNullOrWhiteSpace(data.Store.CompletionSoundFile);
        }
        finally
        {
            _suppressAppearanceEvents = false;
        }

        var (apiAvailable, platformAvailable, version) = auth.GetWebAuthnCapabilities();
        WebAuthnCapabilityText.Text = apiAvailable
            ? (platformAvailable ? $"WebAuthn v{version}" : $"WebAuthn v{version} (外部密钥)")
            : "不可用";

        PasskeyActiveDot.Visibility = auth.HasRegisteredPasskey ? Visibility.Visible : Visibility.Collapsed;
        PasskeyStatusText.Text = auth.HasRegisteredPasskey
            ? $"已注册 ({settings.PasskeyRegisteredAt?.ToLocalTime():yyyy/M/d})"
            : "未注册";

        TestPasskeyButton.IsEnabled = auth.HasRegisteredPasskey;
        ClearPasskeyButton.IsEnabled = auth.HasRegisteredPasskey;

        PinStatusText.Text = settings.IsDefaultPin ? "默认密码 123456" : "已自定义";
        PinStatusText.Style = Ui.S(settings.IsDefaultPin ? "MetaWarningTextStyle" : "MetaTextStyle");

        StoragePathText.Text = data.StorageFilePath;
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressAppearanceEvents) return;
        if (ThemeCombo.SelectedItem is ComboBoxItem item && item.Tag is string theme)
        {
            App.CurrentApp.DataService.SetAppTheme(theme);
            App.CurrentApp.MainWindow?.ApplyTheme(theme);
        }
    }

    private void FontSearchBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (_suppressAppearanceEvents) return;
        var currentText = FontSearchBox.Text?.Trim() ?? string.Empty;
        var savedFont = App.CurrentApp.DataService.Store.CustomFontFamily?.Trim() ?? string.Empty;
        var query = string.Equals(currentText, savedFont, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : currentText;
        FontSearchBox.ItemsSource = FontHelper.FilterFonts(query);
        FontSearchBox.IsSuggestionListOpen = true;
    }

    private void FontSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_suppressAppearanceEvents) return;
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            sender.ItemsSource = FontHelper.FilterFonts(sender.Text);
            sender.IsSuggestionListOpen = true;
        }
    }

    private void FontSearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is FontOption opt)
        {
            ApplyFontSelection(opt.FamilyName);
        }
    }

    private void FontSearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is FontOption opt)
        {
            ApplyFontSelection(opt.FamilyName);
            return;
        }

        var query = args.QueryText?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(query))
        {
            ApplyFontSelection(string.Empty);
            return;
        }

        var matches = FontHelper.FilterFonts(query);
        var exact = matches.FirstOrDefault(m => m.FamilyName.Equals(query, StringComparison.OrdinalIgnoreCase));
        var target = exact ?? matches.FirstOrDefault();
        if (target is not null)
        {
            ApplyFontSelection(target.FamilyName);
        }
    }

    private void ResetFontButton_Click(object sender, RoutedEventArgs e)
    {
        ApplyFontSelection(string.Empty);
    }

    private void ApplyFontSelection(string familyName)
    {
        _suppressAppearanceEvents = true;
        try
        {
            FontSearchBox.Text = familyName;
            FontSearchBox.IsSuggestionListOpen = false;
            ResetFontButton.IsEnabled = !string.IsNullOrWhiteSpace(familyName);
        }
        finally
        {
            _suppressAppearanceEvents = false;
        }

        App.CurrentApp.DataService.SetCustomFontFamily(familyName);
        App.CurrentApp.MainWindow?.ApplyFont(familyName);
    }

    private void CompletionSoundToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressAppearanceEvents) return;
        App.CurrentApp.DataService.SetCompletionSound(CompletionSoundToggle.IsOn);
    }

    private void PreviewSoundButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.SoundService.PlayTaskCompleted(forceEvenIfDisabled: true);
    }

    private async void PickCustomSoundButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.CurrentApp.MainWindow is null) return;
        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.MusicLibrary,
            ViewMode = PickerViewMode.List
        };
        foreach (var ext in new[] { ".mp3", ".wav", ".m4a", ".wma", ".flac", ".ogg", ".aac" })
        {
            picker.FileTypeFilter.Add(ext);
        }

        InitializeWithWindow.Initialize(picker, WindowHelper.GetWindowHandle(App.CurrentApp.MainWindow));
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;

        try
        {
            var relPath = App.CurrentApp.SoundService.ImportCustomSound(file.Path);
            RefreshUi();
            App.CurrentApp.SoundService.PlayTaskCompleted(forceEvenIfDisabled: true);
            App.CurrentApp.MainWindow?.ShowBanner("完成音效已更新", relPath, InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            App.CurrentApp.MainWindow?.ShowBanner("导入音效失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private void ResetSoundButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.SoundService.ResetToDefaultSound();
        RefreshUi();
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
        ShowPasskeyResult("注册中...");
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
        ShowPasskeyResult("验证中...");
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
        ShowPasskeyResult("已清除");
        RefreshUi();
    }

    private void SavePinButton_Click(object sender, RoutedEventArgs e)
    {
        var p1 = NewPinBox.Password;
        var p2 = ConfirmPinBox.Password;
        if (p1 != p2)
        {
            ShowPinResult("两次密码不一致", isError: true);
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
