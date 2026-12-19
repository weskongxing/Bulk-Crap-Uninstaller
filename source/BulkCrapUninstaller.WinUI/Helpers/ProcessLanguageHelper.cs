using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace BulkCrapUninstaller.WinUI.Helpers;

/// <summary>
/// Synchronizes process/thread MUI preferred UI languages and WinRT PrimaryLanguageOverride
/// BEFORE WinUI 3 initializes MRT Core (and on runtime language switches), so built-in
/// WinUI 3 controls and WinUI.TableView .pri resources follow the app language instead of
/// staying stuck in the Windows OS display language.
/// </summary>
internal static class ProcessLanguageHelper
{
    private const uint MUI_LANGUAGE_NAME = 0x8;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetProcessPreferredUILanguages(
        uint dwFlags,
        string? pwszLanguagesBuffer,
        out uint pulNumLanguages);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetThreadPreferredUILanguages(
        uint dwFlags,
        string? pwszLanguagesBuffer,
        out uint pulNumLanguages);

    /// <summary>
    /// Reads the persisted Language setting from FluentUninstaller.settings (or legacy BCUninstaller.settings)
    /// and applies it to .NET, Win32 MUI, and WinRT MRT Core before Application.Start.
    /// </summary>
    public static void ApplySavedLanguageBeforeWinUIStart()
    {
        try
        {
            var savedLang = ReadSavedLanguageSetting();
            if (!string.IsNullOrWhiteSpace(savedLang))
            {
                ApplyLanguage(savedLang);
            }
        }
        catch
        {
            // Never block app startup on language pre-configuration.
        }
    }

    public static void ApplyLanguage(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
            return;

        try
        {
            var normalized = NormalizeDotNetCulture(cultureName);
            var ci = CultureInfo.GetCultureInfo(normalized);

            CultureInfo.DefaultThreadCurrentUICulture = ci;
            CultureInfo.DefaultThreadCurrentCulture = ci;
            CultureInfo.CurrentUICulture = ci;
            CultureInfo.CurrentCulture = ci;

            var bcp47 = ToWindowsMuiLanguageTag(normalized);
            var multiSz = bcp47 + "\0\0";
            SetProcessPreferredUILanguages(MUI_LANGUAGE_NAME, multiSz, out _);
            SetThreadPreferredUILanguages(MUI_LANGUAGE_NAME, multiSz, out _);

            try
            {
                Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = bcp47;
            }
            catch
            {
                // Unpackaged apps may throw on PrimaryLanguageOverride on older OS/SDK configurations.
            }
        }
        catch
        {
            // Ignore invalid culture names.
        }
    }

    private static string NormalizeDotNetCulture(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Equals("zh-CN", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("zh-SG", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("zh-CHS", StringComparison.OrdinalIgnoreCase))
            return "zh-Hans";

        if (trimmed.Equals("zh-TW", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("zh-HK", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("zh-MO", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("zh-CHT", StringComparison.OrdinalIgnoreCase))
            return "zh-Hant";

        return trimmed;
    }

    private static string ToWindowsMuiLanguageTag(string dotNetCulture)
    {
        return dotNetCulture.ToLowerInvariant() switch
        {
            "zh-hans" or "zh-cn" => "zh-CN",
            "zh-hant" or "zh-tw" => "zh-TW",
            "en" => "en-US",
            "ja" => "ja-JP",
            "ko" => "ko-KR",
            "de" => "de-DE",
            "fr" => "fr-FR",
            "es" => "es-ES",
            "it" => "it-IT",
            "ru" => "ru-RU",
            "uk" => "uk-UA",
            "pl" => "pl-PL",
            "cs" => "cs-CZ",
            "nl" => "nl-NL",
            "sv" => "sv-SE",
            "hu" => "hu-HU",
            "sl" => "sl-SI",
            "pt" => "pt-PT",
            "pt-br" => "pt-BR",
            "el" => "el-GR",
            "tr" => "tr-TR",
            "vi" => "vi-VN",
            "ar" => "ar-SA",
            "nb" or "nb-no" => "nb-NO",
            _ => dotNetCulture
        };
    }

    private static string? ReadSavedLanguageSetting()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, "FluentUninstaller.settings"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Fluent Uninstaller", "FluentUninstaller.settings"),
            Path.Combine(baseDir, "BCUninstaller.settings"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Bulk Crap Uninstaller", "BCUninstaller.settings")
        };

        foreach (var path in candidates)
        {
            if (!File.Exists(path))
                continue;

            try
            {
                var doc = XDocument.Load(path);
                var lang = doc.Root?.Element("Language")?.Value?.Trim()
                    ?? doc.Root?.Element("MiscLanguage")?.Value?.Trim();
                if (!string.IsNullOrWhiteSpace(lang))
                    return lang;
            }
            catch
            {
                // Try next settings path.
            }
        }

        return null;
    }
}
