using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.ViewModels;
using BulkCrapUninstaller.WinUI.Converters;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;

namespace BulkCrapUninstaller.WinUI.Views.Windows;

public sealed partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _vm;
    private bool _isInitialized;
    private bool _isClosed;
    private bool _syncing = true;

    public SettingsWindow(SettingsViewModel viewModel, int initialSectionIndex = 0)
    {
        _vm = viewModel;
        InitializeComponent();
        _isInitialized = true;

        Helpers.Win32Interop.ApplyAppIcon(this);
        TitleBarHelper.Configure(this, AppTitleBar, tall: false);

        var appWindow = Helpers.Win32Interop.GetAppWindow(this);
        appWindow.Resize(new SizeInt32(1060, 740));

        BuildSwatches();
        LoadFromViewModel();
        SelectSection(Math.Clamp(initialSectionIndex, 0, 5));
        SettingsScrollViewer.Loaded += (_, _) => UpdateCenteredContentWidth();

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        Closed += OnWindowClosed;
    }

    private void SettingsScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateCenteredContentWidth();
    }

    private void UpdateCenteredContentWidth()
    {
        var viewport = SettingsScrollViewer.ViewportWidth;
        if (viewport <= 0)
            viewport = SettingsScrollViewer.ActualWidth;
        if (viewport <= 0)
            return;

        // Clamp content width to 860px max and leave symmetric 24px side margins on narrow windows.
        SettingsContentHost.Width = Math.Min(860.0, Math.Max(300.0, viewport - 48.0));
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosed) return;
            if (args.PropertyName == nameof(SettingsViewModel.LanguageRestartRequired))
            {
                LanguageRestartBar.IsOpen = _vm.LanguageRestartRequired;
                SyncAccentControls();
            }
            else if (args.PropertyName == nameof(SettingsViewModel.ActiveAccentPalette))
                RefreshShadeRamp();
            else if (string.IsNullOrEmpty(args.PropertyName))
                LoadFromViewModel();
        });
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.SaveCommand.Execute(null);
    }

    private void BuildSwatches()
    {
        SwatchesGrid.Children.Clear();
        SwatchesGrid.RowDefinitions.Clear();
        SwatchesGrid.ColumnDefinitions.Clear();

        const int columns = 7;
        var presets = _vm.FluentAccentPresets;
        var rows = (int)Math.Ceiling(presets.Count / (double)columns);
        for (var r = 0; r < rows; r++)
            SwatchesGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < columns; c++)
            SwatchesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        for (var i = 0; i < presets.Count; i++)
        {
            var preset = presets[i];
            HexToBrushConverter.TryParseHexColor(preset.Hex, out var color);
            var btn = new Button
            {
                Width = 28,
                Height = 28,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(color),
                BorderThickness = new Thickness(0),
                BorderBrush = new SolidColorBrush(Colors.Transparent),
                Tag = preset.Hex
            };
            ToolTipService.SetToolTip(btn, $"{preset.Name} ({preset.Hex})");
            btn.Click += (s, _) =>
            {
                if (s is Button { Tag: string hex })
                {
                    _vm.SelectAccentSwatchCommand.Execute(hex);
                    SyncAccentControls();
                }
            };
            Grid.SetRow(btn, i / columns);
            Grid.SetColumn(btn, i % columns);
            SwatchesGrid.Children.Add(btn);
        }
    }

    private void LoadFromViewModel()
    {
        _syncing = true;
        try
        {
            var s = _vm.Settings;

            // Section 0: Appearance
            SelectComboByTag(ThemeModeCombo, _vm.SelectedThemeMode.ToString());
            SelectComboByTag(BackdropCombo, _vm.SelectedBackdropMaterial.ToString());
            FollowSystemAccentToggle.IsOn = _vm.UseSystemAccentColor;
            HexInputBox.Text = _vm.CustomAccentHexInput;
            if (HexToBrushConverter.TryParseHexColor(s.CustomAccentColorHex, out var accentColor))
                AccentColorPicker.Color = accentColor;
            ColorblindToggle.IsOn = s.MiscColorblind;
            LanguageCombo.ItemsSource = _vm.AvailableLanguages;
            LanguageCombo.SelectedItem = _vm.SelectedLanguage;
            LanguageRestartBar.IsOpen = _vm.LanguageRestartRequired;
            RefreshShadeRamp();

            // Section 1: Behavior
            SelectComboByTag(DoubleClickCombo, s.UninstallerListDoubleClickAction.ToString());
            SelectComboByTag(RestorePointCombo, s.MessagesRestorePoints.ToString());
            SelectComboByTag(RemoveJunkCombo, s.MessagesRemoveJunk.ToString());
            SelectComboByTag(BackupLeftoversCombo, s.BackupLeftovers.ToString());
            BackupDirBox.Text = s.BackupLeftoversDirectory ?? string.Empty;
            IntelligentSortToggle.IsOn = s.AdvancedIntelligentUninstallerSorting;
            SimulateModeToggle.IsOn = s.AdvancedSimulate;
            DisableProtectionToggle.IsOn = s.AdvancedDisableProtection;
            AutoLoadDefaultListToggle.IsOn = s.MiscAutoLoadDefaultList;
            CheckUpdatesToggle.IsOn = s.MiscCheckForUpdates;

            // Section 2: Uninstallation & Concurrency
            PreventShutdownToggle.IsOn = s.UninstallPreventShutdown;
            ConcurrencyToggle.IsOn = s.UninstallConcurrency;
            MaxConcurrentBox.Value = Math.Clamp(s.UninstallConcurrentMaxCount, 1, 16);
            OneLoudToggle.IsOn = s.UninstallConcurrentOneLoud;
            QuietRetryToggle.IsOn = s.QuietRetryFailedOnce;
            QuietAutoKillToggle.IsOn = s.QuietAutoKillStuck;
            QuietAutomatizationToggle.IsOn = s.QuietAutomatization;
            QuietDaemonToggle.IsOn = s.QuietUseDaemon;

            // Section 3: Scan Sources & Folders
            ScanRegistryToggle.IsOn = s.ScanRegistry;
            ScanStoreAppsToggle.IsOn = s.ScanStoreApps;
            ScanSteamToggle.IsOn = s.ScanSteam;
            ScanChocoToggle.IsOn = s.ScanChocolatey;
            ScanScoopToggle.IsOn = s.ScanScoop;
            ScanOculusToggle.IsOn = s.ScanOculus;
            ScanWinFeaturesToggle.IsOn = s.ScanWinFeatures;
            ScanWinUpdatesToggle.IsOn = s.ScanWinUpdates;
            ScanDrivesToggle.IsOn = s.ScanDrives;
            FoldersAutoDetectToggle.IsOn = s.FoldersAutoDetect;
            FoldersRemovableToggle.IsOn = s.FoldersScanRemovable;
            CustomDirsBox.Text = s.FoldersCustomProgramDirs ?? string.Empty;

            // Section 4: External Commands
            ExternalEnableToggle.IsOn = s.ExternalEnable;
            ExternalPreBox.Text = s.ExternalPreCommands ?? string.Empty;
            ExternalPostBox.Text = s.ExternalPostCommands ?? string.Empty;

            // Section 5: Caches & Advanced
            CacheAppInfoToggle.IsOn = s.CacheAppInfo;
            CacheCertToggle.IsOn = s.CacheCertificates;
            SendStatsToggle.IsOn = s.MiscSendStatistics;
            DebugModeToggle.IsOn = s.Debug;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SyncAccentControls()
    {
        _syncing = true;
        try
        {
            FollowSystemAccentToggle.IsOn = _vm.UseSystemAccentColor;
            HexInputBox.Text = _vm.CustomAccentHexInput;
            if (HexToBrushConverter.TryParseHexColor(_vm.Settings.CustomAccentColorHex, out var color))
                AccentColorPicker.Color = color;
            RefreshShadeRamp();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RefreshShadeRamp()
    {
        ShadeRampPanel.Children.Clear();
        var p = _vm.ActiveAccentPalette;

        AccentStatusDot.Background = new SolidColorBrush(Color.FromArgb(255, p.Base.R, p.Base.G, p.Base.B));
        var modeText = _vm.UseSystemAccentColor
            ? UiLocalizer.T("UI.Settings.FollowSystem", "Follow System")
            : UiLocalizer.T("UI.Settings.Custom", "Custom");
        AccentStatusLabel.Text = $"{modeText} ({p.Base.ToHex()})";

        // Highlight ONLY the currently selected preset swatch with a clean ring; keep all unselected swatches borderless.
        var activeHex = p.Base.ToHex();
        var activeBorderBrush = Microsoft.UI.Xaml.Application.Current?.Resources.TryGetValue(
            "TextFillColorPrimaryBrush", out var bObj) == true && bObj is Brush tb
            ? tb
            : new SolidColorBrush(Colors.White);
        var transparentBrush = new SolidColorBrush(Colors.Transparent);
        foreach (var child in SwatchesGrid.Children)
        {
            if (child is Button swatchBtn && swatchBtn.Tag is string hex)
            {
                var isSelected = !_vm.UseSystemAccentColor &&
                    string.Equals(hex, activeHex, StringComparison.OrdinalIgnoreCase);
                swatchBtn.BorderThickness = isSelected ? new Thickness(2) : new Thickness(0);
                swatchBtn.BorderBrush = isSelected ? activeBorderBrush : transparentBrush;
            }
        }

        var shades = new (string Label, RgbColor Color)[]
        {
            ("Dark 3", p.Dark3),
            ("Dark 2", p.Dark2),
            ("Dark 1", p.Dark1),
            ("Base", p.Base),
            ("Light 1", p.Light1),
            ("Light 2", p.Light2),
            ("Light 3", p.Light3)
        };

        foreach (var (label, rgb) in shades)
        {
            var pill = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromArgb(255, rgb.R, rgb.G, rgb.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 128, 128, 128)),
                BorderThickness = new Thickness(1)
            };
            ToolTipService.SetToolTip(pill, $"{label}: {rgb.ToHex()}");
            ShadeRampPanel.Children.Add(pill);
        }
    }

    public void SelectSection(int index)
    {
        if (!_isInitialized) return;
        SectionAppearance.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        SectionBehavior.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        SectionUninstall.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        SectionScan.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        SectionExternal.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
        SectionAdvanced.Visibility = index == 5 ? Visibility.Visible : Visibility.Collapsed;

        if (index >= 0 && index < SettingsNav.MenuItems.Count)
            SettingsNav.SelectedItem = SettingsNav.MenuItems[index];
    }

    private void SettingsNav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (!_isInitialized) return;
        if (args.SelectedItem is NavigationViewItem { Tag: string tag } && int.TryParse(tag, out var idx))
            SelectSection(idx);
    }

    private void ThemeModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (ThemeModeCombo.SelectedItem is ComboBoxItem { Tag: string tag } && Enum.TryParse<AppThemeMode>(tag, out var mode))
            _vm.SelectedThemeMode = mode;
    }

    private void BackdropCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (BackdropCombo.SelectedItem is ComboBoxItem { Tag: string tag } && Enum.TryParse<WindowBackdropMaterial>(tag, out var mat))
            _vm.SelectedBackdropMaterial = mat;
    }

    private void FollowSystemAccentToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _vm.UseSystemAccentColor = FollowSystemAccentToggle.IsOn;
        RefreshShadeRamp();
    }

    private void HexInputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        _vm.CustomAccentHexInput = HexInputBox.Text;
        if (HexToBrushConverter.TryParseHexColor(_vm.Settings.CustomAccentColorHex, out var color))
        {
            _syncing = true;
            AccentColorPicker.Color = color;
            FollowSystemAccentToggle.IsOn = _vm.UseSystemAccentColor;
            _syncing = false;
        }
        RefreshShadeRamp();
    }

    private void AccentColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (_syncing) return;
        var c = args.NewColor;
        _vm.SetCustomAccentRgb(c.R, c.G, c.B);
        _syncing = true;
        HexInputBox.Text = _vm.CustomAccentHexInput;
        FollowSystemAccentToggle.IsOn = false;
        _syncing = false;
        RefreshShadeRamp();
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (LanguageCombo.SelectedItem is LanguageOption opt)
        {
            _vm.SelectedLanguage = opt;
            UiLocalizer.ApplyToWindow(this);
            RefreshShadeRamp();
        }
    }

    private void BehaviorCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        var s = _vm.Settings;
        if (DoubleClickCombo.SelectedItem is ComboBoxItem { Tag: string dc } && Enum.TryParse<UninstallerListDoubleClickAction>(dc, out var dca))
            s.UninstallerListDoubleClickAction = dca;
        if (RestorePointCombo.SelectedItem is ComboBoxItem { Tag: string rp } && Enum.TryParse<Klocman.YesNoAsk>(rp, out var rpa))
            s.MessagesRestorePoints = rpa;
        if (RemoveJunkCombo.SelectedItem is ComboBoxItem { Tag: string rj } && Enum.TryParse<Klocman.YesNoAsk>(rj, out var rja))
            s.MessagesRemoveJunk = rja;
        if (BackupLeftoversCombo.SelectedItem is ComboBoxItem { Tag: string bl } && Enum.TryParse<Klocman.YesNoAsk>(bl, out var bla))
            s.BackupLeftovers = bla;
        _vm.SaveCommand.Execute(null);
    }

    private void GeneralToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        var s = _vm.Settings;
        s.MiscColorblind = ColorblindToggle.IsOn;
        s.AdvancedIntelligentUninstallerSorting = IntelligentSortToggle.IsOn;
        s.AdvancedSimulate = SimulateModeToggle.IsOn;
        s.AdvancedDisableProtection = DisableProtectionToggle.IsOn;
        s.MiscAutoLoadDefaultList = AutoLoadDefaultListToggle.IsOn;
        s.MiscCheckForUpdates = CheckUpdatesToggle.IsOn;

        s.UninstallPreventShutdown = PreventShutdownToggle.IsOn;
        s.UninstallConcurrency = ConcurrencyToggle.IsOn;
        s.UninstallConcurrentOneLoud = OneLoudToggle.IsOn;
        s.QuietRetryFailedOnce = QuietRetryToggle.IsOn;
        s.QuietAutoKillStuck = QuietAutoKillToggle.IsOn;
        s.QuietAutomatization = QuietAutomatizationToggle.IsOn;
        s.QuietUseDaemon = QuietDaemonToggle.IsOn;

        s.ScanRegistry = ScanRegistryToggle.IsOn;
        s.ScanStoreApps = ScanStoreAppsToggle.IsOn;
        s.ScanSteam = ScanSteamToggle.IsOn;
        s.ScanChocolatey = ScanChocoToggle.IsOn;
        s.ScanScoop = ScanScoopToggle.IsOn;
        s.ScanOculus = ScanOculusToggle.IsOn;
        s.ScanWinFeatures = ScanWinFeaturesToggle.IsOn;
        s.ScanWinUpdates = ScanWinUpdatesToggle.IsOn;
        s.ScanDrives = ScanDrivesToggle.IsOn;
        s.FoldersAutoDetect = FoldersAutoDetectToggle.IsOn;
        s.FoldersScanRemovable = FoldersRemovableToggle.IsOn;

        s.ExternalEnable = ExternalEnableToggle.IsOn;
        s.CacheAppInfo = CacheAppInfoToggle.IsOn;
        s.CacheCertificates = CacheCertToggle.IsOn;
        s.MiscSendStatistics = SendStatsToggle.IsOn;
        s.Debug = DebugModeToggle.IsOn;

        _vm.SaveCommand.Execute(null);
    }

    private void MaxConcurrentBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_syncing || double.IsNaN(args.NewValue)) return;
        _vm.Settings.UninstallConcurrentMaxCount = Math.Clamp((int)args.NewValue, 1, 16);
        _vm.SaveCommand.Execute(null);
    }

    private void TextSetting_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        var s = _vm.Settings;
        s.BackupLeftoversDirectory = BackupDirBox.Text;
        s.FoldersCustomProgramDirs = CustomDirsBox.Text;
        s.ExternalPreCommands = ExternalPreBox.Text;
        s.ExternalPostCommands = ExternalPostBox.Text;
    }

    private async void BrowseBackupDir_Click(object sender, RoutedEventArgs e)
    {
        await _vm.BrowseBackupDirectoryCommand.ExecuteAsync(null);
        DispatcherQueue.TryEnqueue(() => BackupDirBox.Text = _vm.Settings.BackupLeftoversDirectory ?? string.Empty);
    }

    private async void AddCustomDir_Click(object sender, RoutedEventArgs e)
    {
        await _vm.AddCustomProgramDirectoryCommand.ExecuteAsync(null);
        DispatcherQueue.TryEnqueue(() => CustomDirsBox.Text = _vm.Settings.FoldersCustomProgramDirs ?? string.Empty);
    }

    private void ClearAppCache_Click(object sender, RoutedEventArgs e) => _vm.ClearAppInfoCacheCommand.Execute(null);
    private void ClearCertCache_Click(object sender, RoutedEventArgs e) => _vm.ClearCertificateCacheCommand.Execute(null);
    private void ResetAll_Click(object sender, RoutedEventArgs e) => _vm.ResetAllSettingsCommand.Execute(null);

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem cbi && string.Equals(cbi.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = cbi;
                return;
            }
        }
    }
}
