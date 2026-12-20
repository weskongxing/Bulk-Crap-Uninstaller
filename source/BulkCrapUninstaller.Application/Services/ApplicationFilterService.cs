using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Resources;
using UninstallTools;
using UninstallTools.Lists;

namespace BulkCrapUninstaller.Application.Services
{
    /// <summary>
    /// Encapsulates all 8 basic filter toggles, fast zero-allocation search FilterCondition,
    /// advanced UninstallList (.bcul) override, GenerateEquivalentFilter(), and all 12 built-in filter presets.
    /// </summary>
    public sealed class ApplicationFilterService
    {
        private static readonly Dictionary<string, Func<ApplicationUninstallerEntry, string?>> TargetGettersById = BuildTargetGetters();
        private static readonly Func<ApplicationUninstallerEntry, string?>[] AllTextGetters = BuildAllTextGetters();

        private readonly AppSettings _settings;

        private string _cachedFilterText = string.Empty;
        private ComparisonMethod _cachedMethod = ComparisonMethod.Any;
        private string? _cachedTargetPropertyId;
        private string[] _cachedAnyTokens = Array.Empty<string>();
        private Regex? _cachedRegex;
        private bool _cachedRegexInvalid;
        private Func<ApplicationUninstallerEntry, string?>? _cachedSpecificGetter;

        private static Dictionary<string, Func<ApplicationUninstallerEntry, string?>> BuildTargetGetters()
        {
            return new Dictionary<string, Func<ApplicationUninstallerEntry, string?>>(StringComparer.OrdinalIgnoreCase)
            {
                [nameof(ApplicationUninstallerEntry.DisplayName)] = e => e.DisplayName,
                [nameof(ApplicationUninstallerEntry.Publisher)] = e => e.Publisher,
                [nameof(ApplicationUninstallerEntry.DisplayVersion)] = e => e.DisplayVersion,
                [nameof(ApplicationUninstallerEntry.AboutUrl)] = e => e.AboutUrl,
                [nameof(ApplicationUninstallerEntry.InstallLocation)] = e => e.InstallLocation,
                [nameof(ApplicationUninstallerEntry.InstallSource)] = e => e.InstallSource,
                [nameof(ApplicationUninstallerEntry.ModifyPath)] = e => e.ModifyPath,
                [nameof(ApplicationUninstallerEntry.QuietUninstallString)] = e => e.QuietUninstallString,
                [nameof(ApplicationUninstallerEntry.RegistryKeyName)] = e => e.RegistryKeyName,
                [nameof(ApplicationUninstallerEntry.UninstallerFullFilename)] = e => e.UninstallerFullFilename,
                [nameof(ApplicationUninstallerEntry.UninstallString)] = e => e.UninstallString,
                [nameof(ApplicationUninstallerEntry.BundleProviderKey)] = e => e.BundleProviderKey == Guid.Empty ? string.Empty : e.BundleProviderKey.ToString(),
                [nameof(ApplicationUninstallerEntry.Is64Bit)] = e => e.Is64Bit.ToString(),
                [nameof(ApplicationUninstallerEntry.IsProtected)] = e => e.IsProtected ? "True" : "False",
                [nameof(ApplicationUninstallerEntry.IsOrphaned)] = e => e.IsOrphaned ? "True" : "False",
                [nameof(ApplicationUninstallerEntry.IsUpdate)] = e => e.IsUpdate ? "True" : "False",
                [nameof(ApplicationUninstallerEntry.IsScriptTweak)] = e => e.IsScriptTweak ? "True" : "False",
                [nameof(ApplicationUninstallerEntry.IsValid)] = e => e.IsValid ? "True" : "False",
                [nameof(ApplicationUninstallerEntry.IsWebBrowser)] = e => e.IsWebBrowser ? "True" : "False",
                [nameof(ApplicationUninstallerEntry.HasStartups)] = e => e.HasStartups ? "True" : "False",
                [nameof(ApplicationUninstallerEntry.SystemComponent)] = e => e.SystemComponent ? "True" : "False",
                [nameof(ApplicationUninstallerEntry.UninstallerKind)] = e => e.UninstallerKind.ToString()
            };
        }

        private static Func<ApplicationUninstallerEntry, string?>[] BuildAllTextGetters()
        {
            return new Func<ApplicationUninstallerEntry, string?>[]
            {
                e => e.DisplayName,
                e => e.Publisher,
                e => e.DisplayVersion,
                e => e.AboutUrl,
                e => e.InstallLocation,
                e => e.InstallSource,
                e => e.ModifyPath,
                e => e.QuietUninstallString,
                e => e.RegistryKeyName,
                e => e.UninstallerFullFilename,
                e => e.UninstallString,
                e => e.BundleProviderKey == Guid.Empty ? string.Empty : e.BundleProviderKey.ToString()
            };
        }

        public ApplicationFilterService(AppSettings settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public FilterCondition SearchCondition { get; } = new()
        {
            FilterText = string.Empty,
            ComparisonMethod = ComparisonMethod.Any
        };

        public ITestEntry? FilteringOverride { get; set; }

        public bool IsAdvancedFilteringActive => FilteringOverride != null;

        public bool Matches(ApplicationUninstallerEntry? entry)
        {
            if (entry == null)
                return false;

            if (FilteringOverride != null)
            {
                try { return FilteringOverride.TestEntry(entry) == true; }
                catch (ArgumentException) { return false; }
                catch (RegexMatchTimeoutException) { return false; }
            }

            if (_settings.FilterHideMicrosoft &&
                !string.IsNullOrEmpty(entry.Publisher) &&
                entry.Publisher.Contains("Microsoft", StringComparison.Ordinal))
                return false;

            if (!_settings.FilterShowStoreApps && entry.UninstallerKind == UninstallerType.StoreApp)
                return false;

            if (!_settings.FilterShowWinFeatures && entry.UninstallerKind == UninstallerType.WindowsFeature)
                return false;

            if (!_settings.AdvancedDisplayOrphans && entry.IsOrphaned)
                return false;

            if (!_settings.FilterShowProtected && entry.IsProtected)
                return false;

            if (!_settings.FilterShowSystemComponents && entry.SystemComponent)
                return false;

            if (!_settings.FilterShowUpdates && entry.IsUpdate)
                return false;

            if (!_settings.FilterShowTweaks && entry.IsScriptTweak)
                return false;

            if (string.IsNullOrEmpty(SearchCondition.FilterText))
                return true;

            return MatchesSearchConditionFast(entry);
        }

        private void EnsureSearchCacheCurrent()
        {
            var text = SearchCondition.FilterText ?? string.Empty;
            var method = SearchCondition.ComparisonMethod;
            var propId = SearchCondition.TargetPropertyId;

            if (string.Equals(_cachedFilterText, text, StringComparison.Ordinal) &&
                _cachedMethod == method &&
                string.Equals(_cachedTargetPropertyId, propId, StringComparison.Ordinal))
            {
                return;
            }

            _cachedFilterText = text;
            _cachedMethod = method;
            _cachedTargetPropertyId = propId;
            _cachedRegex = null;
            _cachedRegexInvalid = false;

            _cachedAnyTokens = method == ComparisonMethod.Any
                ? text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                : Array.Empty<string>();

            if (method == ComparisonMethod.Regex && !string.IsNullOrEmpty(text))
            {
                try
                {
                    _cachedRegex = new Regex(text, RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));
                }
                catch (ArgumentException)
                {
                    _cachedRegexInvalid = true;
                }
            }

            _cachedSpecificGetter = !string.IsNullOrEmpty(propId) && TargetGettersById.TryGetValue(propId, out var getter)
                ? getter
                : null;
        }

        private bool MatchesSearchConditionFast(ApplicationUninstallerEntry entry)
        {
            if (!SearchCondition.Enabled)
                return false;

            EnsureSearchCacheCurrent();

            var invert = SearchCondition.InvertResults;
            if (_cachedMethod == ComparisonMethod.Regex && _cachedRegexInvalid)
                return false;

            bool? result = null;
            if (_cachedSpecificGetter != null)
            {
                var target = _cachedSpecificGetter(entry);
                if (!string.IsNullOrEmpty(target))
                {
                    result = TestSingleTarget(target);
                    if (result == true)
                        return !invert;
                }
            }
            else
            {
                for (var i = 0; i < AllTextGetters.Length; i++)
                {
                    var target = AllTextGetters[i](entry);
                    if (string.IsNullOrEmpty(target))
                        continue;

                    result = TestSingleTarget(target);
                    if (result == true)
                        return !invert;
                }
            }

            if (!result.HasValue)
                return false;

            return invert ? !result.Value : result.Value;
        }

        private bool? TestSingleTarget(string target)
        {
            switch (_cachedMethod)
            {
                case ComparisonMethod.Equals:
                    return target.Equals(_cachedFilterText, StringComparison.OrdinalIgnoreCase);

                case ComparisonMethod.Any:
                    for (var i = 0; i < _cachedAnyTokens.Length; i++)
                    {
                        if (target.Contains(_cachedAnyTokens[i], StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    return false;

                case ComparisonMethod.StartsWith:
                    return target.StartsWith(_cachedFilterText, StringComparison.OrdinalIgnoreCase);

                case ComparisonMethod.EndsWith:
                    return target.EndsWith(_cachedFilterText, StringComparison.OrdinalIgnoreCase);

                case ComparisonMethod.Contains:
                    return target.Contains(_cachedFilterText, StringComparison.OrdinalIgnoreCase);

                case ComparisonMethod.Regex:
                    if (_cachedRegex == null)
                        return null;
                    try
                    {
                        return _cachedRegex.IsMatch(target);
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        return false;
                    }

                default:
                    return null;
            }
        }

        public IReadOnlyList<ApplicationUninstallerEntry> FilterEntries(IEnumerable<ApplicationUninstallerEntry> entries)
        {
            return entries.Where(Matches).ToList();
        }

        public void SetSearch(string? text, ComparisonMethod method = ComparisonMethod.Any, string? targetPropertyId = null, bool invert = false)
        {
            SearchCondition.FilterText = text ?? string.Empty;
            SearchCondition.ComparisonMethod = method;
            SearchCondition.TargetPropertyId = targetPropertyId;
            SearchCondition.InvertResults = invert;
            EnsureSearchCacheCurrent();
        }

        /// <summary>
        /// Generates an equivalent list of advanced Filter rules matching the current basic filter toggles and search condition.
        /// 100% parity with legacy UninstallerListConfigurator.GenerateEquivalentFilter().
        /// </summary>
        public IReadOnlyList<Filter> GenerateEquivalentFilter()
        {
            var results = new List<Filter>();

            if (string.IsNullOrEmpty(SearchCondition.FilterText))
            {
                results.Add(new Filter(
                    UiStrings.GetString("UI.FilterName.IncludeAll", "Include all"),
                    false,
                    new FilterCondition("!", ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.IsOrphaned))
                    {
                        InvertResults = true
                    }));
            }
            else
            {
                results.Add(new Filter(
                    SearchCondition.FilterText,
                    false,
                    (FilterCondition)SearchCondition.Clone()));
            }

            if (_settings.FilterHideMicrosoft)
            {
                results.Add(new Filter(
                    UiStrings.GetString("UI.FilterName.PublishedByMicrosoft", "Published by Microsoft"),
                    true,
                    new FilterCondition("Microsoft", ComparisonMethod.Contains, nameof(ApplicationUninstallerEntry.Publisher))));
            }

            if (!_settings.FilterShowStoreApps)
            {
                results.Add(new Filter(
                    UiStrings.GetString("UI.FilterName.StoreApps", "Store Apps"),
                    true,
                    new FilterCondition(nameof(UninstallerType.StoreApp), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.UninstallerKind))));
            }

            if (!_settings.FilterShowWinFeatures)
            {
                results.Add(new Filter(
                    UiStrings.GetString("UI.FilterName.WindowsFeatures", "Windows Features"),
                    true,
                    new FilterCondition(nameof(UninstallerType.WindowsFeature), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.UninstallerKind))));
            }

            if (!_settings.AdvancedDisplayOrphans)
            {
                results.Add(new Filter(
                    UiStrings.GetString("UI.FilterName.OrphanedApps", "Orphaned apps"),
                    true,
                    new FilterCondition(true.ToString(), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.IsOrphaned))));
            }

            if (!_settings.FilterShowProtected)
            {
                results.Add(new Filter(
                    UiStrings.GetString("UI.FilterName.ProtectedApps", "Protected apps"),
                    true,
                    new FilterCondition(true.ToString(), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.IsProtected))));
            }

            if (!_settings.FilterShowSystemComponents)
            {
                results.Add(new Filter(
                    UiStrings.GetString("UI.FilterName.SystemComponents", "System Components"),
                    true,
                    new FilterCondition(true.ToString(), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.SystemComponent))));
            }

            if (!_settings.FilterShowUpdates)
            {
                results.Add(new Filter(
                    UiStrings.GetString("UI.FilterName.Updates", "Updates"),
                    true,
                    new FilterCondition(true.ToString(), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.IsUpdate))));
            }

            if (!_settings.FilterShowTweaks)
            {
                results.Add(new Filter(
                    UiStrings.GetString("UI.FilterName.Tweaks", "Tweaks"),
                    true,
                    new FilterCondition(true.ToString(), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.IsScriptTweak))));
            }

            return results;
        }

        /// <summary>
        /// Applies any of the built-in filtering presets matching MainWindow's Filtering menu 100%.
        /// </summary>
        public void ApplyPreset(FilterPreset preset)
        {
            FilteringOverride = null;

            switch (preset)
            {
                case FilterPreset.BasicApplications:
                    SetSearch(null, ComparisonMethod.Any);
                    _settings.AdvancedDisplayOrphans = false;
                    _settings.FilterHideMicrosoft = true;
                    _settings.FilterShowSystemComponents = false;
                    _settings.FilterShowProtected = false;
                    _settings.FilterShowUpdates = false;
                    _settings.FilterShowWinFeatures = false;
                    _settings.FilterShowStoreApps = true;
                    _settings.FilterShowTweaks = false;
                    break;

                case FilterPreset.AdvancedApplications:
                    SetSearch(null, ComparisonMethod.Any);
                    _settings.AdvancedDisplayOrphans = true;
                    _settings.FilterHideMicrosoft = true;
                    _settings.FilterShowSystemComponents = false;
                    _settings.FilterShowProtected = false;
                    _settings.FilterShowUpdates = false;
                    _settings.FilterShowWinFeatures = false;
                    _settings.FilterShowStoreApps = true;
                    _settings.FilterShowTweaks = true;
                    break;

                case FilterPreset.SystemComponents:
                    SetSearch(true.ToString(), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.SystemComponent));
                    _settings.AdvancedDisplayOrphans = false;
                    _settings.FilterHideMicrosoft = false;
                    _settings.FilterShowSystemComponents = true;
                    _settings.FilterShowProtected = false;
                    _settings.FilterShowUpdates = false;
                    _settings.FilterShowWinFeatures = true;
                    _settings.FilterShowStoreApps = true;
                    _settings.FilterShowTweaks = true;
                    break;

                case FilterPreset.Everything:
                    ApplyEverythingFlags();
                    SetSearch(null, ComparisonMethod.Any);
                    break;

                case FilterPreset.AutomaticallyStarted:
                    ApplyEverythingFlags();
                    SetSearch(true.ToString(), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.HasStartups));
                    break;

                case FilterPreset.WebBrowsers:
                    ApplyEverythingFlags();
                    SetSearch(true.ToString(), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.IsWebBrowser));
                    break;

                case FilterPreset.Tweaks:
                    ApplyEverythingFlags();
                    SetSearch(true.ToString(), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.IsScriptTweak));
                    break;

                case FilterPreset.Unregistered:
                    ApplyEverythingFlags();
                    _settings.AdvancedDisplayOrphans = true;
                    SetSearch(true.ToString(), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.IsOrphaned));
                    break;

                case FilterPreset.Updates:
                    _settings.FilterShowUpdates = true;
                    SetSearch(true.ToString(), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.IsUpdate));
                    break;

                case FilterPreset.Invalid:
                    ApplyEverythingFlags();
                    _settings.AdvancedTestInvalid = true;
                    SetSearch(false.ToString(), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.IsValid));
                    break;

                case FilterPreset.WindowsFeatures:
                    _settings.FilterShowWinFeatures = true;
                    SetSearch(nameof(UninstallerType.WindowsFeature), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.UninstallerKind));
                    break;

                case FilterPreset.StoreApps:
                    _settings.FilterShowStoreApps = true;
                    SetSearch(nameof(UninstallerType.StoreApp), ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.UninstallerKind));
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(preset), preset, null);
            }
        }

        private void ApplyEverythingFlags()
        {
            _settings.AdvancedDisplayOrphans = true;
            _settings.FilterHideMicrosoft = false;
            _settings.FilterShowSystemComponents = true;
            _settings.FilterShowProtected = true;
            _settings.FilterShowUpdates = true;
            _settings.FilterShowWinFeatures = true;
            _settings.FilterShowStoreApps = true;
            _settings.FilterShowTweaks = true;
        }
    }
}
