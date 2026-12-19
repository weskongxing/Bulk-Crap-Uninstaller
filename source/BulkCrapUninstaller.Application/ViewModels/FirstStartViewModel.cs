using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BulkCrapUninstaller.Application.ViewModels
{
    /// <summary>
    /// 6-page onboarding wizard matching legacy FirstStartBox with full live localization.
    /// </summary>
    public partial class FirstStartViewModel : ObservableObject, IDisposable
    {
        public const int TotalPages = 6;

        private readonly ISettingsService _settingsService;
        private readonly ILocalizationService _localizationService;
        private bool _isUpdatingLanguage;
        private bool _disposed;

        public FirstStartViewModel(ISettingsService settingsService, ILocalizationService localizationService)
        {
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));

            _selectedLanguage = ResolveLanguageOption(Settings.Language);

            _localizationService.CultureChanged += OnLocalizationCultureChanged;
            RefreshLocalizedText();
        }

        public AppSettings Settings => _settingsService.Settings;
        public IReadOnlyList<LanguageOption> AvailableLanguages => _localizationService.AvailableLanguageOptions;

        [ObservableProperty] private int _currentPage;
        [ObservableProperty] private bool _canCancel = true;
        [ObservableProperty] private LanguageOption _selectedLanguage;
        [ObservableProperty] private bool _openSettingsOnFinish;
        [ObservableProperty] private string _pageTitle = string.Empty;
        [ObservableProperty] private string _pageSubtitle = string.Empty;
        [ObservableProperty] private string _pageProgressText = string.Empty;
        [ObservableProperty] private string _nextOrFinishButtonText = string.Empty;

        public bool CanGoBack => CurrentPage > 0;
        public bool CanGoNext => CurrentPage + 1 < TotalPages;
        public bool IsFinalPage => CurrentPage == TotalPages - 1;
        public string ProgressText => $"{CurrentPage + 1} / {TotalPages}";

        public event EventHandler<bool>? Completed;
        public event EventHandler? LanguageChangedRestartRequested;

        partial void OnCurrentPageChanged(int value)
        {
            OnPropertyChanged(nameof(CanGoBack));
            OnPropertyChanged(nameof(CanGoNext));
            OnPropertyChanged(nameof(IsFinalPage));
            OnPropertyChanged(nameof(ProgressText));
            RefreshLocalizedText();
        }

        partial void OnSelectedLanguageChanged(LanguageOption value)
        {
            if (value == null || _isUpdatingLanguage)
                return;

            ApplySelectedLanguage(value.Code);
        }

        /// <summary>
        /// Immediately applies the chosen language code (or empty string for Follow System),
        /// updates all localized resource managers via <see cref="ILocalizationService.ApplyCulture(string?)"/>,
        /// refreshes all wizard text, and persists the setting immediately.
        /// </summary>
        public void ApplySelectedLanguage(string? cultureCode)
        {
            var normalized = string.IsNullOrWhiteSpace(cultureCode)
                ? string.Empty
                : LocalizationService.NormalizeCultureCode(cultureCode);

            var previousNormalized = string.IsNullOrWhiteSpace(Settings.Language)
                ? string.Empty
                : LocalizationService.NormalizeCultureCode(Settings.Language);

            _isUpdatingLanguage = true;
            try
            {
                Settings.Language = normalized;
                _localizationService.ApplyCulture(normalized);
                _settingsService.Save();

                // Re-sync SelectedLanguage to match the newly localized LanguageOption labels
                _selectedLanguage = ResolveLanguageOption(normalized);
                OnPropertyChanged(nameof(AvailableLanguages));
                OnPropertyChanged(nameof(SelectedLanguage));
                RefreshLocalizedText();

                if (!string.Equals(previousNormalized, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    LanguageChangedRestartRequested?.Invoke(this, EventArgs.Empty);
                }
            }
            finally
            {
                _isUpdatingLanguage = false;
            }
        }

        public void ApplySelectedLanguage(LanguageOption? option) => ApplySelectedLanguage(option?.Code);

        public void RefreshLocalizedText()
        {
            PageProgressText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.Get("UI.FirstStart.PageProgressFormat", "Page {0} / {1}"),
                CurrentPage + 1,
                TotalPages);

            PageTitle = _localizationService.Get($"UI.FirstStart.Page{CurrentPage}Title", "Welcome to Fluent Uninstaller");
            PageSubtitle = _localizationService.Get($"UI.FirstStart.Page{CurrentPage}Subtitle", string.Empty);
            NextOrFinishButtonText = IsFinalPage
                ? _localizationService.Get("UI.Common.Finish", "Finish")
                : _localizationService.Get("UI.Common.Next", "Next");
        }

        [RelayCommand]
        public void GoNext()
        {
            if (CurrentPage + 1 < TotalPages)
                CurrentPage++;
        }

        [RelayCommand]
        public void GoPrevious()
        {
            if (CurrentPage > 0)
                CurrentPage--;
        }

        [RelayCommand]
        public void Finish()
        {
            var chosenCode = SelectedLanguage?.Code ?? Settings.Language ?? string.Empty;
            var normalized = string.IsNullOrWhiteSpace(chosenCode)
                ? string.Empty
                : LocalizationService.NormalizeCultureCode(chosenCode);

            if (!string.Equals(Settings.Language, normalized, StringComparison.OrdinalIgnoreCase))
            {
                Settings.Language = normalized;
                _localizationService.ApplyCulture(normalized);
            }

            Settings.MiscFirstRun = false;
            _settingsService.Save();
            Completed?.Invoke(this, OpenSettingsOnFinish);
        }

        [RelayCommand]
        public void Cancel()
        {
            if (!CanCancel) return;
            Completed?.Invoke(this, false);
        }

        private LanguageOption ResolveLanguageOption(string? languageCode)
        {
            var options = AvailableLanguages;
            if (string.IsNullOrWhiteSpace(languageCode))
                return options[0];

            var normalized = LocalizationService.NormalizeCultureCode(languageCode);
            return options.FirstOrDefault(l =>
                       string.Equals(l.Code, normalized, StringComparison.OrdinalIgnoreCase))
                   ?? options.FirstOrDefault(l =>
                       string.Equals(l.Code, languageCode, StringComparison.OrdinalIgnoreCase))
                   ?? options[0];
        }

        private void OnLocalizationCultureChanged(object? sender, CultureInfo culture)
        {
            if (_disposed) return;
            RefreshLocalizedText();
            if (!_isUpdatingLanguage)
            {
                _isUpdatingLanguage = true;
                try
                {
                    _selectedLanguage = ResolveLanguageOption(Settings.Language);
                    OnPropertyChanged(nameof(AvailableLanguages));
                    OnPropertyChanged(nameof(SelectedLanguage));
                }
                finally
                {
                    _isUpdatingLanguage = false;
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _localizationService.CultureChanged -= OnLocalizationCultureChanged;
            GC.SuppressFinalize(this);
        }
    }
}
