using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Klocman;
using UninstallTools;

namespace BulkCrapUninstaller.Application.ViewModels
{
    public partial class SettingsViewModel : ObservableObject
    {
        private readonly ISettingsService _settingsService;
        private readonly IAppearanceService _appearanceService;
        private readonly ILocalizationService _localizationService;
        private readonly CertificateVerificationService _certificateService;
        private readonly IDialogService _dialogService;
        private readonly IFilePickerService _filePickerService;

        public SettingsViewModel(
            ISettingsService settingsService,
            IAppearanceService appearanceService,
            ILocalizationService localizationService,
            CertificateVerificationService certificateService,
            IDialogService dialogService,
            IFilePickerService filePickerService)
        {
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _appearanceService = appearanceService ?? throw new ArgumentNullException(nameof(appearanceService));
            _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
            _certificateService = certificateService ?? throw new ArgumentNullException(nameof(certificateService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _filePickerService = filePickerService ?? throw new ArgumentNullException(nameof(filePickerService));

            var normalizedLang = string.IsNullOrWhiteSpace(Settings.Language)
                ? string.Empty
                : LocalizationService.NormalizeCultureCode(Settings.Language);
            _selectedLanguage = AvailableLanguages.FirstOrDefault(l =>
                string.Equals(l.Code, normalizedLang, StringComparison.OrdinalIgnoreCase))
                ?? AvailableLanguages[0];

            _customAccentHexInput = Settings.CustomAccentColorHex;
            RefreshAccentPalettePreview();
        }

        public AppSettings Settings => _settingsService.Settings;

        // --- Appearance Options ---
        public IReadOnlyList<AppThemeMode> ThemeModes { get; } = new[]
        {
            AppThemeMode.System,
            AppThemeMode.Light,
            AppThemeMode.Dark
        };

        public IReadOnlyList<AccentColorMode> AccentColorModes { get; } = new[]
        {
            AccentColorMode.System,
            AccentColorMode.Custom
        };

        public IReadOnlyList<WindowBackdropMaterial> BackdropMaterials { get; } = new[]
        {
            WindowBackdropMaterial.Mica,
            WindowBackdropMaterial.MicaAlt,
            WindowBackdropMaterial.Acrylic,
            WindowBackdropMaterial.ThinAcrylic
        };

        public IReadOnlyList<AccentColorSwatch> FluentAccentPresets => AccentColorPaletteGenerator.FluentPresets;

        public IReadOnlyList<LanguageOption> AvailableLanguages => _localizationService.AvailableLanguageOptions;

        public IReadOnlyList<YesNoAsk> YesNoAskOptions { get; } = new[]
        {
            YesNoAsk.Ask,
            YesNoAsk.Yes,
            YesNoAsk.No
        };

        public IReadOnlyList<UninstallerListDoubleClickAction> DoubleClickActions { get; } = new[]
        {
            UninstallerListDoubleClickAction.DoNothing,
            UninstallerListDoubleClickAction.OpenProperties,
            UninstallerListDoubleClickAction.Uninstall
        };

        [ObservableProperty] private int _selectedSectionIndex;
        [ObservableProperty] private LanguageOption _selectedLanguage;
        [ObservableProperty] private string _customAccentHexInput;
        [ObservableProperty] private bool _isCustomAccentHexValid = true;
        [ObservableProperty] private AccentColorPalette _activeAccentPalette = AccentColorPaletteGenerator.Generate(AccentColorPaletteGenerator.DefaultAccentHex);
        [ObservableProperty] private bool _languageRestartRequired;

        public AppThemeMode SelectedThemeMode
        {
            get => Settings.AppThemeMode;
            set
            {
                if (Settings.AppThemeMode == value) return;
                Settings.AppThemeMode = value;
                _appearanceService.ApplyTheme(value);
                _settingsService.Save();
                OnPropertyChanged();
            }
        }

        public bool UseSystemAccentColor
        {
            get => Settings.AccentColorMode == AccentColorMode.System;
            set
            {
                var mode = value ? AccentColorMode.System : AccentColorMode.Custom;
                if (Settings.AccentColorMode == mode) return;
                Settings.AccentColorMode = mode;
                ApplyAccentNow();
                _settingsService.Save();
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsCustomAccentEnabled));
            }
        }

        public bool IsCustomAccentEnabled => Settings.AccentColorMode == AccentColorMode.Custom;

        public WindowBackdropMaterial SelectedBackdropMaterial
        {
            get => Settings.WindowBackdropMaterial;
            set
            {
                if (Settings.WindowBackdropMaterial == value) return;
                Settings.WindowBackdropMaterial = value;
                _appearanceService.ApplyBackdrop(value);
                _settingsService.Save();
                OnPropertyChanged();
            }
        }

        partial void OnCustomAccentHexInputChanged(string value)
        {
            if (RgbColor.TryParseHex(value, out var parsed))
            {
                IsCustomAccentHexValid = true;
                var normalized = parsed.ToHex();
                if (!string.Equals(Settings.CustomAccentColorHex, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    Settings.CustomAccentColorHex = normalized;
                    if (Settings.AccentColorMode != AccentColorMode.Custom)
                    {
                        Settings.AccentColorMode = AccentColorMode.Custom;
                        OnPropertyChanged(nameof(UseSystemAccentColor));
                        OnPropertyChanged(nameof(IsCustomAccentEnabled));
                    }
                    ApplyAccentNow();
                    _settingsService.Save();
                }
            }
            else
            {
                IsCustomAccentHexValid = false;
            }
        }

        partial void OnSelectedLanguageChanged(LanguageOption value)
        {
            if (value == null) return;
            if (!string.Equals(Settings.Language, value.Code, StringComparison.OrdinalIgnoreCase))
            {
                Settings.Language = value.Code;
                _localizationService.ApplyCulture(value.Code);
                _settingsService.Save();
                OnPropertyChanged(nameof(AvailableLanguages));
                LanguageRestartRequired = true;
            }
        }

        [RelayCommand]
        public void SelectAccentSwatch(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return;
            var normalized = AccentColorPaletteGenerator.NormalizeHex(hex);
            Settings.AccentColorMode = AccentColorMode.Custom;
            Settings.CustomAccentColorHex = normalized;
            CustomAccentHexInput = normalized;
            IsCustomAccentHexValid = true;
            OnPropertyChanged(nameof(UseSystemAccentColor));
            OnPropertyChanged(nameof(IsCustomAccentEnabled));
            ApplyAccentNow();
            _settingsService.Save();
        }

        public void SetCustomAccentRgb(byte r, byte g, byte b)
        {
            SelectAccentSwatch(new RgbColor(r, g, b).ToHex());
        }

        [RelayCommand]
        public async Task BrowseBackupDirectoryAsync()
        {
            var folder = await _filePickerService.PickFolderAsync("Select Leftovers Backup Directory", Settings.BackupLeftoversDirectory);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                Settings.BackupLeftoversDirectory = folder;
                _settingsService.Save();
            }
        }

        [RelayCommand]
        public async Task AddCustomProgramDirectoryAsync()
        {
            var folder = await _filePickerService.PickFolderAsync("Add Custom Program Directory");
            if (string.IsNullOrWhiteSpace(folder)) return;

            var existing = string.IsNullOrWhiteSpace(Settings.FoldersCustomProgramDirs)
                ? folder
                : Settings.FoldersCustomProgramDirs.TrimEnd() + Environment.NewLine + folder;
            Settings.FoldersCustomProgramDirs = existing;
            _settingsService.Save();
        }

        [RelayCommand]
        public async Task ClearAppInfoCacheAsync()
        {
            try
            {
                UninstallToolsGlobalConfig.ClearChache();
                await _dialogService.ShowInfoAsync(
                    _localizationService.Get("UI.Settings.CacheClearedTitle", "Cache Cleared"),
                    _localizationService.Get("UI.Settings.AppInfoCacheCleared", "Application information cache has been cleared."));
            }
            catch (Exception ex)
            {
                await _dialogService.ShowExceptionAsync(ex);
            }
        }

        [RelayCommand]
        public async Task ClearCertificateCacheAsync()
        {
            try
            {
                _certificateService.ClearCache();
                await _dialogService.ShowInfoAsync(
                    _localizationService.Get("UI.Settings.CacheClearedTitle", "Cache Cleared"),
                    _localizationService.Get("UI.Settings.CertCacheCleared", "Certificate verification cache has been cleared."));
            }
            catch (Exception ex)
            {
                await _dialogService.ShowExceptionAsync(ex);
            }
        }

        [RelayCommand]
        public async Task ResetAllSettingsAsync()
        {
            var confirmed = await _dialogService.ConfirmAsync(
                _localizationService.Get("UI.Settings.ResetConfirmTitle", "Reset Settings"),
                _localizationService.Get("UI.Settings.ResetConfirmMessage", "Reset all Fluent Uninstaller settings to their default values?"),
                severity: DialogSeverity.Warning);

            if (!confirmed) return;

            _settingsService.Reset();
            CustomAccentHexInput = Settings.CustomAccentColorHex;
            SelectedLanguage = AvailableLanguages[0];
            _appearanceService.ApplyAll(
                Settings.AppThemeMode,
                Settings.AccentColorMode,
                Settings.CustomAccentColorHex,
                Settings.WindowBackdropMaterial);
            RefreshAccentPalettePreview();
            OnPropertyChanged(string.Empty);
        }

        [RelayCommand]
        public void Save()
        {
            _settingsService.Save();
        }

        private void ApplyAccentNow()
        {
            _appearanceService.ApplyAccent(Settings.AccentColorMode, Settings.CustomAccentColorHex);
            RefreshAccentPalettePreview();
        }

        private void RefreshAccentPalettePreview()
        {
            var effectiveHex = Settings.AccentColorMode == AccentColorMode.System
                ? _appearanceService.GetSystemAccentHex()
                : Settings.CustomAccentColorHex;
            ActiveAccentPalette = AccentColorPaletteGenerator.Generate(effectiveHex);
        }
    }
}
