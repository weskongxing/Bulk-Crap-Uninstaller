using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Resources;
using Klocman.Tools;
using UninstallTools;
using UninstallTools.Lists;

namespace BulkCrapUninstaller.Application.Localization
{
    /// <summary>
    /// Manages 22-language + English localization across BulkCrapUninstaller.Application (Localisable &amp; UiStrings),
    /// UninstallTools, and KlocTools, with live CultureChanged notifications, runtime Languages\ folder scanning,
    /// and observable LocalizationProvider indexer.
    /// </summary>
    public sealed class LocalizationService : ILocalizationService
    {
        public static readonly IReadOnlyList<string> BundledCultureCodes = new[]
        {
            "en-US",
            "ar",
            "cs",
            "de",
            "el",
            "es",
            "fr",
            "hu",
            "it",
            "ja",
            "ko",
            "nl",
            "pl",
            "pt",
            "pt-BR",
            "ru",
            "sl",
            "sv",
            "tr",
            "uk",
            "vi",
            "zh-Hans",
            "zh-Hant"
        };

        private static readonly CultureInfo EnUsCulture = CultureInfo.GetCultureInfo("en-US");
        private static readonly PropertyInfo? UninstallToolsLocalisationCultureProp =
            typeof(ApplicationUninstallerEntry).Assembly
                .GetType("UninstallTools.Properties.Localisation")
                ?.GetProperty("Culture", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly PropertyInfo? KlocToolsButtonsCultureProp =
            typeof(Klocman.Properties.Localisation).Assembly
                .GetType("Klocman.Resources.Buttons")
                ?.GetProperty("Culture", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private readonly ISettingsService _settingsService;
        private readonly List<CultureInfo> _supportedCultures;

        public LocalizationService(ISettingsService settingsService)
        {
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            SatelliteAssemblyResolver.Install();
            _supportedCultures = GetAvailableCultures().ToList();

            CurrentCulture = ResolveSupportedCulture(GetSystemUiCulture().Name) ?? EnUsCulture;
            Strings = new LocalizationProvider((key, fallback) => Get(key, fallback));
        }

        [DllImport("kernel32.dll")]
        private static extern ushort GetUserDefaultUILanguage();

        /// <summary>
        /// Returns the real OS user UI culture independent of any startup CurrentUICulture override.
        /// </summary>
        public static CultureInfo GetSystemUiCulture()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    var langId = GetUserDefaultUILanguage();
                    if (langId != 0)
                        return CultureInfo.GetCultureInfo(langId);
                }
            }
            catch
            {
                // Fallback below
            }

            return CultureInfo.InstalledUICulture;
        }

        /// <summary>
        /// Normalizes regional/script culture aliases (e.g. zh-CN -> zh-Hans, zh-TW -> zh-Hant, en -> en-US)
        /// so language dropdowns never show duplicate entries and resource probing is deterministic.
        /// </summary>
        public static string NormalizeCultureCode(string? code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return string.Empty;

            var trimmed = code.Trim();
            if (trimmed.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("zh-CN", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("zh-SG", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("zh", StringComparison.OrdinalIgnoreCase))
            {
                return "zh-Hans";
            }

            if (trimmed.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("zh-HK", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("zh-MO", StringComparison.OrdinalIgnoreCase))
            {
                return "zh-Hant";
            }

            if (trimmed.Equals("en", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
            {
                return "en-US";
            }

            if (trimmed.StartsWith("pt-BR", StringComparison.OrdinalIgnoreCase))
                return "pt-BR";

            return trimmed;
        }

        /// <summary>
        /// Discovers available cultures by scanning &lt;BaseDirectory&gt;\Languages\ (with fallback to &lt;BaseDirectory&gt;
        /// and <see cref="BundledCultureCodes"/>), normalizing Chinese script codes and removing duplicates.
        /// </summary>
        public static IReadOnlyList<CultureInfo> GetAvailableCultures(string? baseDirectory = null)
        {
            var discoveredCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "en-US" };
            var baseDir = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
            var satelliteDllName = typeof(UiStrings).Assembly.GetName().Name + ".resources.dll";

            void ScanRoot(string rootDir)
            {
                if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
                    return;

                try
                {
                    foreach (var subDir in Directory.EnumerateDirectories(rootDir))
                    {
                        var folderName = Path.GetFileName(subDir);
                        if (string.IsNullOrWhiteSpace(folderName))
                            continue;

                        if (File.Exists(Path.Combine(subDir, satelliteDllName)))
                        {
                            var normalized = NormalizeCultureCode(folderName);
                            if (!string.IsNullOrEmpty(normalized))
                                discoveredCodes.Add(normalized);
                        }
                    }
                }
                catch
                {
                    // Ignore unreadable folders
                }
            }

            // Primary: relocated <BaseDirectory>\Languages\<culture>\
            ScanRoot(SatelliteAssemblyResolver.GetLanguagesDirectory(baseDir));

            // Fallback: legacy/test <BaseDirectory>\<culture>\
            if (discoveredCodes.Count <= 1)
                ScanRoot(baseDir);

            // Always include bundled cultures (handles single-file/test runs where satellites may not be copied)
            foreach (var code in BundledCultureCodes)
                discoveredCodes.Add(NormalizeCultureCode(code));

            return discoveredCodes
                .Select(code =>
                {
                    try { return CultureInfo.GetCultureInfo(code); }
                    catch { return null; }
                })
                .Where(c => c != null)
                .Cast<CultureInfo>()
                .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(c => c.EnglishName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public IReadOnlyList<CultureInfo> SupportedCultures => _supportedCultures;

        public LocalizationProvider Strings { get; }

        public IReadOnlyList<LanguageOption> AvailableLanguageOptions
        {
            get
            {
                var defaultLabel = Get("UI.Settings.FollowSystem", Localisable.DefaultLanguage);
                var list = new List<LanguageOption>(_supportedCultures.Count + 1)
                {
                    new(string.Empty, defaultLabel, defaultLabel, null)
                };

                foreach (var c in _supportedCultures)
                {
                    var fresh = CultureInfo.GetCultureInfo(c.Name);
                    var cleanNative = FormatCleanNativeName(fresh);
                    list.Add(new LanguageOption(fresh.Name, cleanNative, cleanNative, fresh));
                }

                return list;
            }
        }

        /// <summary>
        /// Formats a clean native language name without redundant translated parentheses
        /// (e.g., "日本語", "Deutsch", "Français", "Русский") while preserving genuine script/region
        /// qualifiers ("中文(简体)", "中文(繁體)", "English (United States)", "Português (Brasil)", "Português (Portugal)").
        /// </summary>
        public static string FormatCleanNativeName(CultureInfo culture)
        {
            if (culture == null) throw new ArgumentNullException(nameof(culture));

            if (culture.Name.Equals("pt", StringComparison.OrdinalIgnoreCase))
                return "Português (Portugal)";

            var native = culture.NativeName;
            if (string.IsNullOrWhiteSpace(native))
                return culture.Name;

            if (char.IsLower(native[0]))
                return char.ToUpper(native[0], culture) + native.Substring(1);

            return native;
        }

        public CultureInfo CurrentCulture { get; private set; }

        public event EventHandler<CultureInfo>? CultureChanged;

        public void InitializeFromSettings()
        {
            var configured = _settingsService.Settings.Language;
            if (!string.IsNullOrWhiteSpace(configured))
            {
                var matched = ResolveSupportedCulture(configured);
                if (matched != null)
                {
                    ApplyCulture(matched);
                    return;
                }

                _settingsService.Settings.Language = string.Empty;
            }

            var systemCulture = ResolveSupportedCulture(GetSystemUiCulture().Name) ?? EnUsCulture;
            ApplyCulture(systemCulture);
        }

        public void ApplyCulture(string? cultureName)
        {
            if (string.IsNullOrWhiteSpace(cultureName))
            {
                var systemCulture = ResolveSupportedCulture(GetSystemUiCulture().Name) ?? EnUsCulture;
                ApplyCulture(systemCulture);
                return;
            }

            var target = ResolveSupportedCulture(cultureName) ?? EnUsCulture;
            ApplyCulture(target);
        }

        public void ApplyCulture(CultureInfo culture)
        {
            if (culture == null) throw new ArgumentNullException(nameof(culture));

            var resolved = ResolveSupportedCulture(culture.Name) ?? culture;
            CurrentCulture = resolved;

            try
            {
                ProcessTools.SetDefaultCulture(resolved);
            }
            catch
            {
                // Fallback below
            }

            CultureInfo.DefaultThreadCurrentCulture = resolved;
            CultureInfo.DefaultThreadCurrentUICulture = resolved;
            CultureInfo.CurrentCulture = resolved;
            CultureInfo.CurrentUICulture = resolved;
            Thread.CurrentThread.CurrentCulture = resolved;
            Thread.CurrentThread.CurrentUICulture = resolved;

            // Explicitly propagate to ALL localized resource assemblies (Application, UninstallTools, KlocTools)
            Localisable.Culture = resolved;
            UiStrings.Culture = resolved;
            Klocman.Properties.Localisation.Culture = resolved;
            Klocman.Resources.CommonStrings.Culture = resolved;
            try { KlocToolsButtonsCultureProp?.SetValue(null, resolved); } catch { }
            try { UninstallToolsLocalisationCultureProp?.SetValue(null, resolved); } catch { }

            Strings.NotifyCultureChanged();
            CultureChanged?.Invoke(this, resolved);
        }

        public string Get(string key, string? fallback = null, CultureInfo? culture = null)
        {
            if (string.IsNullOrEmpty(key))
                return fallback ?? string.Empty;

            var targetCulture = culture != null
                ? (ResolveSupportedCulture(culture.Name) ?? culture)
                : CurrentCulture;

            var uiVal = UiStrings.ResourceManager.GetString(key, targetCulture);
            if (!string.IsNullOrEmpty(uiVal))
                return uiVal;

            var locVal = Localisable.ResourceManager.GetString(key, targetCulture);
            if (!string.IsNullOrEmpty(locVal))
                return locVal;

            var neutralUi = UiStrings.ResourceManager.GetString(key, CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(neutralUi))
                return neutralUi;

            var neutralLoc = Localisable.ResourceManager.GetString(key, CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(neutralLoc))
                return neutralLoc;

            return fallback ?? key;
        }

        public string GetComparisonMethodName(ComparisonMethod method, CultureInfo? culture = null) =>
            Get($"UI.ComparisonMethod.{method}", method.ToString(), culture);

        public string GetLocalisable(string key, CultureInfo? culture = null) =>
            Localisable.GetString(key, culture != null ? (ResolveSupportedCulture(culture.Name) ?? culture) : CurrentCulture);

        public string GetUiString(string key, string? fallback = null, CultureInfo? culture = null) =>
            UiStrings.GetString(key, fallback, culture != null ? (ResolveSupportedCulture(culture.Name) ?? culture) : CurrentCulture);

        private CultureInfo? ResolveSupportedCulture(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return null;

            var normalized = NormalizeCultureCode(name);

            // 1. Exact match on normalized name
            var exact = _supportedCultures.FirstOrDefault(c =>
                c.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            if (exact != null)
                return exact;

            // 2. Exact match on raw name
            var rawExact = _supportedCultures.FirstOrDefault(c =>
                c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (rawExact != null)
                return rawExact;

            // 3. Two-letter ISO language match (e.g. de-DE -> de, fr-CA -> fr, en-GB -> en-US, pt-PT -> pt)
            try
            {
                var requested = CultureInfo.GetCultureInfo(normalized);
                var twoLetter = requested.TwoLetterISOLanguageName;
                if (twoLetter.Equals("en", StringComparison.OrdinalIgnoreCase))
                    return EnUsCulture;

                return _supportedCultures.FirstOrDefault(c =>
                    c.TwoLetterISOLanguageName.Equals(twoLetter, StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return null;
            }
        }
    }
}
