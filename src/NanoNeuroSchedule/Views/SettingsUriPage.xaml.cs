using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;
using NanoNeuroSchedule.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace NanoNeuroSchedule.Views;

public sealed partial class SettingsUriPage : Page
{
    private bool _suppressAppearanceEvents;
    private bool _eventsSubscribed;
    private bool _pressFeedbackAttached;
    private long _lastAliasDataVersion = -1;
    private string _lastQrPayload = string.Empty;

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
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        BuildUriPresets();
        Loaded += (_, _) =>
        {
            if (!_eventsSubscribed)
            {
                _eventsSubscribed = true;
                App.CurrentApp.DataService.DataChanged += OnDataChanged;
                App.CurrentApp.SyncService.StatusChanged += OnSyncStatusChanged;
            }
            if (!_pressFeedbackAttached)
            {
                _pressFeedbackAttached = true;
                MotionHelper.AttachButtonPressFeedbackToTree(this);
            }
            RefreshUi();
        };
        Unloaded += (_, _) =>
        {
            if (_eventsSubscribed)
            {
                _eventsSubscribed = false;
                App.CurrentApp.DataService.DataChanged -= OnDataChanged;
                App.CurrentApp.SyncService.StatusChanged -= OnSyncStatusChanged;
            }
            MotionHelper.StopAnimations(this);
        };
    }

    private void OnDataChanged(object? sender, EventArgs e) => RefreshUriAliasUi();
    private void OnSyncStatusChanged(object? sender, EventArgs e) => RefreshSyncUi();

    private void BuildUriPresets()
    {
        var monoFont = (FontFamily)Application.Current.Resources["MonoFontFamily"];

        foreach (var (label, uri) in UriPresets)
        {
            var capturedUri = uri;

            var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(new TextBlock { Text = label, FontSize = 13 });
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
            AnimationsEnabledToggle.IsOn = data.Store.AnimationsEnabled;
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
        RefreshSyncUi();
        RefreshUriAliasUi();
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

    private void AnimationsEnabledToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressAppearanceEvents) return;
        App.CurrentApp.DataService.SetAnimationsEnabled(AnimationsEnabledToggle.IsOn);
        App.CurrentApp.MainWindow?.SyncMotionPreference();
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

    private async void ClearPasskeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "清除 Passkey",
            Content = new TextBlock { Text = "确定要清除已绑定的 Windows Hello / Passkey 吗？清除后将只能使用 6 位 PIN 解锁强制专注。", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "清除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        App.CurrentApp.SecurityAuthService.ClearPasskey();
        ShowPasskeyResult("已清除 Passkey");
        RefreshUi();
    }

    private async void ChangePinButton_Click(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null) return;

        var newPinInput = new Controls.PinCodeInput();
        var confirmPinInput = new Controls.PinCodeInput();
        var errorText = new TextBlock
        {
            Style = Ui.S("MetaDangerTextStyle"),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };

        var panel = new StackPanel { Spacing = 14, MinWidth = 310 };
        panel.Children.Add(new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = "新密码（6 位数字）", Style = Ui.S("MetaTextStyle") },
                newPinInput
            }
        });
        panel.Children.Add(new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = "确认密码", Style = Ui.S("MetaTextStyle") },
                confirmPinInput
            }
        });
        panel.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "设置 6 位数字密码",
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        newPinInput.PinCompleted += (_, _) => confirmPinInput.FocusInput();
        dialog.Opened += (_, _) => newPinInput.FocusInput();

        void ValidateAndSave(ContentDialogButtonClickEventArgs? args)
        {
            var p1 = newPinInput.Pin;
            var p2 = confirmPinInput.Pin;
            if (p1.Length != 6)
            {
                errorText.Text = "请输入完整的 6 位数字密码";
                errorText.Visibility = Visibility.Visible;
                if (args is not null) args.Cancel = true;
                newPinInput.FocusInput();
                return;
            }
            if (p1 != p2)
            {
                errorText.Text = "两次输入的密码不一致";
                errorText.Visibility = Visibility.Visible;
                if (args is not null) args.Cancel = true;
                confirmPinInput.Clear();
                confirmPinInput.FocusInput();
                return;
            }

            var res = App.CurrentApp.SecurityAuthService.SetCustomPin(p1);
            if (!res.Success)
            {
                errorText.Text = res.Message;
                errorText.Visibility = Visibility.Visible;
                if (args is not null) args.Cancel = true;
                return;
            }

            ShowPinResult(res.Message, isError: false);
            RefreshUi();
            App.CurrentApp.MainWindow?.ShowBanner("密码已更新", res.Message, InfoBarSeverity.Success);
        }

        dialog.PrimaryButtonClick += (_, args) => ValidateAndSave(args);
        await dialog.ShowAsync();
    }


    private bool _suppressAliasEvents;

    private static ComboBoxItem CreateFolderComboItem(Models.FolderItem folder)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(Ui.Dot(Ui.FolderColor(folder), 8));
        row.Children.Add(new TextBlock
        {
            Text = folder.Name,
            VerticalAlignment = VerticalAlignment.Center
        });
        return new ComboBoxItem { Content = row, Tag = folder.Id };
    }

    private void RefreshUriAliasUi()
    {
        var data = App.CurrentApp.DataService;
        if (_lastAliasDataVersion == data.DataVersion && UriAliasListPanel.Children.Count > 0)
        {
            return;
        }
        _lastAliasDataVersion = data.DataVersion;
        var folders = data.Store.Folders.OrderBy(f => f.SortOrder).ToList();

        _suppressAliasEvents = true;
        try
        {
            var previousTargetId = UriAliasTargetFolderCombo.SelectedItem is ComboBoxItem prevItem &&
                                   prevItem.Tag is Guid prevId
                ? prevId
                : (Guid?)null;

            UriAliasTargetFolderCombo.Items.Clear();
            ComboBoxItem? restoredItem = null;
            foreach (var folder in folders)
            {
                var item = CreateFolderComboItem(folder);
                UriAliasTargetFolderCombo.Items.Add(item);
                if (previousTargetId == folder.Id)
                {
                    restoredItem = item;
                }
            }
            UriAliasTargetFolderCombo.SelectedItem = restoredItem ?? UriAliasTargetFolderCombo.Items.FirstOrDefault();

            UriAliasListPanel.Children.Clear();
            var aliases = data.Store.UriFolderAliases
                .Select(a => (Alias: a, Folder: data.GetFolderById(a.TargetFolderId)))
                .Where(x => x.Folder is not null)
                .OrderBy(x => x.Folder!.SortOrder)
                .ThenBy(x => x.Alias.Alias, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (aliases.Count == 0)
            {
                UriAliasListPanel.Children.Add(new TextBlock
                {
                    Text = "暂无映射规则。添加后，URI 中的对应标签将自动归入指定列表。",
                    Style = Ui.S("MetaTextStyle"),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            var monoFont = (FontFamily)Application.Current.Resources["MonoFontFamily"];
            foreach (var (alias, _) in aliases)
            {
                var capturedAlias = alias;

                var tagText = new TextBlock
                {
                    Text = capturedAlias.Alias,
                    FontFamily = monoFont,
                    FontSize = 13,
                    IsTextSelectionEnabled = true,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var arrowText = new TextBlock
                {
                    Text = "→",
                    Style = Ui.S("MetaTextStyle"),
                    VerticalAlignment = VerticalAlignment.Center
                };

                var folderCombo = new ComboBox
                {
                    MinWidth = 170,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Center
                };
                ComboBoxItem? selectedTarget = null;
                foreach (var folder in folders)
                {
                    var item = CreateFolderComboItem(folder);
                    folderCombo.Items.Add(item);
                    if (folder.Id == capturedAlias.TargetFolderId)
                    {
                        selectedTarget = item;
                    }
                }
                folderCombo.SelectedItem = selectedTarget;
                folderCombo.SelectionChanged += (_, _) =>
                {
                    if (_suppressAliasEvents) return;
                    if (folderCombo.SelectedItem is ComboBoxItem ci && ci.Tag is Guid newFolderId)
                    {
                        App.CurrentApp.DataService.UpsertUriFolderAlias(capturedAlias.Alias, newFolderId);
                        ShowUriAliasFeedback($"已更新「{capturedAlias.Alias}」的映射目标。");
                    }
                };

                var deleteBtn = Ui.IconButton("\uE74D", "删除映射", () =>
                {
                    App.CurrentApp.DataService.DeleteUriFolderAlias(capturedAlias.Id);
                    ShowUriAliasFeedback($"已删除「{capturedAlias.Alias}」。");
                }, "IconDangerStyle", 13);

                var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(0, 6, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Grid.SetColumn(tagText, 0);
                tagText.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetColumn(arrowText, 1);
                Grid.SetColumn(folderCombo, 2);
                Grid.SetColumn(deleteBtn, 3);

                row.Children.Add(tagText);
                row.Children.Add(arrowText);
                row.Children.Add(folderCombo);
                row.Children.Add(deleteBtn);

                UriAliasListPanel.Children.Add(row);
                UriAliasListPanel.Children.Add(new Border { Style = Ui.S("DividerStyle") });
            }
        }
        finally
        {
            _suppressAliasEvents = false;
        }
    }

    private void AddUriAliasButton_Click(object sender, RoutedEventArgs e) => AddUriAliasesFromInput();

    private void UriAliasInputBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            AddUriAliasesFromInput();
        }
    }

    private void AddUriAliasesFromInput()
    {
        if (UriAliasTargetFolderCombo.SelectedItem is not ComboBoxItem folderItem ||
            folderItem.Tag is not Guid targetFolderId)
        {
            ShowUriAliasFeedback("请先选择目标列表。", isError: true);
            return;
        }

        var tokens = (UriAliasInputBox.Text ?? string.Empty)
            .Split([',', '，', ';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (tokens.Count == 0)
        {
            ShowUriAliasFeedback("请输入至少一个标签名。", isError: true);
            return;
        }

        var data = App.CurrentApp.DataService;
        int savedCount = data.UpsertUriFolderAliases(tokens, targetFolderId);

        if (savedCount > 0)
        {
            UriAliasInputBox.Text = string.Empty;
            var folderName = data.GetFolderName(targetFolderId);
            ShowUriAliasFeedback($"已将 {savedCount} 个标签映射到「{folderName}」。");
        }
        else
        {
            ShowUriAliasFeedback("未能添加映射规则，请检查输入和目标列表。", isError: true);
        }
    }

    private void ShowUriAliasFeedback(string text, bool isError = false)
    {
        UriAliasFeedbackText.Text = text;
        UriAliasFeedbackText.Style = Ui.S(isError ? "MetaDangerTextStyle" : "MetaSuccessTextStyle");
        UriAliasFeedbackText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void ExportJsonBackupButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.CurrentApp.MainWindow is null) return;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"nanoneuro_backup_{DateTime.Now:yyyyMMdd_HHmmss}"
            };
            picker.FileTypeChoices.Add("JSON 备份文件", [".json"]);

            InitializeWithWindow.Initialize(picker, WindowHelper.GetWindowHandle(App.CurrentApp.MainWindow));
            var targetFile = await picker.PickSaveFileAsync();
            if (targetFile is null) return;

            var data = App.CurrentApp.DataService;
            data.Save(notify: false, immediate: true);
            data.FlushPendingSaves();
            File.Copy(data.StorageFilePath, targetFile.Path, overwrite: true);
            App.CurrentApp.MainWindow?.ShowBanner("已导出 JSON 备份", targetFile.Path, InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            App.CurrentApp.MainWindow?.ShowBanner("导出备份失败", ex.Message, InfoBarSeverity.Error);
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

    // -------------------------------------------------------------------------
    // Cross-Device Sync & Encrypted JSON Import/Export
    // -------------------------------------------------------------------------

    private bool _suppressSyncEvents;
    private bool _showSyncQr;

    private void RefreshSyncUi()
    {
        var data = App.CurrentApp.DataService;
        var sync = App.CurrentApp.SyncService;
        var s = data.Store.SyncSettings;

        _suppressSyncEvents = true;
        try
        {
            SyncEnabledToggle.IsOn = s.SyncEnabled;
            SyncEnabledToggle.IsEnabled = sync.IsConfigured;
            if (SyncServerUrlBox.FocusState == FocusState.Unfocused)
            {
                SyncServerUrlBox.Text = s.ServerUrl;
            }
            AllowMobileBiometricToggle.IsOn = s.AllowMobileBiometricRemoteUnlock;
        }
        finally
        {
            _suppressSyncEvents = false;
        }

        SyncStatusDot.Visibility = sync.ConnectionState == SyncConnectionState.Connected
            ? Visibility.Visible
            : Visibility.Collapsed;

        var lastSyncText = sync.LastSyncedAtUtc.HasValue
            ? $" · 上次同步 {sync.LastSyncedAtUtc.Value.ToLocalTime():HH:mm:ss}"
            : string.Empty;
        SyncStatusText.Text = $"{sync.StatusMessage}{lastSyncText}";
        SyncStatusText.Style = Ui.S(sync.ConnectionState == SyncConnectionState.Error ? "MetaDangerTextStyle" : "MetaTextStyle");

        if (sync.OnlinePeers.Count > 0)
        {
            var peerNames = sync.OnlinePeers.Select(p => $"{p.DeviceName} ({p.Platform})");
            SyncPeersText.Text = $"在线设备 ({sync.OnlinePeers.Count})：{string.Join("、", peerNames)}";
            SyncPeersText.Visibility = Visibility.Visible;
        }
        else
        {
            SyncPeersText.Visibility = Visibility.Collapsed;
        }

        SyncNowButton.IsEnabled = sync.IsConfigured;
        ToggleQrButton.IsEnabled = sync.IsConfigured;
        DisconnectSyncButton.IsEnabled = sync.IsConfigured;

        if (_showSyncQr && sync.IsConfigured)
        {
            var code = sync.BuildCurrentPairingCode();
            if (!string.Equals(_lastQrPayload, code, StringComparison.Ordinal) || SyncQrImage.Source is null)
            {
                SyncPairingCodeBox.Text = code;
                SyncQrImage.Source = QrCodeGenerator.CreateBitmap(code, 512);
                _lastQrPayload = code;
            }
            SyncQrPanel.Visibility = Visibility.Visible;
        }
        else
        {
            SyncQrImage.Source = null;
            _lastQrPayload = string.Empty;
            SyncQrPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void SyncEnabledToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressSyncEvents) return;
        App.CurrentApp.SyncService.SetSyncEnabled(SyncEnabledToggle.IsOn);
        RefreshSyncUi();
    }

    private void ShowSyncFeedback(string text, bool isError = false)
    {
        SyncInlineFeedbackText.Text = text;
        SyncInlineFeedbackText.Style = Ui.S(isError ? "MetaDangerTextStyle" : "MetaSuccessTextStyle");
        SyncInlineFeedbackText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SaveSyncServerUrlButton_Click(object sender, RoutedEventArgs e)
    {
        var url = SyncServerUrlBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;
        App.CurrentApp.DataService.Store.SyncSettings.ServerUrl = url.TrimEnd('/');
        App.CurrentApp.DataService.SaveSyncMetadataOnly();
        if (App.CurrentApp.DataService.Store.SyncSettings.SyncEnabled && App.CurrentApp.SyncService.IsConfigured)
        {
            App.CurrentApp.SyncService.Restart();
        }
        ShowSyncFeedback("服务器地址已保存");
        RefreshSyncUi();
    }

    private async void SyncNowButton_Click(object sender, RoutedEventArgs e)
    {
        SyncNowButton.IsEnabled = false;
        ShowSyncFeedback("正在同步...");
        try
        {
            var (ok, msg) = await App.CurrentApp.SyncService.SyncNowAsync();
            ShowSyncFeedback(ok ? $"同步完成：{msg}" : $"同步失败：{msg}", isError: !ok);
        }
        finally
        {
            SyncNowButton.IsEnabled = App.CurrentApp.SyncService.IsConfigured;
            RefreshSyncUi();
        }
    }

    private void GeneratePairingButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.SyncService.InitializeNewRoomAndEnable(SyncServerUrlBox.Text);
        _showSyncQr = true;
        RefreshSyncUi();
        ShowSyncFeedback("已生成新配对空间，可使用 Android 端扫码或复制配对码连接");
    }

    private void ToggleQrButton_Click(object sender, RoutedEventArgs e)
    {
        _showSyncQr = !_showSyncQr;
        RefreshSyncUi();
    }

    private void CopyPairingCodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (!App.CurrentApp.SyncService.IsConfigured) return;
        var code = App.CurrentApp.SyncService.BuildCurrentPairingCode();
        var pkg = new DataPackage();
        pkg.SetText(code);
        Clipboard.SetContent(pkg);
        ShowSyncFeedback("已复制配对码（请勿分享给未信任设备）");
    }

    private void JoinPairingCodeButton_Click(object sender, RoutedEventArgs e)
    {
        var raw = JoinPairingCodeBox.Text?.Trim() ?? string.Empty;
        if (!SyncCryptoService.TryDecodePairingCode(raw, out var cfg) || cfg is null)
        {
            ShowSyncFeedback("配对码无效，请检查是否以 nnwb1: 开头且完整复制", isError: true);
            return;
        }
        App.CurrentApp.SyncService.ApplyPairingConfigAndEnable(cfg);
        JoinPairingCodeBox.Text = string.Empty;
        _showSyncQr = true;
        RefreshSyncUi();
        ShowSyncFeedback($"已加入配对空间（{cfg.ServerUrl}）");
    }

    private async void DisconnectSyncButton_Click(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "断开同步配对",
            Content = new TextBlock { Text = "确定要断开当前同步空间吗？本地任务数据将保留，但不再与其他设备同步。", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "断开配对",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        _showSyncQr = false;
        App.CurrentApp.SyncService.DisconnectAndClearPairing();
        RefreshSyncUi();
        ShowSyncFeedback("已断开配对，本地数据已保留");
    }

    private void AllowMobileBiometricToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressSyncEvents) return;
        App.CurrentApp.DataService.Store.SyncSettings.AllowMobileBiometricRemoteUnlock = AllowMobileBiometricToggle.IsOn;
        App.CurrentApp.DataService.SaveSyncMetadataOnly();
    }

    private async void ExportEncryptedJsonButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.CurrentApp.MainWindow is null || XamlRoot is null) return;
        try
        {
            var data = App.CurrentApp.DataService;
            string? passphrase = null;
            bool hasRoomKey = !string.IsNullOrWhiteSpace(data.Store.SyncSettings.MasterKeyBase64);

            var passBox = new PasswordBox
            {
                PlaceholderText = hasRoomKey ? "留空则使用当前同步空间密钥加密" : "请输入加密口令（至少 4 位）"
            };
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = "导出加密 JSON",
                Content = passBox,
                PrimaryButtonText = "选择保存位置",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            passphrase = string.IsNullOrWhiteSpace(passBox.Password) ? null : passBox.Password;
            if (passphrase is null && !hasRoomKey)
            {
                App.CurrentApp.MainWindow?.ShowBanner("需要口令", "尚未配对同步空间，请输入加密口令", InfoBarSeverity.Warning);
                return;
            }

            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"nanoneuro_sync_{DateTime.Now:yyyyMMdd_HHmmss}.nnwb.enc"
            };
            picker.FileTypeChoices.Add("NanoNeuro 加密同步文件", [".json"]);
            InitializeWithWindow.Initialize(picker, WindowHelper.GetWindowHandle(App.CurrentApp.MainWindow));
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            var payload = SyncMergeService.BuildSyncPayload(data.Store);
            var wrapper = SyncCryptoService.ExportPayload(payload, data.Store.SyncSettings.MasterKeyBase64, passphrase);
            var json = System.Text.Json.JsonSerializer.Serialize(wrapper, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(file.Path, json);
            App.CurrentApp.MainWindow?.ShowBanner("已导出加密 JSON", file.Path, InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            App.CurrentApp.MainWindow?.ShowBanner("导出失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void ImportEncryptedJsonButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.CurrentApp.MainWindow is null || XamlRoot is null) return;
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                ViewMode = PickerViewMode.List
            };
            picker.FileTypeFilter.Add(".json");
            InitializeWithWindow.Initialize(picker, WindowHelper.GetWindowHandle(App.CurrentApp.MainWindow));
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            var text = await File.ReadAllTextAsync(file.Path);
            var wrapper = System.Text.Json.JsonSerializer.Deserialize<Models.EncryptedFileExportWrapper>(
                text,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (wrapper is null)
            {
                App.CurrentApp.MainWindow?.ShowBanner("导入失败", "无法解析文件内容", InfoBarSeverity.Error);
                return;
            }

            string? passphrase = null;
            if (string.Equals(wrapper.KeyMode, "passphrase", StringComparison.OrdinalIgnoreCase))
            {
                var passBox = new PasswordBox { PlaceholderText = "请输入导出时设置的解密口令" };
                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    RequestedTheme = ActualTheme,
                    Title = "解密导入文件",
                    Content = passBox,
                    PrimaryButtonText = "解密并合并",
                    CloseButtonText = "取消",
                    DefaultButton = ContentDialogButton.Primary
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                passphrase = passBox.Password;
            }

            var data = App.CurrentApp.DataService;
            var imported = SyncCryptoService.ImportPayload(wrapper, data.Store.SyncSettings.MasterKeyBase64, passphrase);
            var (merged, localChanged, _) = SyncMergeService.Merge(data.Store, imported);
            if (localChanged)
            {
                data.ApplyMergedRemoteState(merged);
                App.CurrentApp.FocusTimerService.RefreshFromSyncedSettings();
            }
            if (data.Store.SyncSettings.SyncEnabled && App.CurrentApp.SyncService.IsConfigured)
            {
                _ = App.CurrentApp.SyncService.SyncNowAsync();
            }
            App.CurrentApp.MainWindow?.ShowBanner("导入并合并成功", $"共 {merged.Tasks.Count} 个任务", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            App.CurrentApp.MainWindow?.ShowBanner("导入失败", ex.Message, InfoBarSeverity.Error);
        }
    }
}
