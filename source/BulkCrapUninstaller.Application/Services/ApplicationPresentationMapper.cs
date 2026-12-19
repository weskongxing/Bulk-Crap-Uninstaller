using System;
using System.IO;
using System.Linq;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Resources;
using Klocman.Extensions;
using Klocman.IO;
using Klocman.Localising;
using Klocman.Resources;
using Klocman.Tools;
using UninstallTools;
using UninstallTools.Junk.Confidence;

namespace BulkCrapUninstaller.Application.Services
{
    /// <summary>
    /// Formats all 20 application columns, group keys, sort keys, integrity/certificate text,
    /// and semantic row &amp; treemap highlight colors (with colorblind mode support).
    /// Replaces legacy ApplicationListConstants + ListViewDelegates.
    /// </summary>
    public sealed class ApplicationPresentationMapper
    {
        private readonly AppSettings _settings;
        private readonly string _uninstallStringTrimPrefix;

        public ApplicationPresentationMapper(AppSettings settings, string? assemblyLocationPath = null)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            var baseDir = string.IsNullOrWhiteSpace(assemblyLocationPath)
                ? AppEnvironment.AssemblyLocation.FullName
                : assemblyLocationPath;
            _uninstallStringTrimPrefix = '"' + baseDir.TrimEnd('\\') + '\\';
        }

        public ApplicationHighlightPalette ActivePalette =>
            _settings.MiscColorblind ? ApplicationHighlightPalette.ColorBlind : ApplicationHighlightPalette.Normal;

        public string GetCertificateText(ApplicationUninstallerEntry? entry)
        {
            if (entry == null)
                return Localisable.Empty;

            if (!_settings.AdvancedTestCertificates)
                return CommonStrings.Unknown;

            var result = entry.IsCertificateValid(true);
            if (!result.HasValue)
                return Localisable.CertificateColumn_NotFound;

            return result.Value
                ? Localisable.CertificateColumn_Verified
                : Localisable.CertificateColumn_Unverified;
        }

        /// <summary>
        /// Returns either a single string or a string[] (when both invalid and unregistered),
        /// preserving 100% parity with legacy ApplicationListConstants.GetApplicationIntegrityText.
        /// </summary>
        public object GetIntegrityValue(ApplicationUninstallerEntry? entry)
        {
            if (entry == null)
                return Localisable.Empty;

            var missingRegistry = entry.IsOrphaned || !entry.IsRegistered;
            var missingUninstaller = !entry.IsValid;

            if (missingRegistry && missingUninstaller)
                return new[] { Localisable.IntegrityColumn_Invalid, Localisable.IntegrityColumn_Unregistered };

            if (missingRegistry)
                return Localisable.IntegrityColumn_Unregistered;

            if (missingUninstaller)
                return Localisable.IntegrityColumn_Invalid;

            return ConfidenceLevel.Good.GetLocalisedName();
        }

        public string GetIntegrityDisplayText(ApplicationUninstallerEntry? entry)
        {
            var raw = GetIntegrityValue(entry);
            return raw is string[] arr ? string.Join(", ", arr) : raw?.ToString() ?? string.Empty;
        }

        public ApplicationHighlightKind GetHighlightKind(ApplicationUninstallerEntry entry)
        {
            if (entry == null)
                return ApplicationHighlightKind.None;

            if (_settings.AdvancedHighlightSpecial)
            {
                if (entry.UninstallerKind == UninstallerType.WindowsFeature)
                    return ApplicationHighlightKind.WindowsFeature;

                if (entry.UninstallerKind == UninstallerType.StoreApp)
                    return ApplicationHighlightKind.WindowsStoreApp;

                if (entry.IsOrphaned)
                    return ApplicationHighlightKind.Unregistered;
            }

            if (!entry.IsValid && _settings.AdvancedTestInvalid)
                return ApplicationHighlightKind.Invalid;

            if (_settings.AdvancedTestCertificates)
            {
                var result = entry.IsCertificateValid(true);
                if (result.HasValue)
                    return result.Value
                        ? ApplicationHighlightKind.Verified
                        : ApplicationHighlightKind.Unverified;
            }

            return ApplicationHighlightKind.None;
        }

        public ApplicationHighlightKind GetTreemapHighlightKind(ApplicationUninstallerEntry entry)
        {
            if (entry == null)
                return ApplicationHighlightKind.None;

            if (entry.UninstallerKind == UninstallerType.WindowsFeature)
                return ApplicationHighlightKind.WindowsFeature;

            if (entry.UninstallerKind == UninstallerType.StoreApp)
                return ApplicationHighlightKind.WindowsStoreApp;

            if (entry.IsOrphaned)
                return ApplicationHighlightKind.Unregistered;

            if (!entry.IsValid)
                return ApplicationHighlightKind.Invalid;

            if (_settings.AdvancedTestCertificates)
            {
                var result = entry.IsCertificateValid(true);
                if (result.HasValue)
                    return result.Value
                        ? ApplicationHighlightKind.Verified
                        : ApplicationHighlightKind.Unverified;
            }

            return ApplicationHighlightKind.None;
        }

        public RgbColor? GetHighlightColor(ApplicationUninstallerEntry entry) =>
            ActivePalette.GetColor(GetHighlightKind(entry));

        public RgbColor GetTreemapColor(ApplicationUninstallerEntry entry) =>
            ActivePalette.GetColor(GetTreemapHighlightKind(entry)) ?? RgbColor.White;

        public string GetBoolYesNo(bool? value) => value.ToYesNo();

        public string GetStartupText(ApplicationUninstallerEntry? entry) =>
            (entry?.HasStartups).ToYesNo();

        public string GetIs64Text(ApplicationUninstallerEntry? entry) =>
            entry?.Is64Bit.GetLocalisedName() ?? string.Empty;

        public string GetUninstallerKindText(ApplicationUninstallerEntry? entry) =>
            entry?.UninstallerKind.GetLocalisedName() ?? string.Empty;

        public string GetGuidText(ApplicationUninstallerEntry? entry)
        {
            if (entry == null) return string.Empty;
            var guid = entry.BundleProviderKey;
            return !guid.IsEmpty() ? $"{guid:B}".ToUpperInvariant() : string.Empty;
        }

        public long GetSizeKb(ApplicationUninstallerEntry? entry) =>
            entry?.EstimatedSize.GetKbSize() ?? 0L;

        public string GetSizeText(ApplicationUninstallerEntry? entry)
        {
            var kb = GetSizeKb(entry);
            return new FileSize(kb).ToString();
        }

        public string GetInstallDateText(ApplicationUninstallerEntry? entry)
        {
            if (entry == null) return Localisable.Empty;
            var date = entry.InstallDate.Date;
            try
            {
                return date.IsDefault() ? Localisable.Empty : date.ToShortDateString();
            }
            catch (SystemException)
            {
                return Localisable.NotAvailable;
            }
        }

        public string GetCleanedUninstallString(ApplicationUninstallerEntry? entry) =>
            CleanupUninstallString(entry?.UninstallString);

        public string GetCleanedQuietUninstallString(ApplicationUninstallerEntry? entry) =>
            CleanupUninstallString(entry?.QuietUninstallString);

        public string CleanupUninstallString(string? uninstallString)
        {
            if (uninstallString == null)
                return string.Empty;

            if (uninstallString.StartsWith(_uninstallStringTrimPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var trimmed = uninstallString.Substring(_uninstallStringTrimPrefix.Length);
                var closingQuote = trimmed.IndexOf('"');
                if (closingQuote >= 0)
                    return trimmed.Remove(closingQuote, 1);
            }

            return uninstallString;
        }

        public string GetColumnText(ApplicationUninstallerEntry entry, ApplicationColumnId column)
        {
            return column switch
            {
                ApplicationColumnId.DisplayName => entry.DisplayName ?? string.Empty,
                ApplicationColumnId.Publisher => entry.Publisher ?? string.Empty,
                ApplicationColumnId.Certificate => GetCertificateText(entry),
                ApplicationColumnId.DisplayVersion => entry.DisplayVersion ?? string.Empty,
                ApplicationColumnId.InstallDate => GetInstallDateText(entry),
                ApplicationColumnId.Size => GetSizeText(entry),
                ApplicationColumnId.Startup => GetStartupText(entry),
                ApplicationColumnId.Is64 => GetIs64Text(entry),
                ApplicationColumnId.UninstallString => GetCleanedUninstallString(entry),
                ApplicationColumnId.About => entry.AboutUrl ?? string.Empty,
                ApplicationColumnId.InstallSource => entry.InstallSource ?? string.Empty,
                ApplicationColumnId.InstallLocation => entry.InstallLocation ?? string.Empty,
                ApplicationColumnId.UninstallerKind => GetUninstallerKindText(entry),
                ApplicationColumnId.SystemComponent => GetBoolYesNo(entry.SystemComponent),
                ApplicationColumnId.Integrity => GetIntegrityDisplayText(entry),
                ApplicationColumnId.Protected => GetBoolYesNo(entry.IsProtected),
                ApplicationColumnId.RegistryKeyName => entry.RegistryKeyName ?? string.Empty,
                ApplicationColumnId.Guid => GetGuidText(entry),
                ApplicationColumnId.QuietUninstallString => GetCleanedQuietUninstallString(entry),
                ApplicationColumnId.CustomNote => entry.CustomNote ?? string.Empty,
                _ => string.Empty
            };
        }

        public string GetGroupKey(ApplicationUninstallerEntry entry, ApplicationColumnId column)
        {
            return column switch
            {
                ApplicationColumnId.DisplayName => GetFirstCharGroupKey(entry.DisplayName),
                ApplicationColumnId.Publisher => string.IsNullOrEmpty(entry.PublisherTrimmed) ? CommonStrings.Unknown : entry.PublisherTrimmed,
                ApplicationColumnId.Certificate => GetCertificateText(entry),
                ApplicationColumnId.DisplayVersion => GetDisplayVersionGroupKey(entry.DisplayVersion),
                ApplicationColumnId.InstallDate => entry.InstallDate.IsDefault() ? Localisable.Empty : entry.InstallDate.Year.ToString(),
                ApplicationColumnId.Size => GetSizeGroupTitle(entry.EstimatedSize.GetRoundedKbSize()),
                ApplicationColumnId.Startup => GetStartupText(entry),
                ApplicationColumnId.Is64 => GetIs64Text(entry),
                ApplicationColumnId.UninstallString => GetFuzzyDirectory(entry.UninstallString),
                ApplicationColumnId.About => entry.GetAboutUri()?.Host ?? Localisable.Empty,
                ApplicationColumnId.InstallSource => GetFuzzyDirectory(entry.InstallSource),
                ApplicationColumnId.InstallLocation => GetFuzzyDirectory(entry.InstallLocation),
                ApplicationColumnId.UninstallerKind => GetUninstallerKindText(entry),
                ApplicationColumnId.SystemComponent => GetBoolYesNo(entry.SystemComponent),
                ApplicationColumnId.Integrity => GetIntegrityDisplayText(entry),
                ApplicationColumnId.Protected => GetBoolYesNo(entry.IsProtected),
                ApplicationColumnId.RegistryKeyName => GetFirstCharGroupKey(entry.RegistryKeyName),
                ApplicationColumnId.Guid => entry.BundleProviderKey.IsEmpty() ? Localisable.GuidMissing : Localisable.GuidFound,
                ApplicationColumnId.QuietUninstallString => GetFuzzyDirectory(entry.QuietUninstallString),
                ApplicationColumnId.CustomNote => string.IsNullOrWhiteSpace(entry.CustomNote) ? Localisable.Empty : entry.CustomNote,
                _ => Localisable.Empty
            };
        }

        public IComparable? GetSortKey(ApplicationUninstallerEntry entry, ApplicationColumnId column)
        {
            return column switch
            {
                ApplicationColumnId.DisplayName => entry.DisplayName ?? string.Empty,
                ApplicationColumnId.Publisher => entry.Publisher ?? string.Empty,
                ApplicationColumnId.Certificate => GetCertificateText(entry),
                ApplicationColumnId.DisplayVersion => entry.DisplayVersion ?? string.Empty,
                ApplicationColumnId.InstallDate => entry.InstallDate.Date,
                ApplicationColumnId.Size => GetSizeKb(entry),
                ApplicationColumnId.Startup => entry.HasStartups,
                ApplicationColumnId.Is64 => (int)entry.Is64Bit,
                ApplicationColumnId.UninstallString => GetCleanedUninstallString(entry),
                ApplicationColumnId.About => entry.AboutUrl ?? string.Empty,
                ApplicationColumnId.InstallSource => entry.InstallSource ?? string.Empty,
                ApplicationColumnId.InstallLocation => entry.InstallLocation ?? string.Empty,
                ApplicationColumnId.UninstallerKind => GetUninstallerKindText(entry),
                ApplicationColumnId.SystemComponent => entry.SystemComponent,
                ApplicationColumnId.Integrity => GetIntegrityDisplayText(entry),
                ApplicationColumnId.Protected => entry.IsProtected,
                ApplicationColumnId.RegistryKeyName => entry.RegistryKeyName ?? string.Empty,
                ApplicationColumnId.Guid => GetGuidText(entry),
                ApplicationColumnId.QuietUninstallString => GetCleanedQuietUninstallString(entry),
                ApplicationColumnId.CustomNote => entry.CustomNote ?? string.Empty,
                _ => entry.DisplayName ?? string.Empty
            };
        }

        public static string GetFirstCharGroupKey(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return Localisable.Empty;

            var character = text.StripAccents().FirstOrDefault(x => !char.IsWhiteSpace(x));
            return character == default ? Localisable.Empty : char.ToUpperInvariant(character).ToString();
        }

        public static string GetDisplayVersionGroupKey(string? version)
        {
            if (string.IsNullOrEmpty(version))
                return CommonStrings.Unknown;

            var dotIndex = version.IndexOf('.');
            return dotIndex > 0 ? version.Substring(0, dotIndex) + ".x" : version;
        }

        public static string GetSizeGroupTitle(long roundedKb) =>
            roundedKb > 0 ? FileSize.GetUnitName(roundedKb) : CommonStrings.Unknown;

        public static string GetFuzzyDirectory(string? fullCommand)
        {
            if (string.IsNullOrEmpty(fullCommand))
                return Localisable.Empty;

            if (fullCommand.StartsWith("msiexec", StringComparison.OrdinalIgnoreCase) ||
                fullCommand.Contains("msiexec.exe", StringComparison.OrdinalIgnoreCase))
                return "MsiExec";

            try
            {
                if (fullCommand.Contains('\\'))
                {
                    string strOut;
                    try
                    {
                        strOut = ProcessTools.SeparateArgsFromCommand(fullCommand).FileName;
                    }
                    catch
                    {
                        strOut = fullCommand;
                    }

                    strOut = Path.GetDirectoryName(strOut) ?? string.Empty;
                    strOut = PathTools.GetPathUpToLevel(strOut, 1, false);
                    if (strOut.IsNotEmpty())
                        return PathTools.PathToNormalCase(strOut);
                }
            }
            catch
            {
                // Assume path is invalid
            }

            return Localisable.Empty;
        }
    }
}
