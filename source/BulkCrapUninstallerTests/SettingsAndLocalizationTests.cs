using System;
using System.Globalization;
using System.IO;
using System.Linq;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.Resources;
using Klocman;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UninstallTools;

namespace BulkCrapUninstallerTests
{
    [TestClass]
    public class SettingsAndLocalizationTests
    {
        private string _tempDir = null!;

        [TestInitialize]
        public void TestInitialize()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "BCU_SettingsTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TestCleanup()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void PortableSettingsService_LoadsLegacyBCUninstallerSettingsXmlBackwardCompatibly()
        {
            var settingsPath = Path.Combine(_tempDir, "BCUninstaller.settings");
            var legacyXml = """
                <?xml version="1.0" encoding="utf-8"?>
                <Settings>
                  <MiscVersion>5.9.0.0</MiscVersion>
                  <FilterHideMicrosoft>True</FilterHideMicrosoft>
                  <FilterShowProtected>True</FilterShowProtected>
                  <FilterShowSystemComponents>True</FilterShowSystemComponents>
                  <FilterShowUpdates>True</FilterShowUpdates>
                  <AdvancedSimulate>True</AdvancedSimulate>
                  <UninstallConcurrency>True</UninstallConcurrency>
                  <UninstallConcurrentMaxCount>4</UninstallConcurrentMaxCount>
                  <MessagesRestorePoints>No</MessagesRestorePoints>
                  <MessagesRemoveJunk>Yes</MessagesRemoveJunk>
                  <BackupLeftovers>Yes</BackupLeftovers>
                  <ExternalEnable>True</ExternalEnable>
                  <ExternalPreCommands>C:\Tools\pre.bat</ExternalPreCommands>
                  <MiscColorblind>True</MiscColorblind>
                  <Language>de</Language>
                  <UninstallerListSortOrder>Descending</UninstallerListSortOrder>
                  <UninstallerListViewState>AAEAAAD/////AQAAAAAAAAAMAgAAAExTeXN0ZW0=</UninstallerListViewState>
                  <LEGACY_PC>
                    <WindowPosition>120, 80</WindowPosition>
                    <WindowSize>1440, 900</WindowSize>
                    <WindowState>Maximized</WindowState>
                    <BackupLeftoversDirectory>D:\BCUBackups</BackupLeftoversDirectory>
                  </LEGACY_PC>
                </Settings>
                """;

            File.WriteAllText(settingsPath, legacyXml);

            var service = new PortableSettingsService(settingsPath, new Version(6, 3, 0, 0));
            service.Load();

            Assert.IsTrue(service.IsAfterUpgrade);
            Assert.IsTrue(service.Settings.FilterHideMicrosoft);
            Assert.IsTrue(service.Settings.FilterShowProtected);
            Assert.IsTrue(service.Settings.FilterShowSystemComponents);
            Assert.IsTrue(service.Settings.FilterShowUpdates);
            Assert.IsTrue(service.Settings.AdvancedSimulate);
            Assert.AreEqual(4, service.Settings.UninstallConcurrentMaxCount);
            Assert.AreEqual(YesNoAsk.No, service.Settings.MessagesRestorePoints);
            Assert.AreEqual(YesNoAsk.Yes, service.Settings.MessagesRemoveJunk);
            Assert.AreEqual(YesNoAsk.Yes, service.Settings.BackupLeftovers);
            Assert.IsTrue(service.Settings.ExternalEnable);
            Assert.AreEqual(@"C:\Tools\pre.bat", service.Settings.ExternalPreCommands);
            Assert.IsTrue(service.Settings.MiscColorblind);
            Assert.AreEqual("de", service.Settings.Language);
            Assert.AreEqual(ListSortDirectionMode.Descending, service.Settings.UninstallerListSortDirection);
            Assert.AreEqual(120, service.Settings.WindowX);
            Assert.AreEqual(80, service.Settings.WindowY);
            Assert.AreEqual(1440, service.Settings.WindowWidth);
            Assert.AreEqual(900, service.Settings.WindowHeight);
            Assert.IsTrue(service.Settings.WindowIsMaximized);
            Assert.AreEqual(@"D:\BCUBackups", service.Settings.BackupLeftoversDirectory);
        }

        [TestMethod]
        [DataRow(AppThemeMode.System, AccentColorMode.System, "#0078D4", WindowBackdropMaterial.Mica)]
        [DataRow(AppThemeMode.Light, AccentColorMode.Custom, "#E3008C", WindowBackdropMaterial.MicaAlt)]
        [DataRow(AppThemeMode.Dark, AccentColorMode.Custom, "#107C10", WindowBackdropMaterial.Acrylic)]
        [DataRow(AppThemeMode.Dark, AccentColorMode.System, "#6B69D6", WindowBackdropMaterial.ThinAcrylic)]
        public void PortableSettingsService_PersistsAllAppearanceModesAndFourBackdrops(
            AppThemeMode themeMode,
            AccentColorMode accentMode,
            string customHex,
            WindowBackdropMaterial backdrop)
        {
            var settingsPath = Path.Combine(_tempDir, $"Appearance_{themeMode}_{backdrop}.settings");

            var writer = new PortableSettingsService(settingsPath, new Version(6, 3, 0, 0));
            writer.Settings.AppThemeMode = themeMode;
            writer.Settings.AccentColorMode = accentMode;
            writer.Settings.CustomAccentColorHex = customHex;
            writer.Settings.WindowBackdropMaterial = backdrop;
            writer.Save();

            var reader = new PortableSettingsService(settingsPath, new Version(6, 3, 0, 0));
            reader.Load();

            Assert.AreEqual(themeMode, reader.Settings.AppThemeMode);
            Assert.AreEqual(accentMode, reader.Settings.AccentColorMode);
            Assert.AreEqual(customHex, reader.Settings.CustomAccentColorHex);
            Assert.AreEqual(backdrop, reader.Settings.WindowBackdropMaterial);
        }

        [TestMethod]
        public void PortableSettingsService_JsonRoundTrip_PreservesSettings()
        {
            var settingsPath = Path.Combine(_tempDir, "BCUninstaller.settings");
            var jsonPath = Path.Combine(_tempDir, "settings.json");

            var service = new PortableSettingsService(settingsPath);
            service.Settings.AppThemeMode = AppThemeMode.Dark;
            service.Settings.WindowBackdropMaterial = WindowBackdropMaterial.ThinAcrylic;
            service.Settings.CustomAccentColorHex = "#CA5010";
            service.Settings.ColumnLayoutJson = "[{\"id\":\"DisplayName\",\"w\":250}]";
            service.SaveAsJson(jsonPath);

            var reloaded = new PortableSettingsService(settingsPath);
            reloaded.LoadFromJson(jsonPath);

            Assert.AreEqual(AppThemeMode.Dark, reloaded.Settings.AppThemeMode);
            Assert.AreEqual(WindowBackdropMaterial.ThinAcrylic, reloaded.Settings.WindowBackdropMaterial);
            Assert.AreEqual("#CA5010", reloaded.Settings.CustomAccentColorHex);
            Assert.AreEqual("[{\"id\":\"DisplayName\",\"w\":250}]", reloaded.Settings.ColumnLayoutJson);
        }

        [TestMethod]
        public void PortableSettingsService_SyncsLiveChangesToUninstallToolsGlobalConfig()
        {
            var prevSteam = UninstallToolsGlobalConfig.ScanSteam;
            var prevScoop = UninstallToolsGlobalConfig.ScanScoop;
            var prevQuiet = UninstallToolsGlobalConfig.QuietAutomatization;
            var prevDirs = UninstallToolsGlobalConfig.CustomProgramFiles;

            try
            {
                var service = new PortableSettingsService(Path.Combine(_tempDir, "sync.settings"));
                service.Settings.ScanSteam = false;
                service.Settings.ScanScoop = false;
                service.Settings.QuietAutomatization = false;
                service.Settings.FoldersCustomProgramDirs = "\"D:\\Games\"\r\nE:\\PortableApps";

                Assert.IsFalse(UninstallToolsGlobalConfig.ScanSteam);
                Assert.IsFalse(UninstallToolsGlobalConfig.ScanScoop);
                Assert.IsFalse(UninstallToolsGlobalConfig.QuietAutomatization);
                CollectionAssert.AreEqual(new[] { @"D:\Games", @"E:\PortableApps" }, UninstallToolsGlobalConfig.CustomProgramFiles);
            }
            finally
            {
                UninstallToolsGlobalConfig.ScanSteam = prevSteam;
                UninstallToolsGlobalConfig.ScanScoop = prevScoop;
                UninstallToolsGlobalConfig.QuietAutomatization = prevQuiet;
                UninstallToolsGlobalConfig.CustomProgramFiles = prevDirs;
            }
        }

        [TestMethod]
        public void AccentColorPaletteGenerator_AllPresetsAndExtremes_SatisfyLuminanceMonotonicityAndWcagContrast()
        {
            var testColors = AccentColorPaletteGenerator.FluentPresets
                .Select(p => p.Hex)
                .Concat(new[] { "#000000", "#FFFFFF", "#FFDD00", "#1A1A2E", "#FF0000", "#00FF00", "#0000FF" })
                .ToList();

            Assert.IsGreaterThanOrEqualTo(12, AccentColorPaletteGenerator.FluentPresets.Count);

            foreach (var hex in testColors)
            {
                var palette = AccentColorPaletteGenerator.Generate(hex);

                var lDark3 = palette.Dark3.RelativeLuminance();
                var lDark2 = palette.Dark2.RelativeLuminance();
                var lDark1 = palette.Dark1.RelativeLuminance();
                var lBase = palette.Base.RelativeLuminance();
                var lLight1 = palette.Light1.RelativeLuminance();
                var lLight2 = palette.Light2.RelativeLuminance();
                var lLight3 = palette.Light3.RelativeLuminance();

                Assert.IsLessThanOrEqualTo(lDark2 + 1e-9, lDark3, $"Dark3 <= Dark2 failed for {hex}");
                Assert.IsLessThanOrEqualTo(lDark1 + 1e-9, lDark2, $"Dark2 <= Dark1 failed for {hex}");
                Assert.IsLessThanOrEqualTo(lBase + 1e-9, lDark1, $"Dark1 <= Base failed for {hex}");
                Assert.IsLessThanOrEqualTo(lLight1 + 1e-9, lBase, $"Base <= Light1 failed for {hex}");
                Assert.IsLessThanOrEqualTo(lLight2 + 1e-9, lLight1, $"Light1 <= Light2 failed for {hex}");
                Assert.IsLessThanOrEqualTo(lLight3 + 1e-9, lLight2, $"Light2 <= Light3 failed for {hex}");

                var chosenContrast = RgbColor.ContrastRatio(palette.Base, palette.ForegroundOnBase);
                var alternate = palette.UseWhiteForeground ? RgbColor.Black : RgbColor.White;
                var alternateContrast = RgbColor.ContrastRatio(palette.Base, alternate);

                Assert.IsGreaterThanOrEqualTo(alternateContrast, chosenContrast, $"Foreground choice must maximize WCAG contrast for {hex}");
                Assert.IsGreaterThanOrEqualTo(4.5, chosenContrast, $"Chosen foreground must meet WCAG AA (4.5:1) for {hex}, got {chosenContrast:F2}");
            }
        }

        [TestMethod]
        public void AccentColorPaletteGenerator_HexParsing_HandlesFormatsAndInvalidFallback()
        {
            Assert.IsTrue(RgbColor.TryParseHex("#0078D4", out var c1));
            Assert.AreEqual(new RgbColor(0, 120, 212), c1);

            Assert.IsTrue(RgbColor.TryParseHex("FF107C10", out var c2));
            Assert.AreEqual(new RgbColor(16, 124, 16), c2);

            Assert.IsFalse(RgbColor.TryParseHex("not-a-color", out _));
            Assert.AreEqual(AccentColorPaletteGenerator.DefaultAccentHex, AccentColorPaletteGenerator.NormalizeHex("invalid"));
        }

        [TestMethod]
        public void LocalizationService_SupportsAll22LanguagesPlusEnglishWithCompleteKeys()
        {
            var prevCulture = Localisable.Culture;
            var prevUiCulture = UiStrings.Culture;
            var prevUtCulture = UninstallTools.Properties.Localisation.Culture;
            var prevThreadCulture = System.Threading.Thread.CurrentThread.CurrentCulture;
            var prevThreadUiCulture = System.Threading.Thread.CurrentThread.CurrentUICulture;
            var prevDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
            var prevDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

            try
            {
                var settingsService = new PortableSettingsService(Path.Combine(_tempDir, "loc.settings"));
                var locService = new LocalizationService(settingsService);

                // en-US + 22 translated languages = 23 bundled cultures
                Assert.HasCount(23, LocalizationService.BundledCultureCodes);
                Assert.HasCount(23, locService.SupportedCultures);

                var requiredLocalisableKeys = new[]
                {
                    nameof(Localisable.CertificateColumn_Verified),
                    nameof(Localisable.CertificateColumn_Unverified),
                    nameof(Localisable.CertificateColumn_NotFound),
                    nameof(Localisable.IntegrityColumn_Good),
                    nameof(Localisable.IntegrityColumn_Invalid),
                    nameof(Localisable.IntegrityColumn_Unregistered),
                    nameof(Localisable.MainWindow_Statusbar_StatusReady),
                    nameof(Localisable.UninstallProgressWindow_TaskDoneNextStep)
                };

                var requiredUiKeys = new[]
                {
                    "AboutBox.Title",
                    "AboutBox.button1.Text",
                    "AdvancedClipboardCopyWindow.Title"
                };

                foreach (var code in LocalizationService.BundledCultureCodes)
                {
                    locService.ApplyCulture(code);
                    var culture = locService.CurrentCulture;

                    foreach (var key in requiredLocalisableKeys)
                    {
                        var val = locService.GetLocalisable(key, culture);
                        Assert.IsFalse(string.IsNullOrWhiteSpace(val), $"Missing Localisable key '{key}' for culture '{code}'.");
                    }

                    foreach (var key in requiredUiKeys)
                    {
                        var val = locService.GetUiString(key, null, culture);
                        Assert.IsFalse(string.IsNullOrWhiteSpace(val), $"Missing UiStrings key '{key}' for culture '{code}'.");
                        Assert.AreNotEqual(key, val, $"UiStrings key '{key}' fell back to raw key for culture '{code}'.");
                    }

                    Assert.IsFalse(
                        string.IsNullOrWhiteSpace(UninstallTools.Properties.Localisation.Confidence_Good),
                        $"Missing UninstallTools.Localisation.Confidence_Good for culture '{code}'.");
                }

                // Alias resolution checks
                locService.ApplyCulture("zh-CN");
                Assert.AreEqual("zh-Hans", locService.CurrentCulture.Name);

                locService.ApplyCulture("zh-TW");
                Assert.AreEqual("zh-Hant", locService.CurrentCulture.Name);

                locService.ApplyCulture("de-DE");
                Assert.AreEqual("de", locService.CurrentCulture.Name);
            }
            finally
            {
                try { Klocman.Tools.ProcessTools.SetDefaultCulture(prevThreadUiCulture); } catch { }
                System.Threading.Thread.CurrentThread.CurrentCulture = prevThreadCulture;
                System.Threading.Thread.CurrentThread.CurrentUICulture = prevThreadUiCulture;
                CultureInfo.DefaultThreadCurrentCulture = prevDefaultCulture;
                CultureInfo.DefaultThreadCurrentUICulture = prevDefaultUiCulture;
                Localisable.Culture = prevCulture;
                UiStrings.Culture = prevUiCulture;
                UninstallTools.Properties.Localisation.Culture = prevUtCulture;
            }
        }

        [TestMethod]
        public void LocalizationProvider_LiveCultureSwitch_NotifiesAndTranslatesZhHansZhHantEnUs()
        {
            var prevCulture = Localisable.Culture;
            var prevUiCulture = UiStrings.Culture;
            var prevUtCulture = UninstallTools.Properties.Localisation.Culture;
            var prevThreadCulture = System.Threading.Thread.CurrentThread.CurrentCulture;
            var prevThreadUiCulture = System.Threading.Thread.CurrentThread.CurrentUICulture;
            var prevDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
            var prevDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

            try
            {
                var settingsService = new PortableSettingsService(Path.Combine(_tempDir, "live-loc.settings"));
                var locService = new LocalizationService(settingsService);

                var notifiedProps = new System.Collections.Generic.List<string?>();
                locService.Strings.PropertyChanged += (_, e) => notifiedProps.Add(e.PropertyName);

                locService.ApplyCulture("en-US");
                var enFile = locService.Strings["UI.Menu.File"];
                var enTheme = locService.Strings["UI.Settings.AppTheme"];
                var enAccent = locService.Strings["UI.Settings.AccentColor"];
                Assert.AreEqual("File", enFile);
                Assert.AreEqual("App Theme", enTheme);
                Assert.AreEqual("Accent Color", enAccent);

                notifiedProps.Clear();
                locService.ApplyCulture("zh-Hans");
                var zhHansFile = locService.Strings["UI.Menu.File"];
                var zhHansTheme = locService.Strings["UI.Settings.AppTheme"];
                var zhHansAccent = locService.Strings["UI.Settings.AccentColor"];
                CollectionAssert.Contains(notifiedProps, "Item[]");
                Assert.AreNotEqual(enFile, zhHansFile, "zh-Hans UI.Menu.File should be translated from English.");
                Assert.AreNotEqual(enTheme, zhHansTheme, "zh-Hans UI.Settings.AppTheme should be translated from English.");
                Assert.AreNotEqual(enAccent, zhHansAccent, "zh-Hans UI.Settings.AccentColor should be translated from English.");

                locService.ApplyCulture("zh-Hant");
                var zhHantTheme = locService.Strings["UI.Settings.AppTheme"];
                Assert.AreNotEqual(enTheme, zhHantTheme, "zh-Hant UI.Settings.AppTheme should be translated from English.");
            }
            finally
            {
                try { Klocman.Tools.ProcessTools.SetDefaultCulture(prevThreadUiCulture); } catch { }
                System.Threading.Thread.CurrentThread.CurrentCulture = prevThreadCulture;
                System.Threading.Thread.CurrentThread.CurrentUICulture = prevThreadUiCulture;
                CultureInfo.DefaultThreadCurrentCulture = prevDefaultCulture;
                CultureInfo.DefaultThreadCurrentUICulture = prevDefaultUiCulture;
                Localisable.Culture = prevCulture;
                UiStrings.Culture = prevUiCulture;
                UninstallTools.Properties.Localisation.Culture = prevUtCulture;
            }
        }

        [TestMethod]
        public void LocalizationService_AllNewUiKeys_ExistInEnglishZhHansAndZhHant()
        {
            var invariantSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, true);
            Assert.IsNotNull(invariantSet);

            var uiKeys = new System.Collections.Generic.List<string>();
            foreach (System.Collections.DictionaryEntry entry in invariantSet)
            {
                if (entry.Key is string key && key.StartsWith("UI.", StringComparison.Ordinal))
                    uiKeys.Add(key);
            }

            Assert.IsGreaterThanOrEqualTo(400, uiKeys.Count, "Expected comprehensive WinUI 3 UI.* resource key coverage.");

            var zhHans = CultureInfo.GetCultureInfo("zh-Hans");
            var zhHant = CultureInfo.GetCultureInfo("zh-Hant");
            var zhHansSet = UiStrings.ResourceManager.GetResourceSet(zhHans, true, false);
            var zhHantSet = UiStrings.ResourceManager.GetResourceSet(zhHant, true, false);
            Assert.IsNotNull(zhHansSet, "zh-Hans satellite resource set must load.");
            Assert.IsNotNull(zhHantSet, "zh-Hant satellite resource set must load.");

            foreach (var key in uiKeys)
            {
                var enVal = invariantSet.GetString(key);
                var scVal = zhHansSet.GetString(key);
                var tcVal = zhHantSet.GetString(key);

                Assert.IsFalse(string.IsNullOrWhiteSpace(enVal), $"Missing en-US value for '{key}'.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(scVal), $"Missing zh-Hans value for '{key}'.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(tcVal), $"Missing zh-Hant value for '{key}'.");
            }
        }

        [TestMethod]
        public void LocalizationService_GetComparisonMethodName_LocalizesAllMethodsInEnZhHansZhHant()
        {
            var settingsService = new PortableSettingsService(Path.Combine(_tempDir, "cmp-loc.settings"));
            var locService = new LocalizationService(settingsService);

            var en = CultureInfo.GetCultureInfo("en-US");
            var zhHans = CultureInfo.GetCultureInfo("zh-Hans");
            var zhHant = CultureInfo.GetCultureInfo("zh-Hant");

            foreach (var method in Enum.GetValues<UninstallTools.Lists.ComparisonMethod>())
            {
                var enText = locService.GetComparisonMethodName(method, en);
                var scText = locService.GetComparisonMethodName(method, zhHans);
                var tcText = locService.GetComparisonMethodName(method, zhHant);

                Assert.IsFalse(string.IsNullOrWhiteSpace(enText), $"Empty en-US text for {method}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(scText), $"Empty zh-Hans text for {method}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(tcText), $"Empty zh-Hant text for {method}");
                Assert.AreNotEqual(enText, scText, $"zh-Hans ComparisonMethod.{method} should be translated (got '{scText}').");
                Assert.AreNotEqual(enText, tcText, $"zh-Hant ComparisonMethod.{method} should be translated (got '{tcText}').");
            }
        }

        [TestMethod]
        public void LocalizationService_WizardAndLegendKeys_LocalizedAndLivePreviewRemoved()
        {
            var invariantSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, true);
            var zhHansSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo("zh-Hans"), true, false);
            Assert.IsNotNull(invariantSet);
            Assert.IsNotNull(zhHansSet);

            // Removed Live Accent Preview keys must stay absent
            Assert.IsNull(invariantSet.GetString("UI.Settings.LiveAccentPreview"));
            Assert.IsNull(invariantSet.GetString("UI.Settings.LiveAccentPreviewDesc"));

            var requiredKeys = new[]
            {
                "UI.Legend.SubtitleStandard",
                "UI.Legend.SubtitleColorblind",
                "UI.Wizard.StepBadgeFormat",
                "UI.Wizard.Step0Subtitle",
                "UI.Wizard.Step1Subtitle",
                "UI.Wizard.Step2Subtitle",
                "UI.Wizard.Step3Subtitle",
                "UI.Wizard.Step4Subtitle",
                "UI.Wizard.Simulating",
                "UI.Startup.StatusCountFormat"
            };

            foreach (var key in requiredKeys)
            {
                var en = invariantSet.GetString(key);
                var sc = zhHansSet.GetString(key);
                Assert.IsFalse(string.IsNullOrWhiteSpace(en), $"Missing en-US key '{key}'.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(sc), $"Missing zh-Hans key '{key}'.");
                Assert.AreNotEqual(en, sc, $"zh-Hans key '{key}' should differ from English.");
            }
        }

        [TestMethod]
        public void LanguageResources_AllResxConsolidatedUnderSourceLanguagesWithZeroStrays()
        {
            var sourceRoot = FindSourceRoot();
            var languagesRoot = Path.Combine(sourceRoot, "Languages");
            Assert.IsTrue(Directory.Exists(languagesRoot), $"Expected unified Languages directory at '{languagesRoot}'.");

            var allResx = Directory.EnumerateFiles(sourceRoot, "*.resx", SearchOption.AllDirectories)
                .Where(p =>
                {
                    var rel = Path.GetRelativePath(sourceRoot, p);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    return !segments.Any(s =>
                        string.Equals(s, "bin", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(s, "obj", StringComparison.OrdinalIgnoreCase));
                })
                .ToList();

            Assert.IsGreaterThanOrEqualTo(180, allResx.Count, "Expected consolidated .resx files across all 5 localized assemblies.");

            var strays = allResx
                .Where(p => !p.StartsWith(languagesRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                .Select(p => Path.GetRelativePath(sourceRoot, p))
                .ToList();

            Assert.IsEmpty(
                strays,
                $"Found stray .resx file(s) outside source\\Languages\\: {string.Join(", ", strays)}");

            var expectedFolders = new[]
            {
                "Application",
                "UninstallTools",
                "KlocTools",
                "UninstallerAutomatizer",
                "UniversalUninstaller"
            };

            foreach (var folder in expectedFolders)
            {
                var dir = Path.Combine(languagesRoot, folder);
                Assert.IsTrue(Directory.Exists(dir), $"Missing language resource folder: {dir}");
                var count = Directory.EnumerateFiles(dir, "*.resx", SearchOption.AllDirectories).Count();
                Assert.IsGreaterThanOrEqualTo(23, count, $"Expected at least 23 .resx files (default + 22 cultures) in '{dir}', found {count}.");
            }
        }

        [TestMethod]
        public void LanguageResources_All22SatelliteCulturesEmittedAcrossAllFiveLocalizedAssemblies()
        {
            var sourceRoot = FindSourceRoot();
            var repoRoot = Path.GetDirectoryName(sourceRoot)!;
            var configName = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                ? "Debug"
                : "Release";
            var outputDir = Path.Combine(repoRoot, "bin", configName, "x64");
            if (!Directory.Exists(outputDir))
                outputDir = Path.Combine(repoRoot, "bin", "Release", "x64");

            Assert.IsTrue(Directory.Exists(outputDir), $"Shared solution output directory not found at '{outputDir}'.");

            var languagesDir = Path.Combine(outputDir, "Languages");
            Assert.IsTrue(Directory.Exists(languagesDir), $"Relocated runtime Languages directory not found at '{languagesDir}'.");

            var cultures = LocalizationService.BundledCultureCodes
                .Where(c => !string.Equals(c, "en-US", StringComparison.OrdinalIgnoreCase))
                .ToList();

            Assert.HasCount(22, cultures);

            // Assert ZERO stray culture folders remain in the output root
            var strayRootCultures = cultures
                .Where(c => Directory.Exists(Path.Combine(outputDir, c)))
                .ToList();
            Assert.IsEmpty(
                strayRootCultures,
                $"Found stray root culture folder(s) in '{outputDir}' (must be under Languages\\): {string.Join(", ", strayRootCultures)}");

            var localizedAssemblies = new[]
            {
                "BulkCrapUninstaller.Application",
                "UninstallTools",
                "KlocTools",
                "UninstallerAutomatizer",
                "UniversalUninstaller"
            };

            var missing = new System.Collections.Generic.List<string>();
            foreach (var culture in cultures)
            {
                foreach (var asmName in localizedAssemblies)
                {
                    var satPath = Path.Combine(languagesDir, culture, $"{asmName}.resources.dll");
                    if (!File.Exists(satPath) || new FileInfo(satPath).Length == 0)
                        missing.Add($"Languages/{culture}/{asmName}.resources.dll");
                }
            }

            Assert.IsEmpty(
                missing,
                $"Missing or empty satellite resource DLL(s) in '{languagesDir}': {string.Join(", ", missing.Take(15))} (total {missing.Count}).");
        }

        [TestMethod]
        public void FirstStartViewModel_AllSixPagesAndWave4Keys_LocalizedInEnZhHansZhHant()
        {
            var prevCulture = Localisable.Culture;
            var prevUiCulture = UiStrings.Culture;
            var prevUtCulture = UninstallTools.Properties.Localisation.Culture;
            var prevThreadCulture = System.Threading.Thread.CurrentThread.CurrentCulture;
            var prevThreadUiCulture = System.Threading.Thread.CurrentThread.CurrentUICulture;
            var prevDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
            var prevDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

            try
            {
                var settingsSvc = new PortableSettingsService(Path.Combine(_tempDir, "firststart-loc.settings"));
                var locSvc = new LocalizationService(settingsSvc);
                var vm = new BulkCrapUninstaller.Application.ViewModels.FirstStartViewModel(settingsSvc, locSvc);

                var enTitles = new string[BulkCrapUninstaller.Application.ViewModels.FirstStartViewModel.TotalPages];
                var enSubtitles = new string[BulkCrapUninstaller.Application.ViewModels.FirstStartViewModel.TotalPages];

                locSvc.ApplyCulture("en-US");
                for (int page = 0; page < BulkCrapUninstaller.Application.ViewModels.FirstStartViewModel.TotalPages; page++)
                {
                    vm.CurrentPage = page;
                    Assert.IsFalse(string.IsNullOrWhiteSpace(vm.PageTitle), $"Empty en-US PageTitle on page {page}");
                    Assert.IsFalse(string.IsNullOrWhiteSpace(vm.PageSubtitle), $"Empty en-US PageSubtitle on page {page}");
                    Assert.IsFalse(string.IsNullOrWhiteSpace(vm.PageProgressText), $"Empty en-US PageProgressText on page {page}");
                    Assert.IsFalse(string.IsNullOrWhiteSpace(vm.NextOrFinishButtonText), $"Empty en-US NextOrFinishButtonText on page {page}");
                    enTitles[page] = vm.PageTitle;
                    enSubtitles[page] = vm.PageSubtitle;
                }

                foreach (var cultureCode in new[] { "zh-Hans", "zh-Hant" })
                {
                    locSvc.ApplyCulture(cultureCode);
                    for (int page = 0; page < BulkCrapUninstaller.Application.ViewModels.FirstStartViewModel.TotalPages; page++)
                    {
                        vm.CurrentPage = page;
                        Assert.IsFalse(string.IsNullOrWhiteSpace(vm.PageTitle), $"Empty {cultureCode} PageTitle on page {page}");
                        Assert.IsFalse(string.IsNullOrWhiteSpace(vm.PageSubtitle), $"Empty {cultureCode} PageSubtitle on page {page}");
                        Assert.AreNotEqual(enTitles[page], vm.PageTitle, $"{cultureCode} FirstStart page {page} title must be translated.");
                        Assert.AreNotEqual(enSubtitles[page], vm.PageSubtitle, $"{cultureCode} FirstStart page {page} subtitle must be translated.");
                    }
                }

                // Verify all Wave 4 UI keys exist and are translated in zh-Hans & zh-Hant
                var invariantSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, true)!;
                var zhHansSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo("zh-Hans"), true, false)!;
                var zhHantSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo("zh-Hant"), true, false)!;

                var wave4Keys = new[]
                {
                    "UI.FirstStart.PageProgressFormat",
                    "UI.FirstStart.Page0Title",
                    "UI.FirstStart.Page1Title",
                    "UI.FirstStart.Page2Title",
                    "UI.FirstStart.Page3Title",
                    "UI.FirstStart.Page4Title",
                    "UI.FirstStart.Page5Title",
                    "UI.Wizard.NoRelatedApps",
                    "UI.Wizard.NoRunningProcesses",
                    "UI.Startup.StatusEnabled",
                    "UI.Startup.StatusDisabled",
                    "UI.TableCorner.SelectAll",
                    "UI.TableCorner.DeselectAll",
                    "UI.TableCorner.Copy",
                    "UI.TableCorner.Paste",
                    "UI.TableCorner.CopyWithHeaders",
                    "UI.TableCorner.ClearSorting",
                    "UI.TableCorner.ClearFiltering",
                    "UI.TableCorner.UngroupAll",
                    "UI.TableCorner.ExportCsv",
                    "UI.TableCorner.ExportSelectedCsv",
                    // Wave 5 dialog, junk, properties, rating & filter localization keys
                    "UI.Dialog.Common.ErrorTitle",
                    "UI.Dialog.ScanLeftovers.Title",
                    "UI.Dialog.ScanLeftovers.Message",
                    "UI.Dialog.ScanLeftovers.ScanBtn",
                    "UI.Dialog.BackupLeftovers.Title",
                    "UI.Dialog.BackupLeftovers.Message",
                    "UI.Dialog.BackupLeftovers.BackupBtn",
                    "UI.Dialog.BackupLeftovers.DeleteDirectBtn",
                    "UI.Dialog.JunkBreakdown.Title",
                    "UI.Dialog.JunkBreakdown.TotalFormat",
                    "UI.Dialog.JunkBreakdown.RawScoreFormat",
                    "UI.Dialog.JunkBreakdown.Positives",
                    "UI.Dialog.JunkBreakdown.Negatives",
                    "UI.Dialog.ProtectedItems.Title",
                    "UI.Dialog.LowConfidence.Title",
                    "UI.Dialog.RetryQuiet.Title",
                    "UI.Dialog.DeleteRegKeys.Title",
                    "UI.Dialog.BackupFailed.Title",
                    "UI.Dialog.RestorePoint.Title",
                    "UI.Dialog.StopTask.Title",
                    "UI.Dialog.SelfUninstall.Title",
                    "UI.Dialog.OpenMultiple.OpenAllBtn",
                    "UI.Dialog.UpdateDownload.Title",
                    "UI.Dialog.WalkAway.Title",
                    "UI.Crash.Subtitle",
                    "UI.Crash.Copied",
                    "UI.Junk.HideLowConfidenceFormat",
                    "UI.Junk.Why",
                    "UI.Properties.Header",
                    "UI.Properties.ApplicationLabel",
                    "UI.Properties.SelectedCountFormat",
                    "UI.Prop.IsScriptTweak",
                    "UI.FilterName.IncludeAll",
                    "UI.FilterName.PublishedByMicrosoft",
                    "UI.FilterName.StoreApps",
                    "UI.FilterName.WindowsFeatures",
                    "UI.FilterName.OrphanedApps",
                    "UI.FilterName.ProtectedApps",
                    "UI.FilterName.SystemComponents",
                    "UI.FilterName.Updates",
                    "UI.FilterName.Tweaks"
                };

                foreach (var key in wave4Keys)
                {
                    var en = invariantSet.GetString(key);
                    var sc = zhHansSet.GetString(key);
                    var tc = zhHantSet.GetString(key);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(en), $"Missing en-US key '{key}'.");
                    Assert.IsFalse(string.IsNullOrWhiteSpace(sc), $"Missing zh-Hans key '{key}'.");
                    Assert.IsFalse(string.IsNullOrWhiteSpace(tc), $"Missing zh-Hant key '{key}'.");
                    Assert.AreNotEqual(en, sc, $"zh-Hans key '{key}' should differ from English.");
                    Assert.AreNotEqual(en, tc, $"zh-Hant key '{key}' should differ from English.");
                }
            }
            finally
            {
                try { Klocman.Tools.ProcessTools.SetDefaultCulture(prevThreadUiCulture); } catch { }
                System.Threading.Thread.CurrentThread.CurrentCulture = prevThreadCulture;
                System.Threading.Thread.CurrentThread.CurrentUICulture = prevThreadUiCulture;
                CultureInfo.DefaultThreadCurrentCulture = prevDefaultCulture;
                CultureInfo.DefaultThreadCurrentUICulture = prevDefaultUiCulture;
                Localisable.Culture = prevCulture;
                UiStrings.Culture = prevUiCulture;
                UninstallTools.Properties.Localisation.Culture = prevUtCulture;
            }
        }

        private static string FindSourceRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "source");
                if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "BulkCrapUninstaller.sln")))
                    return candidate;
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate 'source\\BulkCrapUninstaller.sln' walking up from " + AppContext.BaseDirectory);
        }

        [TestMethod]
        public async System.Threading.Tasks.Task Rebrand_FluentUninstallerV078_LinksUpdateCheckCrashReportAndZeroLegacyResxStrings()
        {
            // 1. Brand metadata & Version 0.7.8
            Assert.AreEqual("Fluent Uninstaller", (string)BulkCrapUninstaller.Application.Services.AppEnvironment.ProductName);
            Assert.AreEqual("FU", (string)BulkCrapUninstaller.Application.Services.AppEnvironment.ShortProductName);
            var appAsmVersion = typeof(BulkCrapUninstaller.Application.Services.AppEnvironment).Assembly.GetName().Version;
            Assert.AreEqual(new Version(0, 7, 8, 0), appAsmVersion);

            // 2. User independent GitHub repo links (zero Donate)
            var links = new[]
            {
                (AppLinks.GithubLink, "https://github.com/weskongxing/Bulk-Crap-Uninstaller"),
                (AppLinks.GithubReleasesLink, "https://github.com/weskongxing/Bulk-Crap-Uninstaller/releases"),
                (AppLinks.GithubLatestReleaseUrl, "https://github.com/weskongxing/Bulk-Crap-Uninstaller/releases/latest"),
                (AppLinks.GithubLatestReleaseApiUrl, "https://api.github.com/repos/weskongxing/Bulk-Crap-Uninstaller/releases/latest"),
                (AppLinks.GithubIssuesLink, "https://github.com/weskongxing/Bulk-Crap-Uninstaller/issues"),
                (AppLinks.NewIssueUrl, "https://github.com/weskongxing/Bulk-Crap-Uninstaller/issues/new")
            };
            foreach (var (actual, expected) in links)
                Assert.AreEqual(expected, actual);

            // 3. CrashReportFormatter outputs Fluent Uninstaller branding
            var formattedCrash = BulkCrapUninstaller.Application.Services.CrashReportFormatter.Format(new InvalidOperationException("Boom"));
            Assert.StartsWith("Fluent Uninstaller v", formattedCrash);
            Assert.Contains("InvalidOperationException: Boom", formattedCrash);

            // 4. UpdateCheckService parses GitHub Releases API JSON and compares semver against 0.7.8
            using var mockHandler = new MockJsonHttpHandler(
                """{"tag_name":"v0.8.0","html_url":"https://github.com/weskongxing/Bulk-Crap-Uninstaller/releases/tag/v0.8.0"}""");
            var updateSvc = new BulkCrapUninstaller.Application.Services.UpdateCheckService(mockHandler);
            var updateResult = await updateSvc.CheckForUpdatesAsync(new Version(0, 7, 8, 0));
            Assert.IsTrue(updateResult.Succeeded);
            Assert.IsTrue(updateResult.IsUpdateAvailable);
            Assert.AreEqual(new Version(0, 8, 0), updateResult.LatestVersion);
            Assert.AreEqual("https://github.com/weskongxing/Bulk-Crap-Uninstaller/releases/tag/v0.8.0", updateResult.ReleaseUrl);

            var upToDateResult = await updateSvc.CheckForUpdatesAsync(new Version(0, 8, 0, 0));
            Assert.IsTrue(upToDateResult.Succeeded);
            Assert.IsFalse(upToDateResult.IsUpdateAvailable);

            // 5. UiStrings must contain ZERO legacy "Bulk Crap Uninstaller" strings, ZERO Rating keys, ZERO Donate keys
            var invariantSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, true)!;
            var zhHansSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo("zh-Hans"), true, false)!;
            var zhHantSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo("zh-Hant"), true, false)!;

            foreach (var (name, set) in new[] { ("en", invariantSet), ("zh-Hans", zhHansSet), ("zh-Hant", zhHantSet) })
            {
                Assert.IsNull(set.GetString("UI.Column.Rating"), $"UI.Column.Rating must be removed in {name}");
                Assert.IsNull(set.GetString("UI.Menu.Help.Donate"), $"UI.Menu.Help.Donate must be removed in {name}");
                Assert.IsNull(set.GetString("UI.Dialog.RatingsDisabled.Title"), $"UI.Dialog.RatingsDisabled.Title must be removed in {name}");

                foreach (System.Collections.DictionaryEntry entry in set)
                {
                    var key = entry.Key as string ?? string.Empty;
                    var val = entry.Value as string ?? string.Empty;
                    Assert.IsFalse(val.Contains("Bulk Crap Uninstaller", StringComparison.OrdinalIgnoreCase), $"Legacy brand found in {name} key '{key}': {val}");
                    Assert.IsFalse(key.StartsWith("UI.Rating.", StringComparison.Ordinal), $"Legacy rating key '{key}' still in {name}");
                }
            }
        }

        private sealed class MockJsonHttpHandler : System.Net.Http.HttpMessageHandler
        {
            private readonly string _json;
            public MockJsonHttpHandler(string json) => _json = json;

            protected override System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> SendAsync(
                System.Net.Http.HttpRequestMessage request,
                System.Threading.CancellationToken cancellationToken)
            {
                var resp = new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new System.Net.Http.StringContent(_json, System.Text.Encoding.UTF8, "application/json")
                };
                resp.RequestMessage = request;
                return System.Threading.Tasks.Task.FromResult(resp);
            }
        }

        [TestMethod]
        public void UiStrings_All22NonEnglishCultures_HaveCompleteUiKeysAndLiveSwitchingWorks()
        {
            var prevCulture = Localisable.Culture;
            var prevUiCulture = UiStrings.Culture;
            var prevUtCulture = UninstallTools.Properties.Localisation.Culture;
            var prevThreadCulture = System.Threading.Thread.CurrentThread.CurrentCulture;
            var prevThreadUiCulture = System.Threading.Thread.CurrentThread.CurrentUICulture;
            var prevDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
            var prevDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

            try
            {
                var invariantSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, true)!;
                var uiKeys = new System.Collections.Generic.List<string>();
                foreach (System.Collections.DictionaryEntry entry in invariantSet)
                {
                    if (entry.Key is string key && key.StartsWith("UI.", StringComparison.Ordinal))
                        uiKeys.Add(key);
                }
                Assert.IsGreaterThanOrEqualTo(600, uiKeys.Count, $"Expected 600+ UI.* keys in neutral UiStrings, found {uiKeys.Count}.");

                var nonEnglishCultures = LocalizationService.BundledCultureCodes
                    .Where(c => !string.Equals(c, "en-US", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Assert.HasCount(22, nonEnglishCultures);

                foreach (var code in nonEnglishCultures)
                {
                    var set = UiStrings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo(code), true, false);
                    Assert.IsNotNull(set, $"Satellite ResourceSet for '{code}' failed to load (check Languages\\{code}\\ resolution).");

                    var missingKeys = new System.Collections.Generic.List<string>();
                    foreach (var key in uiKeys)
                    {
                        var val = set.GetString(key);
                        if (string.IsNullOrWhiteSpace(val))
                            missingKeys.Add(key);
                        else
                            Assert.IsFalse(val.Contains("Bulk Crap Uninstaller", StringComparison.OrdinalIgnoreCase), $"Legacy brand found in '{code}' key '{key}': {val}");
                    }

                    Assert.IsEmpty(
                        missingKeys,
                        $"Culture '{code}' is missing {missingKeys.Count} UI.* key(s), e.g.: {string.Join(", ", missingKeys.Take(10))}");
                }

                // Live switching across en-US, ja, de, fr, zh-Hans must produce distinct non-English translations
                var settingsSvc = new PortableSettingsService(Path.Combine(_tempDir, "multi-lang.settings"));
                var locSvc = new LocalizationService(settingsSvc);

                locSvc.ApplyCulture("en-US");
                var enFile = locSvc.Strings["UI.Menu.File"];
                var enSettings = locSvc.Strings["UI.Settings.AppTheme"];

                foreach (var code in new[] { "ja", "de", "fr", "zh-Hans", "zh-Hant" })
                {
                    locSvc.ApplyCulture(code);
                    Assert.AreNotEqual(enFile, locSvc.Strings["UI.Menu.File"], $"UI.Menu.File was not translated for '{code}'.");
                    Assert.AreNotEqual(enSettings, locSvc.Strings["UI.Settings.AppTheme"], $"UI.Settings.AppTheme was not translated for '{code}'.");
                }
            }
            finally
            {
                try { Klocman.Tools.ProcessTools.SetDefaultCulture(prevThreadUiCulture); } catch { }
                System.Threading.Thread.CurrentThread.CurrentCulture = prevThreadCulture;
                System.Threading.Thread.CurrentThread.CurrentUICulture = prevThreadUiCulture;
                CultureInfo.DefaultThreadCurrentCulture = prevDefaultCulture;
                CultureInfo.DefaultThreadCurrentUICulture = prevDefaultUiCulture;
                Localisable.Culture = prevCulture;
                UiStrings.Culture = prevUiCulture;
                UninstallTools.Properties.Localisation.Culture = prevUtCulture;
            }
        }

        [TestMethod]
        public void SatelliteAssemblyResolver_ResolvesFromLanguagesFolderAndMapsChineseAliases()
        {
            var zhCnCandidates = Klocman.Tools.SatelliteAssemblyResolver.GetCultureFallbackCandidates("zh-CN").ToList();
            CollectionAssert.Contains(zhCnCandidates, "zh-Hans");

            var zhTwCandidates = Klocman.Tools.SatelliteAssemblyResolver.GetCultureFallbackCandidates("zh-TW").ToList();
            CollectionAssert.Contains(zhTwCandidates, "zh-Hant");

            var jaPath = Klocman.Tools.SatelliteAssemblyResolver.ResolveSatellitePath(
                "BulkCrapUninstaller.Application.resources",
                "ja");
            Assert.IsNotNull(jaPath, "Expected SatelliteAssemblyResolver to locate Japanese satellite assembly.");
            Assert.IsTrue(File.Exists(jaPath), $"Resolved path does not exist: {jaPath}");
            Assert.Contains($"{Path.DirectorySeparatorChar}Languages{Path.DirectorySeparatorChar}", jaPath, StringComparison.OrdinalIgnoreCase);
        }

        [TestMethod]
        public void FluentIconAssets_ExistAndAllHelperAndInstallerIconsMatchMasterLogo()
        {
            var sourceRoot = FindSourceRoot();
            var repoRoot = Path.GetDirectoryName(sourceRoot)!;

            var masterIco = Path.Combine(sourceRoot, "BulkCrapUninstaller.Application", "Assets", "logo.ico");
            var appPng = Path.Combine(sourceRoot, "BulkCrapUninstaller.Application", "Assets", "AppIcon.png");
            var bigBmp = Path.Combine(repoRoot, "installer", "assets", "bigImage.bmp");
            var smallBmp = Path.Combine(repoRoot, "installer", "assets", "smallImage.bmp");

            var mirroredIcons = new[]
            {
                Path.Combine(repoRoot, "installer", "assets", "logo.ico"),
                Path.Combine(sourceRoot, "UniversalUninstaller", "UniversalUninstaller.ico"),
                Path.Combine(sourceRoot, "UninstallerAutomatizer", "icon.ico"),
                Path.Combine(sourceRoot, "StoreAppHelper", "icon.ico"),
                Path.Combine(sourceRoot, "WinUpdateHelper", "icon.ico"),
                Path.Combine(sourceRoot, "SteamHelper", "steam.ico")
            };

            foreach (var p in new[] { masterIco, appPng, bigBmp, smallBmp }.Concat(mirroredIcons))
            {
                Assert.IsTrue(File.Exists(p), $"Expected icon/branding asset at '{p}'.");
                Assert.IsGreaterThan(1000L, new FileInfo(p).Length, $"Icon/branding asset looks unexpectedly small: '{p}'.");
            }

            var masterBytes = File.ReadAllBytes(masterIco);
            foreach (var mirror in mirroredIcons)
            {
                CollectionAssert.AreEqual(
                    masterBytes,
                    File.ReadAllBytes(mirror),
                    $"Icon '{Path.GetRelativePath(repoRoot, mirror)}' must match master Fluent icon 'Assets\\logo.ico' byte-for-byte.");
            }

            Assert.IsFalse(File.Exists(Path.Combine(repoRoot, "doc", "Preview.png")), "Legacy WinForms BCU screenshot doc\\Preview.png must stay removed.");
        }

        [TestMethod]
        public void FirstStartViewModel_ApplySelectedLanguage_SwitchesLiveAndPersistsAcrossReload()
        {
            var prevCulture = Localisable.Culture;
            var prevUiCulture = UiStrings.Culture;
            var prevUtCulture = UninstallTools.Properties.Localisation.Culture;
            var prevThreadCulture = System.Threading.Thread.CurrentThread.CurrentCulture;
            var prevThreadUiCulture = System.Threading.Thread.CurrentThread.CurrentUICulture;
            var prevDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
            var prevDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

            try
            {
                var settingsPath = Path.Combine(_tempDir, "firststart-lang.settings");
                var settingsSvc = new PortableSettingsService(settingsPath, new Version(0, 6, 0, 0));
                settingsSvc.Settings.Language = "zh-Hans";
                var locSvc = new LocalizationService(settingsSvc);
                locSvc.ApplyCulture("zh-Hans");

                var cultureChangedCount = 0;
                locSvc.CultureChanged += (_, _) => cultureChangedCount++;

                using (var vm = new BulkCrapUninstaller.Application.ViewModels.FirstStartViewModel(settingsSvc, locSvc))
                {
                    var zhTitle = vm.PageTitle;

                    // Switch live to English
                    vm.ApplySelectedLanguage("en-US");
                    Assert.AreEqual("en-US", settingsSvc.Settings.Language);
                    Assert.AreNotEqual(zhTitle, vm.PageTitle);
                    Assert.Contains("Welcome", vm.PageTitle);

                    // Switch live to Japanese and verify persistence
                    vm.ApplySelectedLanguage("ja");
                    Assert.AreEqual("ja", settingsSvc.Settings.Language);
                    Assert.AreEqual("ja", locSvc.CurrentCulture.Name);
                    Assert.AreNotEqual("Welcome to Fluent Uninstaller", vm.PageTitle);
                    Assert.IsGreaterThanOrEqualTo(2, cultureChangedCount);

                    vm.Finish();
                }

                // Reload settings from disk to confirm Japanese persisted cleanly
                var reloaded = new PortableSettingsService(settingsPath, new Version(0, 6, 0, 0));
                reloaded.Load();
                Assert.AreEqual("ja", reloaded.Settings.Language);
                Assert.IsFalse(reloaded.Settings.MiscFirstRun);
            }
            finally
            {
                try { Klocman.Tools.ProcessTools.SetDefaultCulture(prevThreadUiCulture); } catch { }
                System.Threading.Thread.CurrentThread.CurrentCulture = prevThreadCulture;
                System.Threading.Thread.CurrentThread.CurrentUICulture = prevThreadUiCulture;
                CultureInfo.DefaultThreadCurrentCulture = prevDefaultCulture;
                CultureInfo.DefaultThreadCurrentUICulture = prevDefaultUiCulture;
                Localisable.Culture = prevCulture;
                UiStrings.Culture = prevUiCulture;
                UninstallTools.Properties.Localisation.Culture = prevUtCulture;
            }
        }

        [TestMethod]
        public void WindowMaterialLabels_All23Cultures_SimplifiedWithZeroParentheses()
        {
            var invariantSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, true)!;
            var sets = new System.Collections.Generic.List<(string Code, System.Resources.ResourceSet Set)>
            {
                ("en-US", invariantSet)
            };

            foreach (var code in LocalizationService.BundledCultureCodes
                .Where(c => !string.Equals(c, "en-US", StringComparison.OrdinalIgnoreCase)))
            {
                var set = UiStrings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo(code), true, false);
                Assert.IsNotNull(set, $"Failed to load UiStrings resource set for '{code}'.");
                sets.Add((code, set));
            }

            Assert.HasCount(23, sets);

            foreach (var (code, set) in sets)
            {
                var mica = set.GetString("UI.Settings.Mica");
                var micaAlt = set.GetString("UI.Settings.MicaAlt");
                var acrylic = set.GetString("UI.Settings.Acrylic");
                var thinAcrylic = set.GetString("UI.Settings.ThinAcrylic");

                Assert.AreEqual("Mica", mica, $"Culture '{code}' UI.Settings.Mica must be exact 'Mica'.");
                Assert.AreEqual("Mica Alt", micaAlt, $"Culture '{code}' UI.Settings.MicaAlt must be exact 'Mica Alt'.");

                Assert.IsFalse(string.IsNullOrWhiteSpace(acrylic), $"Culture '{code}' UI.Settings.Acrylic is empty.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(thinAcrylic), $"Culture '{code}' UI.Settings.ThinAcrylic is empty.");

                foreach (var (key, val) in new[] { ("UI.Settings.Acrylic", acrylic!), ("UI.Settings.ThinAcrylic", thinAcrylic!) })
                {
                    Assert.IsFalse(val.Contains('(') || val.Contains(')') || val.Contains('（') || val.Contains('）'),
                        $"Culture '{code}' {key} must not contain parenthetical descriptions, got '{val}'.");
                }
            }
        }

        [TestMethod]
        public void Wave10_CleanNativeLanguageNamesAndBingAndRunningProcKeysInAll23Cultures()
        {
            var settingsSvc = new PortableSettingsService(Path.Combine(_tempDir, "lang-names.settings"));
            var locSvc = new LocalizationService(settingsSvc);
            var options = locSvc.AvailableLanguageOptions.ToDictionary(o => o.Code, o => o.Label, StringComparer.OrdinalIgnoreCase);

            // Single-region/script languages must have clean native names with ZERO redundant translated parentheses
            foreach (var code in new[] { "ja", "de", "fr", "ru", "ko", "ar", "es", "it" })
            {
                Assert.IsTrue(options.TryGetValue(code, out var label), $"Missing language option '{code}'.");
                Assert.IsFalse(label.Contains('(') || label.Contains('（'), $"Language '{code}' label must not have redundant translated parentheses: '{label}'.");
            }

            // Distinguishing region/script qualifiers remain clear
            Assert.AreEqual("Português (Portugal)", options["pt"]);
            Assert.Contains("Brasil", options["pt-BR"]);

            // All 23 cultures must have Bing + RunningProcessesDialog keys
            var requiredWave10Keys = new[]
            {
                "UI.Menu.Search.Bing",
                "UI.RunningProc.Kill",
                "UI.RunningProc.Close",
                "UI.RunningProc.StatusOk",
                "UI.RunningProc.Message"
            };

            var invariantSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, true)!;
            foreach (var key in requiredWave10Keys)
                Assert.IsFalse(string.IsNullOrWhiteSpace(invariantSet.GetString(key)), $"Missing neutral key '{key}'.");

            foreach (var code in LocalizationService.BundledCultureCodes
                .Where(c => !string.Equals(c, "en-US", StringComparison.OrdinalIgnoreCase)))
            {
                var set = UiStrings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo(code), true, false);
                Assert.IsNotNull(set, $"Failed to load UiStrings for '{code}'.");
                foreach (var key in requiredWave10Keys)
                {
                    var val = set.GetString(key);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(val), $"Culture '{code}' missing Wave 10 key '{key}'.");
                }
            }

            // Explicit zh-Hans localized check for RunningProcessesDialog (not English fallback)
            var zhHans = UiStrings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo("zh-Hans"), true, false)!;
            Assert.AreNotEqual("Kill", zhHans.GetString("UI.RunningProc.Kill"));
            Assert.AreNotEqual("Close", zhHans.GetString("UI.RunningProc.Close"));
            Assert.AreNotEqual("OK", zhHans.GetString("UI.RunningProc.StatusOk"));
            Assert.AreNotEqual(invariantSet.GetString("UI.RunningProc.Message"), zhHans.GetString("UI.RunningProc.Message"));
        }

        [TestMethod]
        public void Wave13_RunningProcAndProgressKeysLocalizedAcrossAll23Cultures()
        {
            var requiredWave13Keys = new[]
            {
                "UI.RunningProc.HeaderTitle",
                "UI.RunningProc.CloseAll",
                "UI.RunningProc.KillAll",
                "UI.RunningProc.Refresh",
                "UI.RunningProc.Title",
                "UI.RunningProc.Continue",
                "UI.RunningProc.Cancel",
                "UI.RunningProc.Close",
                "UI.RunningProc.Kill",
                "UI.RunningProc.StatusOk",
                "UI.RunningProc.Message",
                "UI.Progress.Abort",
                "UI.Progress.Pause",
                "UI.Progress.Paused",
                "UI.Progress.Resume",
                "UI.Progress.Running"
            };

            var invariantSet = UiStrings.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, true)!;
            foreach (var key in requiredWave13Keys)
                Assert.IsFalse(string.IsNullOrWhiteSpace(invariantSet.GetString(key)), $"Missing neutral Wave 13 key '{key}'.");

            foreach (var code in LocalizationService.BundledCultureCodes
                .Where(c => !string.Equals(c, "en-US", StringComparison.OrdinalIgnoreCase)))
            {
                var set = UiStrings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo(code), true, false);
                Assert.IsNotNull(set, $"Failed to load UiStrings for '{code}'.");
                foreach (var key in requiredWave13Keys)
                {
                    var val = set.GetString(key);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(val), $"Culture '{code}' missing Wave 13 key '{key}'.");
                }
            }

            // Explicit zh-Hans check: every Wave 13 key must be localized (none equal to English neutral value)
            var zhHans = UiStrings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo("zh-Hans"), true, false)!;
            foreach (var key in requiredWave13Keys)
            {
                var enVal = invariantSet.GetString(key);
                var zhVal = zhHans.GetString(key);
                Assert.AreNotEqual(enVal, zhVal, $"zh-Hans key '{key}' must be translated, not English '{enVal}'.");
            }

            Assert.AreEqual("关闭", zhHans.GetString("UI.RunningProc.Close"));
            Assert.AreEqual("结束", zhHans.GetString("UI.RunningProc.Kill"));
            Assert.AreEqual("全部温和关闭", zhHans.GetString("UI.RunningProc.CloseAll"));
        }
    }
}
