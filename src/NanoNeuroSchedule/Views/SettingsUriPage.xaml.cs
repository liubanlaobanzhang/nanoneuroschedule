using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NanoNeuroSchedule.Helpers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.System;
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
        Loaded += (_, _) =>
        {
            App.CurrentApp.DataService.DataChanged += OnDataChanged;
            RefreshUi();
        };
        Unloaded += (_, _) =>
        {
            App.CurrentApp.DataService.DataChanged -= OnDataChanged;
        };
    }

    private void OnDataChanged(object? sender, EventArgs e) => RefreshUriAliasUi();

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

    private void ClearPasskeyButton_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.SecurityAuthService.ClearPasskey();
        ShowPasskeyResult("已清除");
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

    private void ExecuteUriButton_Click(object sender, RoutedEventArgs e)
    {
        var raw = UriInputBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(raw))
        {
            App.CurrentApp.MainWindow?.ExecuteUri(raw);
        }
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

                var tagBadge = new Border
                {
                    Style = Ui.S("ChipBorderStyle"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = capturedAlias.Alias,
                        FontFamily = monoFont,
                        FontSize = 12,
                        IsTextSelectionEnabled = true
                    }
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

                var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(2, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Grid.SetColumn(tagBadge, 0);
                tagBadge.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetColumn(arrowText, 1);
                Grid.SetColumn(folderCombo, 2);
                Grid.SetColumn(deleteBtn, 3);

                row.Children.Add(tagBadge);
                row.Children.Add(arrowText);
                row.Children.Add(folderCombo);
                row.Children.Add(deleteBtn);

                UriAliasListPanel.Children.Add(row);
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
}
