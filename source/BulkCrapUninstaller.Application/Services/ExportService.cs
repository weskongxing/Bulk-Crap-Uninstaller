using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using Klocman.Localising;
using Klocman.Tools;
using UninstallTools;
using UninstallTools.Factory;
using UninstallTools.Junk.Containers;
using UninstallTools.Startup;

namespace BulkCrapUninstaller.Application.Services
{
    public enum OnlineSearchEngine
    {
        Google,
        Bing,
        AlternativeTo,
        Slant,
        FossHub,
        SourceForge,
        FileHippo,
        GitHub
    }

    public enum SearchSeparatorType
    {
        Plus,
        Escaped
    }

    public static class OnlineSearchTools
    {
        public static string BuildSearchUrl(ApplicationUninstallerEntry entry, OnlineSearchEngine engine)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));

            var (prefix, useFullName, separator) = engine switch
            {
                OnlineSearchEngine.Google => ("https://www.google.com/search?q=", true, SearchSeparatorType.Plus),
                OnlineSearchEngine.Bing => ("https://www.bing.com/search?q=", true, SearchSeparatorType.Plus),
                OnlineSearchEngine.FileHippo => ("http://filehippo.com/search?q=", false, SearchSeparatorType.Plus),
                OnlineSearchEngine.SourceForge => ("https://sourceforge.net/directory/?q=", false, SearchSeparatorType.Escaped),
                OnlineSearchEngine.FossHub => ("https://www.fosshub.com/search/", false, SearchSeparatorType.Escaped),
                OnlineSearchEngine.AlternativeTo => ("https://alternativeto.net/browse/search/?q=", false, SearchSeparatorType.Plus),
                OnlineSearchEngine.GitHub => ("https://github.com/search?q=", false, SearchSeparatorType.Plus),
                OnlineSearchEngine.Slant => ("https://www.slant.co/search?query=", false, SearchSeparatorType.Escaped),
                _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, null)
            };

            var rawName = useFullName ? entry.DisplayName : GetTrimmedName(entry);
            if (string.IsNullOrEmpty(rawName))
                return string.Empty;

            var encoded = separator switch
            {
                SearchSeparatorType.Plus => HttpUtility.UrlEncode(rawName),
                SearchSeparatorType.Escaped => HttpUtility.UrlEncode(rawName).Replace("+", "%20"),
                _ => HttpUtility.UrlEncode(rawName)
            };

            return prefix + encoded;
        }

        public static IReadOnlyList<string> BuildSearchUrls(IEnumerable<ApplicationUninstallerEntry> entries, OnlineSearchEngine engine)
        {
            return entries
                .Select(e => BuildSearchUrl(e, engine))
                .Where(u => !string.IsNullOrEmpty(u))
                .ToList();
        }

        private static string GetTrimmedName(ApplicationUninstallerEntry entry)
        {
            var trimmed = entry.DisplayNameTrimmed;
            return !string.IsNullOrEmpty(trimmed) && trimmed.Length > 3 ? trimmed : entry.DisplayName;
        }
    }

    public static class StartupArgumentTools
    {
        public static string? GetStartupUninstallListPath(IEnumerable<string>? commandLineArgs)
        {
            var candidate = commandLineArgs?.Skip(1).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(candidate))
                return null;

            try
            {
                if (!candidate.EndsWith(".bcul", StringComparison.OrdinalIgnoreCase))
                    return null;

                return File.Exists(candidate) ? candidate : null;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return null;
            }
        }
    }

    public sealed class ClipboardCopyToken
    {
        private readonly string? _staticDisplayName;
        private readonly Func<string>? _displayNameGetter;

        public ClipboardCopyToken(string propertyName, string displayName, Func<ApplicationUninstallerEntry, object?> getter, string id)
        {
            PropertyName = propertyName;
            _staticDisplayName = displayName;
            Placeholder = "{" + propertyName + "}";
            Getter = getter;
            Id = id;
        }

        internal ClipboardCopyToken(string propertyName, Func<string> displayNameGetter, Func<ApplicationUninstallerEntry, object?> getter, string id)
        {
            PropertyName = propertyName;
            _displayNameGetter = displayNameGetter;
            Placeholder = "{" + propertyName + "}";
            Getter = getter;
            Id = id;
        }

        public string PropertyName { get; }
        public string DisplayName => _displayNameGetter?.Invoke() ?? _staticDisplayName ?? PropertyName;
        public string Placeholder { get; }
        public string Id { get; }
        public Func<ApplicationUninstallerEntry, object?> Getter { get; }

        public override string ToString() => $"{Placeholder} - {DisplayName}";
    }

    public static class AdvancedClipboardFormatter
    {
        private static readonly IReadOnlyList<ClipboardCopyToken> AllTokens;
        private static readonly Func<ApplicationUninstallerEntry, object?>[] GetterFuncs;

        static AdvancedClipboardFormatter()
        {
            var raw = typeof(ApplicationUninstallerEntry)
                .GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => !string.Equals(p.Name, nameof(ApplicationUninstallerEntry.RatingId), StringComparison.Ordinal))
                .Select(p => (
                    Property: p,
                    Getter: (Func<ApplicationUninstallerEntry, object?>)(e =>
                    {
                        try { return p.GetValue(e, null); } catch { return null; }
                    })))
                .OrderBy(x => x.Property.Name, StringComparer.Ordinal)
                .ToList();

            var tokens = new List<ClipboardCopyToken>(raw.Count);
            for (var i = 0; i < raw.Count; i++)
            {
                var prop = raw[i].Property;
                tokens.Add(new ClipboardCopyToken(
                    prop.Name,
                    () => AppPropertiesService.GetLocalizedPropertyName(prop),
                    raw[i].Getter,
                    "{" + i.ToString(CultureInfo.InvariantCulture) + "}"));
            }

            AllTokens = tokens;
            GetterFuncs = tokens.Select(t => t.Getter).ToArray();
        }

        public static IReadOnlyList<ClipboardCopyToken> Tokens =>
            AllTokens.OrderBy(t => t.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();

        public static string FormatEntry(string pattern, ApplicationUninstallerEntry entry, bool unescape = false)
        {
            var effectivePattern = unescape ? Regex.Unescape(pattern) : pattern;
            var indexedPattern = AllTokens.Aggregate(effectivePattern, (current, token) => current.Replace(token.Placeholder, token.Id));
            var values = GetterFuncs.Select(g => g(entry)).ToArray();
            return string.Format(CultureInfo.CurrentCulture, indexedPattern, values);
        }

        public static string FormatEntries(string pattern, IEnumerable<ApplicationUninstallerEntry> entries, bool unescape = false)
        {
            var effectivePattern = unescape ? Regex.Unescape(pattern) : pattern;
            return string.Join(Environment.NewLine, entries.Select(e => FormatEntry(effectivePattern, e, unescape: false)));
        }
    }

    public interface IExportService
    {
        void ExportXml(IEnumerable<ApplicationUninstallerEntry> entries, string filePath);
        void ExportJson(IEnumerable<ApplicationUninstallerEntry> entries, string filePath);
        string GenerateBatchUninstallScript(IEnumerable<ApplicationUninstallerEntry> entries);
        void ExportBatchUninstallScript(IEnumerable<ApplicationUninstallerEntry> entries, string filePath);
        string GenerateStoreAppPowerShellScript(IEnumerable<ApplicationUninstallerEntry> entries);
        void ExportStoreAppPowerShellScript(IEnumerable<ApplicationUninstallerEntry> entries, string filePath);
        void ExportRegistryBackup(IEnumerable<ApplicationUninstallerEntry> entries, string filePath);
        void ExportJunkList(IEnumerable<IJunkResult> junkItems, string filePath);
        void ExportStartupList(IEnumerable<StartupEntryBase> startupItems, string filePath);

        string FormatClipboardLines(IEnumerable<string?> lines);
        string FormatNames(IEnumerable<ApplicationUninstallerEntry> entries);
        string FormatRegistryPaths(IEnumerable<ApplicationUninstallerEntry> entries);
        string FormatUninstallStrings(IEnumerable<ApplicationUninstallerEntry> entries);
        string FormatGuids(IEnumerable<ApplicationUninstallerEntry> entries);
        string FormatFullInformation(IEnumerable<ApplicationUninstallerEntry> entries);
    }

    public sealed class ExportService : IExportService
    {
        public void ExportXml(IEnumerable<ApplicationUninstallerEntry> entries, string filePath)
        {
            var list = entries.ToList();
            if (list.Count == 0)
                throw new InvalidOperationException("No applications selected for export.");

            ApplicationEntrySerializer.SerializeApplicationEntries(filePath, list);
        }

        public void ExportJson(IEnumerable<ApplicationUninstallerEntry> entries, string filePath)
        {
            var list = entries.Select(e => new
            {
                e.DisplayName,
                e.Publisher,
                e.DisplayVersion,
                InstallDate = e.InstallDate == default ? null : e.InstallDate.ToString("O", CultureInfo.InvariantCulture),
                EstimatedSizeKb = e.EstimatedSize.GetKbSize(),
                e.InstallLocation,
                e.InstallSource,
                e.UninstallString,
                e.QuietUninstallString,
                UninstallerKind = e.UninstallerKind.ToString(),
                e.AboutUrl,
                e.RegistryKeyName,
                e.RegistryPath,
                Guid = e.BundleProviderKey == Guid.Empty ? null : e.BundleProviderKey.ToString("B").ToUpperInvariant(),
                e.SystemComponent,
                e.IsProtected,
                e.IsOrphaned,
                e.IsValid,
                e.IsUpdate,
                e.CustomNote
            }).ToList();

            var options = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(filePath, JsonSerializer.Serialize(list, options));
        }

        public string GenerateBatchUninstallScript(IEnumerable<ApplicationUninstallerEntry> entries)
        {
            var lines = new List<string>
            {
                "@echo off",
                "echo FU Generated batch uninstall script"
            };

            lines.AddRange(entries
                .Select(x => x.QuietUninstallPossible ? x.QuietUninstallString : x.UninstallString)
                .Where(x => !string.IsNullOrEmpty(x))
                .Cast<string>());

            lines.Add("pause");
            lines.Add("exit");
            return string.Join(Environment.NewLine, lines);
        }

        public void ExportBatchUninstallScript(IEnumerable<ApplicationUninstallerEntry> entries, string filePath)
        {
            File.WriteAllText(filePath, GenerateBatchUninstallScript(entries));
        }

        public string GenerateStoreAppPowerShellScript(IEnumerable<ApplicationUninstallerEntry> entries)
        {
            var lines = StoreAppFactory.ToPowerShellRemoveCommands(entries).ToArray();
            return string.Join(Environment.NewLine, lines);
        }

        public void ExportStoreAppPowerShellScript(IEnumerable<ApplicationUninstallerEntry> entries, string filePath)
        {
            File.WriteAllText(filePath, GenerateStoreAppPowerShellScript(entries));
        }

        public void ExportRegistryBackup(IEnumerable<ApplicationUninstallerEntry> entries, string filePath)
        {
            var paths = entries.Select(x => x.RegistryPath).Where(p => !string.IsNullOrEmpty(p)).ToList();
            if (paths.Count == 0)
                throw new InvalidOperationException("No registry keys available to export.");

            RegistryTools.ExportRegistry(filePath, paths);
        }

        public void ExportJunkList(IEnumerable<IJunkResult> junkItems, string filePath)
        {
            File.WriteAllLines(filePath, junkItems.Select(x => x.ToLongString() ?? string.Empty));
        }

        public void ExportStartupList(IEnumerable<StartupEntryBase> startupItems, string filePath)
        {
            File.WriteAllText(filePath, string.Join(Environment.NewLine, startupItems.Select(x => x.ToLongString() ?? string.Empty)));
        }

        public string FormatClipboardLines(IEnumerable<string?> lines)
        {
            return string.Join("\r\n", lines.Where(s => !string.IsNullOrEmpty(s)).OrderBy(t => t, StringComparer.CurrentCulture));
        }

        public string FormatNames(IEnumerable<ApplicationUninstallerEntry> entries)
            => FormatClipboardLines(entries.Select(z => z.DisplayName));

        public string FormatRegistryPaths(IEnumerable<ApplicationUninstallerEntry> entries)
            => FormatClipboardLines(entries.Select(z => z.RegistryPath));

        public string FormatUninstallStrings(IEnumerable<ApplicationUninstallerEntry> entries)
            => FormatClipboardLines(entries.Select(z => z.UninstallString));

        public string FormatGuids(IEnumerable<ApplicationUninstallerEntry> entries)
            => FormatClipboardLines(entries.Select(z => z.BundleProviderKey.ToString("B").ToUpperInvariant()));

        public string FormatFullInformation(IEnumerable<ApplicationUninstallerEntry> entries)
            => FormatClipboardLines(entries.Select(z => z.ToLongString()));
    }
}
