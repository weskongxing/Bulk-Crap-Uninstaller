using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Services;
using BulkCrapUninstaller.Application.ViewModels;
using Klocman.IO;
using Klocman.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SimpleTreeMap;
using UninstallTools;

namespace BulkCrapUninstallerTests
{
    [TestClass]
    public class ExportAndPresentationTests
    {
        private string _tempDir = null!;

        [TestInitialize]
        public void TestInitialize()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "BCU_ExportTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TestCleanup()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void ApplicationPresentationMapper_FormatsGroupsAndSortsAll20Columns()
        {
            var allColumns = Enum.GetValues<ApplicationColumnId>();
            Assert.HasCount(20, allColumns);

            var guid = Guid.Parse("{11223344-5566-7788-99AA-BBCCDDEEFF00}");
            var entry = new ApplicationUninstallerEntry
            {
                DisplayName = "Éclair Editor",
                Publisher = "Acme Software Inc.",
                DisplayVersion = "4.2.1",
                InstallDate = new DateTime(2025, 6, 15),
                EstimatedSize = FileSize.FromKilobytes(20480),
                Is64Bit = MachineType.X64,
                UninstallString = "\"C:\\BCU\\helper.exe\" /u",
                QuietUninstallString = "\"C:\\BCU\\helper.exe\" /u /quiet",
                AboutUrl = "https://acme.example.com/eclair",
                InstallSource = @"D:\Installers\Eclair\",
                InstallLocation = @"C:\Program Files\Acme\Eclair",
                UninstallerKind = UninstallerType.Msiexec,
                SystemComponent = false,
                IsProtected = true,
                IsRegistered = true,
                IsValid = true,
                RegistryKeyName = "EclairKey",
                BundleProviderKey = guid,
                CustomNote = "Keep license key"
            };
            entry.SetCertificate(null, true);

            var settings = new AppSettings { AdvancedTestCertificates = true };
            var mapper = new ApplicationPresentationMapper(settings, @"C:\BCU");

            foreach (var col in allColumns)
            {
                var text = mapper.GetColumnText(entry, col);
                var group = mapper.GetGroupKey(entry, col);
                var sortKey = mapper.GetSortKey(entry, col);

                Assert.IsNotNull(text, $"Column text was null for {col}");
                Assert.IsFalse(string.IsNullOrEmpty(group), $"Group key was empty for {col}");
                Assert.IsNotNull(sortKey, $"Sort key was null for {col}");
            }

            // Specific formatting & grouping parity assertions
            Assert.AreEqual("E", mapper.GetGroupKey(entry, ApplicationColumnId.DisplayName)); // StripAccents('É') -> 'E'
            Assert.AreEqual("4.x", mapper.GetGroupKey(entry, ApplicationColumnId.DisplayVersion));
            Assert.AreEqual("2025", mapper.GetGroupKey(entry, ApplicationColumnId.InstallDate));
            Assert.AreEqual("acme.example.com", mapper.GetGroupKey(entry, ApplicationColumnId.About));
            Assert.AreEqual("helper.exe /u", mapper.GetColumnText(entry, ApplicationColumnId.UninstallString));
            Assert.AreEqual("{11223344-5566-7788-99AA-BBCCDDEEFF00}", mapper.GetColumnText(entry, ApplicationColumnId.Guid));
            Assert.AreEqual("Keep license key", mapper.GetColumnText(entry, ApplicationColumnId.CustomNote));

            // ApplicationListItem presentation wrapper
            var item = new ApplicationListItem(entry, mapper);
            item.RefreshPresentation();
            Assert.AreEqual("Éclair Editor", item.DisplayName);
            Assert.AreEqual(20480, item.SizeKb);
            Assert.AreEqual(ApplicationHighlightKind.Verified, item.HighlightKind);
        }

        [TestMethod]
        public void ApplicationPresentationMapper_SemanticHighlightsAndColorBlindPalette()
        {
            var settings = new AppSettings
            {
                AdvancedHighlightSpecial = true,
                AdvancedTestInvalid = true,
                AdvancedTestCertificates = true,
                MiscColorblind = false
            };
            var mapper = new ApplicationPresentationMapper(settings);

            var storeApp = new ApplicationUninstallerEntry { UninstallerKind = UninstallerType.StoreApp, IsValid = true };
            var winFeature = new ApplicationUninstallerEntry { UninstallerKind = UninstallerType.WindowsFeature, IsValid = true };
            var orphan = new ApplicationUninstallerEntry { IsOrphaned = true, IsValid = true };
            var invalid = new ApplicationUninstallerEntry { IsValid = false };

            Assert.AreEqual(ApplicationHighlightKind.WindowsStoreApp, mapper.GetHighlightKind(storeApp));
            Assert.AreEqual(ApplicationHighlightKind.WindowsFeature, mapper.GetHighlightKind(winFeature));
            Assert.AreEqual(ApplicationHighlightKind.Unregistered, mapper.GetHighlightKind(orphan));
            Assert.AreEqual(ApplicationHighlightKind.Invalid, mapper.GetHighlightKind(invalid));

            var normalColor = mapper.GetHighlightColor(storeApp);
            settings.MiscColorblind = true;
            var colorBlindColor = mapper.GetHighlightColor(storeApp);

            Assert.AreEqual(ApplicationHighlightPalette.Normal.WindowsStoreApp, normalColor);
            Assert.AreEqual(ApplicationHighlightPalette.ColorBlind.WindowsStoreApp, colorBlindColor);
            Assert.AreNotEqual(normalColor, colorBlindColor);
        }

        [TestMethod]
        public void ExportService_GeneratesBatchScriptAndExportsXmlAndJson()
        {
            var service = new ExportService();
            var entries = new[]
            {
                new ApplicationUninstallerEntry
                {
                    DisplayName = "QuietApp",
                    Publisher = "Acme",
                    UninstallString = "uninst1.exe",
                    QuietUninstallString = "uninst1.exe /S",
                    EstimatedSize = FileSize.FromKilobytes(1024),
                    BundleProviderKey = Guid.Parse("{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}")
                },
                new ApplicationUninstallerEntry
                {
                    DisplayName = "LoudApp",
                    Publisher = "Contoso",
                    UninstallString = "uninst2.exe",
                    EstimatedSize = FileSize.FromKilobytes(2048)
                }
            };

            // .bat export
            var batPath = Path.Combine(_tempDir, "uninstall.bat");
            service.ExportBatchUninstallScript(entries, batPath);
            var bat = File.ReadAllText(batPath);
            Assert.Contains("@echo off", bat);
            Assert.Contains("uninst1.exe /S", bat);
            Assert.Contains("uninst2.exe", bat);
            Assert.Contains("pause", bat);
            Assert.Contains("exit", bat);

            // XML export
            var xmlPath = Path.Combine(_tempDir, "apps.xml");
            service.ExportXml(entries, xmlPath);
            var deserialized = SerializationTools.DeserializeFromXml<ApplicationEntrySerializer>(xmlPath);
            Assert.IsNotNull(deserialized);
            Assert.HasCount(2, deserialized.Items);

            // JSON export
            var jsonPath = Path.Combine(_tempDir, "apps.json");
            service.ExportJson(entries, jsonPath);
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            Assert.AreEqual(JsonValueKind.Array, doc.RootElement.ValueKind);
            Assert.AreEqual(2, doc.RootElement.GetArrayLength());
            Assert.AreEqual("QuietApp", doc.RootElement[0].GetProperty("DisplayName").GetString());
            Assert.AreEqual(1024, doc.RootElement[0].GetProperty("EstimatedSizeKb").GetInt64());
        }

        [TestMethod]
        public void ExportService_GeneratesStoreAppPowerShellScript()
        {
            var service = new ExportService();
            var storeApp = new ApplicationUninstallerEntry
            {
                DisplayName = "Sample Store App",
                UninstallerKind = UninstallerType.StoreApp,
                Comment = "Contoso.SampleApp_1.0.0.0_x64__8wekyb3d8bbwe",
                RegistryKeyName = "Contoso.SampleApp_1.0.0.0_x64__8wekyb3d8bbwe",
                UninstallString = "StoreAppHelper.exe /uninstall Contoso.SampleApp_1.0.0.0_x64__8wekyb3d8bbwe"
            };

            var ps1Path = Path.Combine(_tempDir, "remove-store-apps.ps1");
            service.ExportStoreAppPowerShellScript(new[] { storeApp }, ps1Path);
            var script = File.ReadAllText(ps1Path);

            Assert.IsFalse(string.IsNullOrWhiteSpace(script));
            Assert.Contains("Contoso.SampleApp_1.0.0.0_x64__8wekyb3d8bbwe", script);
        }

        [TestMethod]
        public void OnlineSearchTools_GeneratesValidUrlsForAll8SearchEnginesIncludingBing()
        {
            var allEngines = Enum.GetValues<OnlineSearchEngine>();
            Assert.HasCount(8, allEngines);
            Assert.AreEqual(OnlineSearchEngine.Google, allEngines[0]);
            Assert.AreEqual(OnlineSearchEngine.Bing, allEngines[1]);

            var entry = new ApplicationUninstallerEntry
            {
                DisplayName = "Visual Studio Code"
            };

            var expectedHosts = new Dictionary<OnlineSearchEngine, (string Prefix, string ExpectedSpaceEncoding)>
            {
                [OnlineSearchEngine.Google] = ("https://www.google.com/search?q=", "+"),
                [OnlineSearchEngine.Bing] = ("https://www.bing.com/search?q=", "+"),
                [OnlineSearchEngine.AlternativeTo] = ("https://alternativeto.net/browse/search/?q=", "+"),
                [OnlineSearchEngine.Slant] = ("https://www.slant.co/search?query=", "%20"),
                [OnlineSearchEngine.FossHub] = ("https://www.fosshub.com/search/", "%20"),
                [OnlineSearchEngine.SourceForge] = ("https://sourceforge.net/directory/?q=", "%20"),
                [OnlineSearchEngine.FileHippo] = ("http://filehippo.com/search?q=", "+"),
                [OnlineSearchEngine.GitHub] = ("https://github.com/search?q=", "+")
            };

            foreach (var engine in allEngines)
            {
                var url = OnlineSearchTools.BuildSearchUrl(entry, engine);
                Assert.IsTrue(Uri.TryCreate(url, UriKind.Absolute, out _), $"Invalid URL for {engine}: {url}");
                Assert.StartsWith(expectedHosts[engine].Prefix, url, $"Wrong prefix for {engine}: {url}");
                Assert.Contains(expectedHosts[engine].ExpectedSpaceEncoding, url, $"Expected separator '{expectedHosts[engine].ExpectedSpaceEncoding}' for {engine}: {url}");
            }
        }

        [TestMethod]
        public void AdvancedClipboardFormatter_SubstitutesTokensAndUnescapes()
        {
            var entry = new ApplicationUninstallerEntry
            {
                DisplayName = "MyApp",
                Publisher = "MyPub",
                DisplayVersion = "2.5"
            };

            var formatted = AdvancedClipboardFormatter.FormatEntry("{DisplayName}\\t{Publisher} ({DisplayVersion})", entry, unescape: true);

            Assert.AreEqual("MyApp\tMyPub (2.5)", formatted);
        }

        [TestMethod]
        public void TreeMapLayoutEngine_LayoutInvariants_BoundsNonOverlapAreaAndHitTest()
        {
            const int width = 800;
            const int height = 400;

            var items = new[]
            {
                (Name: "AppA", Size: 5000.0, Color: Color.Blue),
                (Name: "AppB", Size: 2500.0, Color: Color.Green),
                (Name: "AppC", Size: 1200.0, Color: Color.Orange),
                (Name: "AppD", Size: 800.0, Color: Color.Purple),
                (Name: "AppE", Size: 500.0, Color: Color.Teal),
                (Name: "ZeroIgnored", Size: 0.0, Color: Color.Gray)
            };

            var rects = TreeMapLayoutEngine.ComputeLayout(
                items,
                width,
                height,
                x => x.Size,
                x => x.Name,
                x => x.Color,
                useLogValueScaling: false,
                borderThickness: 1);

            Assert.IsNotEmpty(rects);
            Assert.IsFalse(rects.SelectMany(r => r.Slice.Elements).Any(e => e.Text == "ZeroIgnored"));

            long totalArea = 0;
            for (var i = 0; i < rects.Count; i++)
            {
                var a = rects[i];
                Assert.IsGreaterThanOrEqualTo(0, a.X);
                Assert.IsGreaterThanOrEqualTo(0, a.Y);
                Assert.IsLessThanOrEqualTo(width, a.X + a.Width);
                Assert.IsLessThanOrEqualTo(height, a.Y + a.Height);
                Assert.IsGreaterThan(0, a.Width);
                Assert.IsGreaterThan(0, a.Height);

                totalArea += (long)a.Width * a.Height;

                // Pairwise non-overlap invariant
                var rectA = new Rectangle(a.X, a.Y, a.Width, a.Height);
                for (var j = i + 1; j < rects.Count; j++)
                {
                    var b = rects[j];
                    var rectB = new Rectangle(b.X, b.Y, b.Width, b.Height);
                    Assert.IsFalse(rectA.IntersectsWith(rectB), $"Rectangles {i} and {j} overlap: {rectA} vs {rectB}");
                }

                // HitTest inside center of rectangle must hit this rectangle
                var hit = TreeMapLayoutEngine.HitTest(rects, a.X + a.Width / 2, a.Y + a.Height / 2);
                Assert.AreSame(a, hit);
            }

            // Total tiled area should fill viewport cleanly
            Assert.AreEqual((long)width * height, totalArea);

            // HitTest outside viewport returns null
            Assert.IsNull(TreeMapLayoutEngine.HitTest(rects, -5, -5));
            Assert.IsNull(TreeMapLayoutEngine.HitTest(rects, width + 10, height + 10));
        }

        [TestMethod]
        public void TreeMapViewModel_LogScalingAndClickSelectionSync()
        {
            var mapper = new ApplicationPresentationMapper(new AppSettings());
            var vm = new TreeMapViewModel(mapper);

            var entries = new[]
            {
                new ApplicationUninstallerEntry { DisplayName = "BigApp", EstimatedSize = FileSize.FromKilobytes(1_000_000) },
                new ApplicationUninstallerEntry { DisplayName = "SmallApp", EstimatedSize = FileSize.FromKilobytes(100) }
            };

            vm.Populate(entries);
            vm.UpdateViewport(600, 300);
            Assert.IsNotEmpty(vm.Blocks);

            // Enable log scaling and verify layout stays valid
            vm.UseLogValueScaling = true;
            Assert.IsNotEmpty(vm.Blocks);

            IReadOnlyList<ApplicationUninstallerEntry>? selectedFromClick = null;
            vm.SelectionRequested += (_, sel) => selectedFromClick = sel;

            var first = vm.Blocks[0];
            vm.HandleHover(first.X + first.Width / 2, first.Y + first.Height / 2);
            Assert.IsFalse(string.IsNullOrEmpty(vm.HoveredLabel));

            vm.HandleClick(first.X + first.Width / 2, first.Y + first.Height / 2, addToSelection: false);
            Assert.IsNotNull(selectedFromClick);
            Assert.IsNotEmpty(selectedFromClick);
        }

        [TestMethod]
        public void AppPropertiesService_ExtractOverview_LocalizesIsScriptTweakAndOmitsRatingIdInZhHans()
        {
            var prevUiCulture = BulkCrapUninstaller.Application.Resources.UiStrings.Culture;
            var prevLocCulture = BulkCrapUninstaller.Application.Resources.Localisable.Culture;
            var prevThreadUiCulture = System.Threading.Thread.CurrentThread.CurrentUICulture;

            try
            {
                var zhHans = System.Globalization.CultureInfo.GetCultureInfo("zh-Hans");
                BulkCrapUninstaller.Application.Resources.UiStrings.Culture = zhHans;
                BulkCrapUninstaller.Application.Resources.Localisable.Culture = zhHans;
                System.Threading.Thread.CurrentThread.CurrentUICulture = zhHans;

                var entry = new ApplicationUninstallerEntry
                {
                    DisplayName = "SampleApp",
                    Publisher = "SamplePub",
                    RatingId = "SampleRatingKey",
                    IsValid = true
                };

                var propsService = new AppPropertiesService();
                var props = propsService.GetProperties(entry, PropertyCategory.Overview);
                Assert.IsNotEmpty(props);

                var names = props.Select(p => p.Name).ToList();
                Assert.IsFalse(names.Contains("IsScriptTweak"), "Raw C# property 'IsScriptTweak' must be localized.");
                Assert.IsFalse(names.Contains("RatingId"), "Removed RatingId must be omitted from Properties Overview.");
                Assert.IsFalse(names.Contains("评分标识 ID"), "Removed RatingId must be omitted from Properties Overview.");
                CollectionAssert.Contains(names, "是否为微调脚本");
            }
            finally
            {
                BulkCrapUninstaller.Application.Resources.UiStrings.Culture = prevUiCulture;
                BulkCrapUninstaller.Application.Resources.Localisable.Culture = prevLocCulture;
                System.Threading.Thread.CurrentThread.CurrentUICulture = prevThreadUiCulture;
            }
        }

        [TestMethod]
        public async System.Threading.Tasks.Task MainViewModel_OnlineSearch_StartupManagerUiMarshaling_AndPostRefreshCertHighlight()
        {
            var settingsSvc = new PortableSettingsService(Path.Combine(_tempDir, "mainvm-wave6.settings"));
            settingsSvc.Settings.AdvancedTestCertificates = true;
            settingsSvc.Settings.AdvancedHighlightSpecial = true;
            settingsSvc.Settings.CacheCertificates = true;

            var locSvc = new BulkCrapUninstaller.Application.Localization.LocalizationService(settingsSvc);
            var dialog = new FakeDialogService { ConfirmResponse = true, OpenMultipleItemsResponse = true };
            var launcher = new FakeProcessLauncher { NetworkAvailable = true };
            var picker = new FakeFilePickerService();
            var windowSvc = new FakeWindowService
            {
                StartupManagerHandler = () => new UninstallTools.Startup.StartupEntryBase[] { new DummyStartupEntry("AutoStartA") }
            };
            var mapper = new ApplicationPresentationMapper(settingsSvc.Settings);

            var certCache = new CertificateCache(Path.Combine(_tempDir, "certs.cache"));
            var app1 = new ApplicationUninstallerEntry { DisplayName = "Visual Studio Code", IsValid = true, RegistryKeyName = "VSCode" };
            var app2 = new ApplicationUninstallerEntry { DisplayName = "Git for Windows", IsValid = true, RegistryKeyName = "Git" };
            app1.SetCertificate(null, true);
            certCache.SetItem(app1.GetCacheId(), null, true);

            var discovery = new FakeAppDiscoveryService { Apps = new[] { app1, app2 } };
            var workflow = new UninstallWorkflowService(
                settingsSvc.Settings, dialog, new FakeProgressService(), windowSvc,
                picker, launcher, new FakeProcessInspectorService(), new JunkCleanupService(settingsSvc.Settings));

            using var certSvc = new CertificateVerificationService(settingsSvc.Settings, certCache);
            using var mainVm = new MainViewModel(
                settingsSvc,
                new FakeAppearanceService(),
                locSvc,
                discovery,
                new ApplicationFilterService(settingsSvc.Settings),
                mapper,
                certSvc,
                workflow,
                new FakeUpdateCheckService(),
                new ExportService(),
                new FakeUsageTrackingService(),
                dialog,
                new FakeProgressService(),
                picker,
                windowSvc,
                new FakeClipboardService(),
                launcher,
                new FilterSidebarViewModel(settingsSvc.Settings),
                new AdvancedFilterEditorViewModel(picker, dialog),
                new TreeMapViewModel(mapper));

            // Track UI dispatcher enforcement (simulates WinUI DispatcherQueue checking thread affinity)
            var uiDispatcherCalls = 0;
            var onUiThread = false;
            var offThreadPropertyMutations = 0;
            mainVm.SetUiDispatcher(action =>
            {
                uiDispatcherCalls++;
                var prev = onUiThread;
                onUiThread = true;
                try { action(); }
                finally { onUiThread = prev; }
            });

            var refreshedEvents = 0;
            mainVm.ApplicationsRefreshed += (_, _) =>
            {
                refreshedEvents++;
                if (!onUiThread) offThreadPropertyMutations++;
            };

            await mainVm.RefreshApplicationsAsync();
            Assert.HasCount(2, mainVm.FilteredApplications);
            Assert.AreEqual(1, refreshedEvents);

            var item1 = mainVm.FilteredApplications.Single(x => x.DisplayName == "Visual Studio Code");
            var item2 = mainVm.FilteredApplications.Single(x => x.DisplayName == "Git for Windows");

            // 1. Single-selection Online Search opens immediately (0 confirmation prompts) for all 7 engines
            mainVm.UpdateSelection(new[] { item1 });
            foreach (var engine in Enum.GetValues<OnlineSearchEngine>())
            {
                launcher.OpenedUrls.Clear();
                await mainVm.SearchOnlineCommand.ExecuteAsync(engine);
                Assert.HasCount(1, launcher.OpenedUrls, $"Expected 1 opened URL for {engine}");
            }
            Assert.AreEqual(0, dialog.OpenMultipleCallCount, "Single-app online search must open immediately without multi-open confirmation.");

            // 2. Multi-selection Online Search prompts confirmation and opens all URLs
            mainVm.UpdateSelection(new[] { item1, item2 });
            launcher.OpenedUrls.Clear();
            await mainVm.SearchOnlineCommand.ExecuteAsync(OnlineSearchEngine.GitHub);
            Assert.AreEqual(1, dialog.OpenMultipleCallCount);
            Assert.HasCount(2, launcher.OpenedUrls);

            // 3. Startup Manager close marshals ALL post-await item.RefreshPresentation() & StatusText mutations onto UI dispatcher (Item 1 crash fix)
            item1.PropertyChanged += (_, _) => { if (!onUiThread) offThreadPropertyMutations++; };
            var callsBeforeStartup = uiDispatcherCalls;
            await mainVm.OpenStartupManagerCommand.ExecuteAsync(null);
            Assert.AreEqual(1, discovery.ReassignStartupEntriesCallCount);
            Assert.IsGreaterThan(callsBeforeStartup, uiDispatcherCalls, "OpenStartupManagerAsync must marshal post-await updates onto UI dispatcher.");
            Assert.AreEqual(0, offThreadPropertyMutations, "Zero off-thread PropertyChanged / ApplicationsRefreshed emissions allowed.");

            // 4. Post-uninstall refresh pre-populates cached certificates so row colors survive refresh immediately (Item 4)
            var freshApp1 = new ApplicationUninstallerEntry { DisplayName = "Visual Studio Code", IsValid = true, RegistryKeyName = "VSCode" };
            discovery.Apps = new[] { freshApp1 };
            await mainVm.RefreshApplicationsAsync();
            Assert.AreEqual(2, refreshedEvents);
            var reloadedItem = mainVm.FilteredApplications.Single();
            Assert.AreEqual(ApplicationHighlightKind.Verified, reloadedItem.HighlightKind, "Cached verified certificate must preserve green row highlight after refresh.");

            // 5. Wave 9 Item 7: Cancelling a mid-flight RefreshApplicationsAsync preserves 100% of pre-refresh list & HighlightKind
            var scanStarted = new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
            discovery.DiscoverOverride = async ct =>
            {
                scanStarted.TrySetResult(true);
                await System.Threading.Tasks.Task.Delay(5000, ct);
                return Array.Empty<ApplicationUninstallerEntry>();
            };

            var refreshTask = mainVm.RefreshApplicationsAsync();
            await scanStarted.Task;
            mainVm.CancelRefreshCommand.Execute(null);
            await refreshTask;

            Assert.IsFalse(mainVm.IsRefreshing, "IsRefreshing must reset to false after cancel.");
            Assert.IsFalse(mainVm.IsApplicationLocked, "IsApplicationLocked must reset to false after cancel.");
            Assert.HasCount(1, mainVm.AllEntries, "Pre-refresh AllEntries must be preserved intact when refresh is cancelled.");
            Assert.HasCount(1, mainVm.FilteredApplications, "Pre-refresh FilteredApplications must NEVER be cleared on cancel.");
            Assert.AreEqual("Visual Studio Code", mainVm.FilteredApplications[0].DisplayName);
            Assert.AreEqual(ApplicationHighlightKind.Verified, mainVm.FilteredApplications[0].HighlightKind, "Row highlight must remain intact after cancelled refresh.");
        }

        [TestMethod]
        public void IconExtractionGuards_RejectOwnHelpersAndParseQuotedIndexedDisplayIcon()
        {
            var appBinDir = UninstallToolsGlobalConfig.AssemblyLocation;
            Assert.IsTrue(UninstallToolsGlobalConfig.IsOwnHelperBinary(Path.Combine(appBinDir, "UniversalUninstaller.exe"), @"C:\Program Files\VSCode"));
            Assert.IsTrue(UninstallToolsGlobalConfig.IsOwnHelperBinary(Path.Combine(appBinDir, "FluentUninstaller.exe"), @"C:\Program Files\VSCode"));
            Assert.IsTrue(UninstallToolsGlobalConfig.IsOwnHelperBinary(Path.Combine(appBinDir, "UninstallerAutomatizer.exe"), @"C:\Program Files\VSCode"));
            Assert.IsFalse(UninstallToolsGlobalConfig.IsOwnHelperBinary(@"C:\Program Files\Microsoft VS Code\Code.exe", @"C:\Program Files\Microsoft VS Code"));

            var fakeCodeExe = Path.Combine(_tempDir, "Code.exe");
            var fakeShellDll = Path.Combine(_tempDir, "shell.dll");
            File.WriteAllBytes(fakeCodeExe, Array.Empty<byte>());
            File.WriteAllBytes(fakeShellDll, Array.Empty<byte>());

            var parsed = UninstallToolsGlobalConfig.TryParseIconLocation($"\"{fakeCodeExe}\",0", out var iconPath, out var iconIndex);
            Assert.IsTrue(parsed);
            Assert.AreEqual(fakeCodeExe, iconPath);
            Assert.AreEqual(0, iconIndex);

            var parsedNeg = UninstallToolsGlobalConfig.TryParseIconLocation($"{fakeShellDll},-101", out var dllPath, out var negIndex);
            Assert.IsTrue(parsedNeg);
            Assert.AreEqual(fakeShellDll, dllPath);
            Assert.AreEqual(-101, negIndex);

            // Environment variable expansion + non-existent path rejection
            var relFromTemp = Path.GetRelativePath(Path.GetTempPath(), fakeCodeExe);
            var parsedEnv = UninstallToolsGlobalConfig.TryParseIconLocation($"\"%TEMP%\\{relFromTemp}\",2", out var envPath, out var envIndex);
            Assert.IsTrue(parsedEnv);
            Assert.AreEqual(Path.GetFullPath(fakeCodeExe), Path.GetFullPath(envPath!));
            Assert.AreEqual(2, envIndex);

            Assert.IsFalse(UninstallToolsGlobalConfig.TryParseIconLocation(@"C:\Definitely\NonExistent\Icon.exe,0", out _, out _));
        }

        [TestMethod]
        public void Wave12_IsSystemDirectory_HandlesExtendedLengthPrefixesWithoutThrowing()
        {
            var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var secHealth = Path.Combine(winDir, "System32", "SecurityHealth");

            Assert.IsTrue(UninstallToolsGlobalConfig.IsSystemDirectory(@"\\?\" + secHealth));
            Assert.IsTrue(UninstallToolsGlobalConfig.IsSystemDirectory(@"?\" + secHealth));
            Assert.IsFalse(UninstallToolsGlobalConfig.IsSystemDirectory(@"\\?\" + _tempDir));
            Assert.IsFalse(UninstallToolsGlobalConfig.IsSystemDirectory(@"?\" + _tempDir));
        }

        [TestMethod]
        public async System.Threading.Tasks.Task Wave12_MainViewModel_PrunesEntriesUninstalledImmediately_AndCoalescesConcurrentRefresh()
        {
            var settingsSvc = new PortableSettingsService(Path.Combine(_tempDir, "mainvm-wave12.settings"));
            var locSvc = new BulkCrapUninstaller.Application.Localization.LocalizationService(settingsSvc);
            var dialog = new FakeDialogService();
            var launcher = new FakeProcessLauncher();
            var picker = new FakeFilePickerService();
            var windowSvc = new FakeWindowService();
            var mapper = new ApplicationPresentationMapper(settingsSvc.Settings);

            var appA = new ApplicationUninstallerEntry { DisplayName = "App Alpha", IsValid = true, RegistryPath = @"HKLM\SOFTWARE\Alpha" };
            var appB = new ApplicationUninstallerEntry { DisplayName = "App Beta", IsValid = true, RegistryPath = @"HKLM\SOFTWARE\Beta" };
            var discovery = new FakeAppDiscoveryService { Apps = new[] { appA, appB } };
            var workflow = new StubUninstallWorkflowService();

            using var certSvc = new CertificateVerificationService(settingsSvc.Settings, new CertificateCache(Path.Combine(_tempDir, "certs-w12.cache")));
            using var mainVm = new MainViewModel(
                settingsSvc,
                new FakeAppearanceService(),
                locSvc,
                discovery,
                new ApplicationFilterService(settingsSvc.Settings),
                mapper,
                certSvc,
                workflow,
                new FakeUpdateCheckService(),
                new ExportService(),
                new FakeUsageTrackingService(),
                dialog,
                new FakeProgressService(),
                picker,
                windowSvc,
                new FakeClipboardService(),
                launcher,
                new FilterSidebarViewModel(settingsSvc.Settings),
                new AdvancedFilterEditorViewModel(picker, dialog),
                new TreeMapViewModel(mapper));

            mainVm.SetUiDispatcher(action => action());

            await mainVm.RefreshApplicationsAsync();
            Assert.HasCount(2, mainVm.AllEntries);
            Assert.HasCount(2, mainVm.FilteredApplications);
            mainVm.UpdateSelection(new[] { mainVm.FilteredApplications.Single(x => x.DisplayName == "App Alpha") });
            Assert.HasCount(1, mainVm.SelectedApplications);

            // 1. EntriesUninstalled immediately prunes uninstalled entries from AllEntries, FilteredApplications, and SelectedApplications
            workflow.RaiseEntriesUninstalled(new[] { appA });
            Assert.HasCount(1, mainVm.AllEntries);
            Assert.HasCount(1, mainVm.FilteredApplications);
            Assert.AreEqual("App Beta", mainVm.FilteredApplications[0].DisplayName);
            Assert.IsEmpty(mainVm.SelectedApplications);

            // 2. Concurrent ListRefreshRequested during an in-flight refresh coalesces into an automatic follow-up scan
            var scanCalls = 0;
            var firstScanStarted = new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirstScan = new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
            var secondScanFinished = new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);

            discovery.DiscoverOverride = async ct =>
            {
                var call = System.Threading.Interlocked.Increment(ref scanCalls);
                if (call == 1)
                {
                    firstScanStarted.TrySetResult(true);
                    await releaseFirstScan.Task.WaitAsync(ct);
                    return new[] { appA, appB };
                }

                secondScanFinished.TrySetResult(true);
                return new[] { appB };
            };

            var firstRefreshTask = mainVm.RefreshApplicationsAsync();
            await firstScanStarted.Task;
            Assert.IsTrue(mainVm.IsRefreshing);

            // Fire ListRefreshRequested mid-scan -> must set _pendingRefreshRequested instead of dropping
            workflow.RaiseListRefreshRequested();
            releaseFirstScan.TrySetResult(true);

            await firstRefreshTask;
            await secondScanFinished.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Allow coalesced follow-up refresh to finish cleanly
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (mainVm.IsRefreshing && DateTime.UtcNow < deadline)
                await System.Threading.Tasks.Task.Delay(20);

            Assert.AreEqual(2, scanCalls, "Coalesced ListRefreshRequested must trigger an authoritative second scan.");
            Assert.IsFalse(mainVm.IsRefreshing, "IsRefreshing must reset to false after coalesced refresh.");
            Assert.IsFalse(mainVm.IsApplicationLocked, "IsApplicationLocked must reset to false after coalesced refresh.");
            Assert.HasCount(1, mainVm.FilteredApplications);
            Assert.AreEqual("App Beta", mainVm.FilteredApplications[0].DisplayName);
        }

        private sealed class StubUninstallWorkflowService : IUninstallWorkflowService
        {
            public object PublicUninstallLock { get; } = new();
            public bool IsUninstallRunning => false;
            public event EventHandler<bool>? ApplicationLockChanged;
            public event EventHandler? ListRefreshRequested;
            public event EventHandler<IReadOnlyList<ApplicationUninstallerEntry>>? EntriesUninstalled;

            public void RaiseEntriesUninstalled(IReadOnlyList<ApplicationUninstallerEntry> entries) => EntriesUninstalled?.Invoke(this, entries);
            public void RaiseListRefreshRequested() => ListRefreshRequested?.Invoke(this, EventArgs.Empty);

            public System.Threading.Tasks.Task<bool> RunBulkUninstallAsync(IEnumerable<ApplicationUninstallerEntry> s, IEnumerable<ApplicationUninstallerEntry> a, bool q) => System.Threading.Tasks.Task.FromResult(true);
            public System.Threading.Tasks.Task<bool> RunManualUninstallAsync(IEnumerable<ApplicationUninstallerEntry> s, IEnumerable<ApplicationUninstallerEntry> a) => System.Threading.Tasks.Task.FromResult(true);
            public System.Threading.Tasks.Task<bool> RunMsiUninstallAsync(UninstallTools.Uninstaller.MsiUninstallModes m, IEnumerable<ApplicationUninstallerEntry> s) => System.Threading.Tasks.Task.FromResult(true);
            public System.Threading.Tasks.Task<bool> RunModifyAsync(IEnumerable<ApplicationUninstallerEntry> s) => System.Threading.Tasks.Task.FromResult(true);
            public System.Threading.Tasks.Task<bool> RunProgramFilesCleanupAsync(IEnumerable<ApplicationUninstallerEntry> a) => System.Threading.Tasks.Task.FromResult(true);
            public System.Threading.Tasks.Task<bool> RunUninstallFromDirectoryAsync(IEnumerable<ApplicationUninstallerEntry> a) => System.Threading.Tasks.Task.FromResult(true);
            public System.Threading.Tasks.Task<IReadOnlyList<ApplicationUninstallerEntry>> ResolveAppsFromDirectoriesAsync(IEnumerable<ApplicationUninstallerEntry> a, IEnumerable<DirectoryInfo> d) => System.Threading.Tasks.Task.FromResult<IReadOnlyList<ApplicationUninstallerEntry>>(Array.Empty<ApplicationUninstallerEntry>());
            public System.Threading.Tasks.Task<bool> BeginSystemRestoreAsync(int c, bool ask = true) => System.Threading.Tasks.Task.FromResult(false);
            public void EndSystemRestore() { }
            public void CancelSystemRestore() { }
            public System.Threading.Tasks.Task RunExternalCommandsAsync(string commands, BulkCrapUninstaller.Application.Abstractions.IProgressReporter? p = null) => System.Threading.Tasks.Task.CompletedTask;
            public System.Threading.Tasks.Task<bool> AskToSelfUninstallAsync() => System.Threading.Tasks.Task.FromResult(false);
            public System.Threading.Tasks.Task<bool> SearchForAndRemoveJunkAsync(IEnumerable<ApplicationUninstallerEntry> t, IEnumerable<ApplicationUninstallerEntry> a) => System.Threading.Tasks.Task.FromResult(true);
        }
    }
}
