using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using UninstallTools.Lists;

namespace BulkCrapUninstaller.Application.Localization
{
    public sealed record LanguageOption(string Code, string DisplayName, string NativeName, CultureInfo? Culture)
    {
        public string Label => string.IsNullOrEmpty(Code)
            ? DisplayName
            : (string.Equals(NativeName, DisplayName, StringComparison.OrdinalIgnoreCase)
                ? NativeName
                : $"{NativeName} ({DisplayName})");

        public override string ToString() => Label;
    }

    /// <summary>
    /// Observable indexer allowing XAML bindings ({Binding [UI.Menu.File]}) to refresh live when culture changes.
    /// </summary>
    public sealed class LocalizationProvider : INotifyPropertyChanged
    {
        private readonly Func<string, string?, string> _resolver;

        public LocalizationProvider(Func<string, string?, string> resolver)
        {
            _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        }

        public string this[string key] => _resolver(key, null);

        public event PropertyChangedEventHandler? PropertyChanged;

        public void NotifyCultureChanged()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    public interface ILocalizationService
    {
        IReadOnlyList<CultureInfo> SupportedCultures { get; }
        IReadOnlyList<LanguageOption> AvailableLanguageOptions { get; }
        CultureInfo CurrentCulture { get; }
        LocalizationProvider Strings { get; }

        void InitializeFromSettings();
        void ApplyCulture(string? cultureName);
        void ApplyCulture(CultureInfo culture);

        string Get(string key, string? fallback = null, CultureInfo? culture = null);
        string GetComparisonMethodName(ComparisonMethod method, CultureInfo? culture = null);
        string GetLocalisable(string key, CultureInfo? culture = null);
        string GetUiString(string key, string? fallback = null, CultureInfo? culture = null);

        event EventHandler<CultureInfo>? CultureChanged;
    }
}
