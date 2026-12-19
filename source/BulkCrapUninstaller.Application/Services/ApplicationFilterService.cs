using System;
using System.Collections.Generic;
using System.Linq;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Resources;
using UninstallTools;
using UninstallTools.Lists;

namespace BulkCrapUninstaller.Application.Services
{
    /// <summary>
    /// Encapsulates all 8 basic filter toggles, search FilterCondition, advanced UninstallList (.bcul) override,
    /// GenerateEquivalentFilter(), and all 12 built-in filter presets.
    /// </summary>
    public sealed class ApplicationFilterService
    {
        private readonly AppSettings _settings;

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
                return FilteringOverride.TestEntry(entry) == true;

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

            return SearchCondition.TestEntry(entry) == true;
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
