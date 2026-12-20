using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UninstallTools;
using UninstallTools.Lists;

namespace BulkCrapUninstallerTests
{
    [TestClass]
    public class ApplicationFilterServiceTests
    {
        private static List<ApplicationUninstallerEntry> CreateSampleCatalog() => new()
        {
            new ApplicationUninstallerEntry { DisplayName = "Regular App", Publisher = "Acme Corp", IsValid = true, IsRegistered = true, UninstallerKind = UninstallerType.Nsis },
            new ApplicationUninstallerEntry { DisplayName = "Microsoft Office", Publisher = "Microsoft Corporation", IsValid = true, IsRegistered = true, UninstallerKind = UninstallerType.Msiexec },
            new ApplicationUninstallerEntry { DisplayName = "Calculator Store", Publisher = "Contoso", IsValid = true, IsRegistered = true, UninstallerKind = UninstallerType.StoreApp },
            new ApplicationUninstallerEntry { DisplayName = "Hyper-V Feature", Publisher = "OS", IsValid = true, IsRegistered = true, UninstallerKind = UninstallerType.WindowsFeature },
            new ApplicationUninstallerEntry { DisplayName = "Orphaned Tool", Publisher = "Indie", IsValid = true, IsRegistered = false, IsOrphaned = true, UninstallerKind = UninstallerType.SimpleDelete },
            new ApplicationUninstallerEntry { DisplayName = "Protected Driver", Publisher = "Vendor", IsValid = true, IsRegistered = true, IsProtected = true, UninstallerKind = UninstallerType.Msiexec },
            new ApplicationUninstallerEntry { DisplayName = "Runtime Component", Publisher = "Vendor", IsValid = true, IsRegistered = true, SystemComponent = true, UninstallerKind = UninstallerType.Msiexec },
            new ApplicationUninstallerEntry { DisplayName = "KB5001234 Update", Publisher = "Vendor", IsValid = true, IsRegistered = true, IsUpdate = true, UninstallerKind = UninstallerType.WindowsUpdate },
            new ApplicationUninstallerEntry { DisplayName = "Disable Telemetry Tweak", Publisher = "BCU", IsValid = true, IsRegistered = true, RatingId = "Tweak-Telemetry", UninstallerKind = UninstallerType.SimpleDelete },
            new ApplicationUninstallerEntry { DisplayName = "Broken App", Publisher = "Legacy", IsValid = false, IsRegistered = true, UninstallerKind = UninstallerType.Nsis },
            new ApplicationUninstallerEntry { DisplayName = "Firefox Browser", Publisher = "Mozilla", IsValid = true, IsRegistered = true, IsWebBrowser = true, UninstallerKind = UninstallerType.Nsis }
        };

        private static AppSettings CreatePermissiveSettings() => new()
        {
            FilterHideMicrosoft = false,
            FilterShowStoreApps = true,
            FilterShowWinFeatures = true,
            AdvancedDisplayOrphans = true,
            FilterShowProtected = true,
            FilterShowSystemComponents = true,
            FilterShowUpdates = true,
            FilterShowTweaks = true
        };

        [TestMethod]
        public void BasicToggle_FilterHideMicrosoft_HidesMicrosoftPublishersOnly()
        {
            var settings = CreatePermissiveSettings();
            settings.FilterHideMicrosoft = true;
            var service = new ApplicationFilterService(settings);

            var filtered = service.FilterEntries(CreateSampleCatalog());

            Assert.IsFalse(filtered.Any(e => e.DisplayName == "Microsoft Office"));
            Assert.IsTrue(filtered.Any(e => e.DisplayName == "Regular App"));
        }

        [TestMethod]
        public void BasicToggle_FilterShowStoreApps_ControlsStoreApps()
        {
            var settings = CreatePermissiveSettings();
            settings.FilterShowStoreApps = false;
            var service = new ApplicationFilterService(settings);

            var filtered = service.FilterEntries(CreateSampleCatalog());

            Assert.IsFalse(filtered.Any(e => e.UninstallerKind == UninstallerType.StoreApp));
            Assert.IsTrue(filtered.Any(e => e.DisplayName == "Regular App"));
        }

        [TestMethod]
        public void BasicToggle_FilterShowWinFeatures_ControlsWindowsFeatures()
        {
            var settings = CreatePermissiveSettings();
            settings.FilterShowWinFeatures = false;
            var service = new ApplicationFilterService(settings);

            var filtered = service.FilterEntries(CreateSampleCatalog());

            Assert.IsFalse(filtered.Any(e => e.UninstallerKind == UninstallerType.WindowsFeature));
            Assert.IsTrue(filtered.Any(e => e.DisplayName == "Regular App"));
        }

        [TestMethod]
        public void BasicToggle_AdvancedDisplayOrphans_ControlsOrphanedApps()
        {
            var settings = CreatePermissiveSettings();
            settings.AdvancedDisplayOrphans = false;
            var service = new ApplicationFilterService(settings);

            var filtered = service.FilterEntries(CreateSampleCatalog());

            Assert.IsFalse(filtered.Any(e => e.IsOrphaned));
        }

        [TestMethod]
        public void BasicToggle_FilterShowProtected_ControlsProtectedApps()
        {
            var settings = CreatePermissiveSettings();
            settings.FilterShowProtected = false;
            var service = new ApplicationFilterService(settings);

            var filtered = service.FilterEntries(CreateSampleCatalog());

            Assert.IsFalse(filtered.Any(e => e.IsProtected));
        }

        [TestMethod]
        public void BasicToggle_FilterShowSystemComponents_ControlsSystemComponents()
        {
            var settings = CreatePermissiveSettings();
            settings.FilterShowSystemComponents = false;
            var service = new ApplicationFilterService(settings);

            var filtered = service.FilterEntries(CreateSampleCatalog());

            Assert.IsFalse(filtered.Any(e => e.SystemComponent));
        }

        [TestMethod]
        public void BasicToggle_FilterShowUpdates_ControlsUpdates()
        {
            var settings = CreatePermissiveSettings();
            settings.FilterShowUpdates = false;
            var service = new ApplicationFilterService(settings);

            var filtered = service.FilterEntries(CreateSampleCatalog());

            Assert.IsFalse(filtered.Any(e => e.IsUpdate));
        }

        [TestMethod]
        public void BasicToggle_FilterShowTweaks_ControlsScriptTweaks()
        {
            var settings = CreatePermissiveSettings();
            settings.FilterShowTweaks = false;
            var service = new ApplicationFilterService(settings);

            var filtered = service.FilterEntries(CreateSampleCatalog());

            Assert.IsFalse(filtered.Any(e => e.IsScriptTweak));
        }

        [TestMethod]
        public void Presets_AllBuiltInPresets_FilterCatalogAccurately()
        {
            var catalog = CreateSampleCatalog();
            var settings = new AppSettings();
            var service = new ApplicationFilterService(settings);

            service.ApplyPreset(FilterPreset.Everything);
            Assert.HasCount(catalog.Count, service.FilterEntries(catalog));

            service.ApplyPreset(FilterPreset.BasicApplications);
            var basic = service.FilterEntries(catalog);
            Assert.IsTrue(basic.Any(e => e.DisplayName == "Regular App"));
            Assert.IsTrue(basic.Any(e => e.DisplayName == "Calculator Store"));
            Assert.IsFalse(basic.Any(e => e.DisplayName == "Microsoft Office"));
            Assert.IsFalse(basic.Any(e => e.IsOrphaned));
            Assert.IsFalse(basic.Any(e => e.IsScriptTweak));

            service.ApplyPreset(FilterPreset.AdvancedApplications);
            var adv = service.FilterEntries(catalog);
            Assert.IsTrue(adv.Any(e => e.IsOrphaned));
            Assert.IsTrue(adv.Any(e => e.IsScriptTweak));

            service.ApplyPreset(FilterPreset.SystemComponents);
            var sys = service.FilterEntries(catalog);
            Assert.HasCount(1, sys);
            Assert.AreEqual("Runtime Component", sys[0].DisplayName);

            service.ApplyPreset(FilterPreset.WebBrowsers);
            var browsers = service.FilterEntries(catalog);
            Assert.HasCount(1, browsers);
            Assert.AreEqual("Firefox Browser", browsers[0].DisplayName);

            service.ApplyPreset(FilterPreset.Tweaks);
            var tweaks = service.FilterEntries(catalog);
            Assert.HasCount(1, tweaks);
            Assert.AreEqual("Disable Telemetry Tweak", tweaks[0].DisplayName);

            service.ApplyPreset(FilterPreset.Unregistered);
            var unreg = service.FilterEntries(catalog);
            Assert.HasCount(1, unreg);
            Assert.AreEqual("Orphaned Tool", unreg[0].DisplayName);

            service.ApplyPreset(FilterPreset.Updates);
            var updates = service.FilterEntries(catalog);
            Assert.HasCount(1, updates);
            Assert.AreEqual("KB5001234 Update", updates[0].DisplayName);

            service.ApplyPreset(FilterPreset.Invalid);
            var invalid = service.FilterEntries(catalog);
            Assert.HasCount(1, invalid);
            Assert.AreEqual("Broken App", invalid[0].DisplayName);

            service.ApplyPreset(FilterPreset.WindowsFeatures);
            var features = service.FilterEntries(catalog);
            Assert.HasCount(1, features);
            Assert.AreEqual("Hyper-V Feature", features[0].DisplayName);

            service.ApplyPreset(FilterPreset.StoreApps);
            var store = service.FilterEntries(catalog);
            Assert.HasCount(1, store);
            Assert.AreEqual("Calculator Store", store[0].DisplayName);

            service.ApplyPreset(FilterPreset.AutomaticallyStarted);
            Assert.IsEmpty(service.FilterEntries(catalog));
        }

        [TestMethod]
        public void GenerateEquivalentFilter_MatchesBasicFilterOutputIdentically()
        {
            var catalog = CreateSampleCatalog();
            var settings = new AppSettings
            {
                FilterHideMicrosoft = true,
                FilterShowStoreApps = true,
                FilterShowWinFeatures = false,
                AdvancedDisplayOrphans = false,
                FilterShowProtected = false,
                FilterShowSystemComponents = false,
                FilterShowUpdates = false,
                FilterShowTweaks = false
            };

            var service = new ApplicationFilterService(settings);
            var basicMatches = service.FilterEntries(catalog).Select(e => e.DisplayName).ToList();

            var equivalentList = new UninstallList(service.GenerateEquivalentFilter());
            var advancedMatches = catalog.Where(e => equivalentList.TestEntry(e) == true).Select(e => e.DisplayName).ToList();

            CollectionAssert.AreEqual(basicMatches, advancedMatches);
        }

        [TestMethod]
        public void GenerateEquivalentFilter_WithSearchCondition_PreservesSearchSemantics()
        {
            var catalog = CreateSampleCatalog();
            var settings = CreatePermissiveSettings();
            settings.FilterHideMicrosoft = true;

            var service = new ApplicationFilterService(settings);
            service.SetSearch("App", ComparisonMethod.Contains, nameof(ApplicationUninstallerEntry.DisplayName));

            var basicMatches = service.FilterEntries(catalog).Select(e => e.DisplayName).ToList();
            var equivalentList = new UninstallList(service.GenerateEquivalentFilter());
            var advancedMatches = catalog.Where(e => equivalentList.TestEntry(e) == true).Select(e => e.DisplayName).ToList();

            Assert.IsNotEmpty(basicMatches);
            CollectionAssert.AreEqual(basicMatches, advancedMatches);
        }

        [TestMethod]
        public void AdvancedBculOverride_IncludeAndExcludeRulesRoundTripThroughFile()
        {
            var catalog = CreateSampleCatalog();
            var bculPath = Path.Combine(Path.GetTempPath(), $"BCU_FilterTest_{Guid.NewGuid():N}.bcul");

            try
            {
                var list = new UninstallList(new[]
                {
                    new Filter("Include Acme or Mozilla", false,
                        new FilterCondition("Acme|Mozilla", ComparisonMethod.Regex, nameof(ApplicationUninstallerEntry.Publisher))),
                    new Filter("Exclude Firefox", true,
                        new FilterCondition("Firefox", ComparisonMethod.Contains, nameof(ApplicationUninstallerEntry.DisplayName)))
                });
                list.SaveToFile(bculPath);

                var reloaded = UninstallList.ReadFromFile(bculPath);
                var service = new ApplicationFilterService(CreatePermissiveSettings())
                {
                    FilteringOverride = reloaded
                };

                Assert.IsTrue(service.IsAdvancedFilteringActive);
                var result = service.FilterEntries(catalog);
                Assert.HasCount(1, result);
                Assert.AreEqual("Regular App", result[0].DisplayName);

                service.FilteringOverride = null;
                Assert.IsFalse(service.IsAdvancedFilteringActive);
                Assert.HasCount(catalog.Count, service.FilterEntries(catalog));
            }
            finally
            {
                if (File.Exists(bculPath))
                    File.Delete(bculPath);
            }
        }

        [TestMethod]
        public void SearchCondition_InvertResults_ExcludesMatchingEntries()
        {
            var catalog = CreateSampleCatalog();
            var service = new ApplicationFilterService(CreatePermissiveSettings());
            service.SetSearch("Firefox", ComparisonMethod.Contains, nameof(ApplicationUninstallerEntry.DisplayName), invert: true);

            var filtered = service.FilterEntries(catalog);

            Assert.HasCount(catalog.Count - 1, filtered);
            Assert.IsFalse(filtered.Any(e => e.DisplayName == "Firefox Browser"));
        }

        [TestMethod]
        public void AdvancedFilterEditorViewModel_SelectingRuleNeverRebuildsOrFiresModified_AndRemoveWorks()
        {
            var prevUiCulture = BulkCrapUninstaller.Application.Resources.UiStrings.Culture;
            var prevThreadUiCulture = System.Threading.Thread.CurrentThread.CurrentUICulture;
            try
            {
                var zhHans = System.Globalization.CultureInfo.GetCultureInfo("zh-Hans");
                BulkCrapUninstaller.Application.Resources.UiStrings.Culture = zhHans;
                System.Threading.Thread.CurrentThread.CurrentUICulture = zhHans;

                var settings = new AppSettings
                {
                    FilterHideMicrosoft = true,
                    FilterShowStoreApps = false,
                    FilterShowWinFeatures = false,
                    AdvancedDisplayOrphans = false
                };
                var filterService = new ApplicationFilterService(settings);
                var generated = filterService.GenerateEquivalentFilter().ToList();
                Assert.IsNotEmpty(generated);
                // Generated filter names must be localized in zh-Hans (not raw English "Include all")
                Assert.IsFalse(generated.Any(f => string.Equals(f.Name, "Include all", StringComparison.Ordinal)), "Generated filter names must be localized.");

                var editor = new BulkCrapUninstaller.Application.ViewModels.AdvancedFilterEditorViewModel(
                    new FakeFilePickerService(),
                    new FakeDialogService());

                editor.LoadUninstallList(new UninstallList(generated));
                var initialCount = editor.Rules.Count;
                Assert.IsGreaterThanOrEqualTo(2, initialCount);

                var modifiedFired = 0;
                var collectionChangedFired = 0;
                editor.FiltersModified += (_, _) => modifiedFired++;
                editor.Rules.CollectionChanged += (_, _) => collectionChangedFired++;

                // Selecting rules back and forth must NEVER fire FiltersModified or mutate Rules
                editor.SelectedRule = editor.Rules[0];
                editor.SelectedRule = editor.Rules[1];
                Assert.AreEqual(0, modifiedFired, "Changing SelectedRule must NOT fire FiltersModified.");
                Assert.AreEqual(0, collectionChangedFired, "Changing SelectedRule must NOT rebuild/mutate Rules.");
                Assert.AreSame(editor.Rules[1], editor.SelectedRule);

                // Removing the selected rule removes exactly 1 item and fires FiltersModified
                var removedRule = editor.SelectedRule;
                editor.RemoveSelectedRuleCommand.Execute(null);
                Assert.HasCount(initialCount - 1, editor.Rules);
                Assert.IsFalse(editor.Rules.Contains(removedRule));
                Assert.IsGreaterThanOrEqualTo(1, modifiedFired);
            }
            finally
            {
                BulkCrapUninstaller.Application.Resources.UiStrings.Culture = prevUiCulture;
                System.Threading.Thread.CurrentThread.CurrentUICulture = prevThreadUiCulture;
            }
        }

        [TestMethod]
        public void SearchCondition_InvalidRegexNeverThrows_AndBulkObservableCollectionFiresSingleReset()
        {
            var catalog = CreateSampleCatalog();
            var service = new ApplicationFilterService(CreatePermissiveSettings());

            foreach (var invalidPattern in new[] { "[(", "*unclosed", "\\", "[a-z" })
            {
                service.SetSearch(invalidPattern, ComparisonMethod.Regex, nameof(ApplicationUninstallerEntry.DisplayName));
                var matches = service.FilterEntries(catalog);
                Assert.IsNotNull(matches);
                Assert.IsEmpty(matches, $"Invalid regex '{invalidPattern}' should safely return 0 matches instead of throwing.");
            }

            // BulkObservableCollection.ReplaceRange must fire a single Reset notification for 200 items
            var col = new BulkObservableCollection<int>();
            var events = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
            col.CollectionChanged += (_, e) => events.Add(e.Action);

            col.ReplaceRange(Enumerable.Range(1, 200));
            Assert.HasCount(200, col);
            Assert.HasCount(1, events, "ReplaceRange must emit exactly 1 Reset notification instead of 200 Add events.");
            Assert.AreEqual(System.Collections.Specialized.NotifyCollectionChangedAction.Reset, events[0]);
        }
    }
}
