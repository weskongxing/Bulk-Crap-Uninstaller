using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Klocman;

namespace BulkCrapUninstaller.Application.Configuration
{
    /// <summary>
    /// Strongly-typed observable application settings containing all 72 original business preferences,
    /// platform-neutral window geometry &amp; column layout, and Fluent Design appearance preferences.
    /// </summary>
    public partial class AppSettings : ObservableObject
    {
        public const string DefaultExternalPostCommands =
            "../BleachBit/bleachbit_console.exe --clean system.tmp system.logs system.memory_dump system.muicache system.prefetch system.recycle_bin";

        public static readonly TimeSpan CacheUpdateRate = TimeSpan.FromDays(10);

        // --- List & UI Layout (original preferences) ---
        [ObservableProperty] private bool _uninstallerListUseCheckboxes;
        [ObservableProperty] private bool _uninstallerListUseGroups = true;
        [ObservableProperty] private bool _uninstallerListShowLegend = true;
        [ObservableProperty] private int _uninstallerListSortColumn;
        [ObservableProperty] private ListSortDirectionMode _uninstallerListSortDirection = ListSortDirectionMode.Ascending;
        [ObservableProperty] private string _columnLayoutJson = string.Empty;
        [ObservableProperty] private UninstallerListDoubleClickAction _uninstallerListDoubleClickAction = UninstallerListDoubleClickAction.OpenProperties;

        [ObservableProperty] private bool _toolbarsShowToolbar = true;
        [ObservableProperty] private bool _toolbarsShowSettings = true;
        [ObservableProperty] private bool _toolbarsShowStatusbar = true;
        [ObservableProperty] private bool _showTreeMap = true;
        [ObservableProperty] private bool _windowUseSystemTheme;
        [ObservableProperty] private bool _windowDpiAware = true;

        // --- Platform-neutral Window Geometry (replaces Point/Size/WindowState) ---
        [ObservableProperty] private int _windowX;
        [ObservableProperty] private int _windowY;
        [ObservableProperty] private int _windowWidth = 1280;
        [ObservableProperty] private int _windowHeight = 820;
        [ObservableProperty] private bool _windowIsMaximized;

        // --- Fluent Design Appearance Settings ---
        [ObservableProperty] private AppThemeMode _appThemeMode = AppThemeMode.System;
        [ObservableProperty] private AccentColorMode _accentColorMode = AccentColorMode.System;
        [ObservableProperty] private string _customAccentColorHex = AccentColorPaletteGenerator.DefaultAccentHex;
        [ObservableProperty] private WindowBackdropMaterial _windowBackdropMaterial = WindowBackdropMaterial.MicaAlt;

        // --- Filtering Toggles ---
        [ObservableProperty] private bool _filterHideMicrosoft;
        [ObservableProperty] private bool _filterShowSystemComponents;
        [ObservableProperty] private bool _filterShowProtected;
        [ObservableProperty] private bool _filterShowUpdates;
        [ObservableProperty] private bool _filterShowStoreApps = true;
        [ObservableProperty] private bool _filterShowWinFeatures;
        [ObservableProperty] private bool _filterShowTweaks = true;

        // --- Advanced Detection & Highlighting ---
        [ObservableProperty] private bool _advancedDisableProtection;
        [ObservableProperty] private bool _advancedIntelligentUninstallerSorting = true;
        [ObservableProperty] private bool _advancedSimulate;
        [ObservableProperty] private bool _advancedTestCertificates = true;
        [ObservableProperty] private bool _advancedTestInvalid = true;
        [ObservableProperty] private bool _advancedDisplayOrphans = true;
        [ObservableProperty] private bool _advancedHighlightSpecial = true;

        // --- Prompts, Restore Points, Junk & Backups ---
        [ObservableProperty] private YesNoAsk _messagesRestorePoints = YesNoAsk.Ask;
        [ObservableProperty] private YesNoAsk _messagesRemoveJunk = YesNoAsk.Ask;
        [ObservableProperty] private YesNoAsk _backupLeftovers = YesNoAsk.Ask;
        [ObservableProperty] private string _backupLeftoversDirectory = string.Empty;
        [ObservableProperty] private bool _messagesAskRemoveLoudItems = true;
        [ObservableProperty] private bool _messagesShowAllBadJunk;

        // --- Uninstall Execution & Concurrency ---
        [ObservableProperty] private bool _uninstallPreventShutdown = true;
        [ObservableProperty] private bool _uninstallConcurrency = true;
        [ObservableProperty] private int _uninstallConcurrentMaxCount = 2;
        [ObservableProperty] private bool _uninstallConcurrentOneLoud = true;
        [ObservableProperty] private bool _uninstallConcurrentDisableManualCollisionProtection;

        [ObservableProperty] private bool _quietRetryFailedOnce = true;
        [ObservableProperty] private bool _quietAutoKillStuck = true;
        [ObservableProperty] private bool _quietAutomatization = true;
        [ObservableProperty] private bool _quietAutomatizationKillStuck = true;
        [ObservableProperty] private bool _quietUseDaemon = true;

        // --- External Pre/Post Commands ---
        [ObservableProperty] private bool _externalEnable;
        [ObservableProperty] private string _externalPreCommands = string.Empty;
        [ObservableProperty] private string _externalPostCommands = DefaultExternalPostCommands;

        // --- Scan Sources & Custom Directories ---
        [ObservableProperty] private bool _scanWinUpdates;
        [ObservableProperty] private bool _scanWinFeatures;
        [ObservableProperty] private bool _scanSteam = true;
        [ObservableProperty] private bool _scanStoreApps = true;
        [ObservableProperty] private bool _scanDrives = true;
        [ObservableProperty] private bool _scanRegistry = true;
        [ObservableProperty] private bool _scanPreDefined = true;
        [ObservableProperty] private bool _scanChocolatey = true;
        [ObservableProperty] private bool _scanOculus = true;
        [ObservableProperty] private bool _scanScoop = true;

        [ObservableProperty] private bool _foldersAutoDetect = true;
        [ObservableProperty] private bool _foldersScanRemovable;
        [ObservableProperty] private string _foldersCustomProgramDirs = string.Empty;

        // --- Caches ---
        [ObservableProperty] private bool _cacheCertificates = true;
        [ObservableProperty] private bool _cacheAppInfo = true;

        // --- Misc, Localization, Privacy/Opt-in ---
        [ObservableProperty] private bool _miscFirstRun = true;
        [ObservableProperty] private string _miscVersion = string.Empty;
        [ObservableProperty] private bool _debug;
        [ObservableProperty] private bool _miscCheckForUpdates;
        [ObservableProperty] private bool _miscFeedbackNagShown;
        [ObservableProperty] private bool _miscFeedbackNagNeverShow;
        [ObservableProperty] private bool _miscSendStatistics;
        [ObservableProperty] private string _language = string.Empty;
        [ObservableProperty] private ulong _miscUserId;
        [ObservableProperty] private bool _miscAutoLoadDefaultList = true;
        [ObservableProperty] private bool _miscColorblind;

        public void ResetToDefaults()
        {
            var defaults = new AppSettings();
            CopyFrom(defaults);
        }

        public void CopyFrom(AppSettings source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));

            foreach (var prop in typeof(AppSettings).GetProperties())
            {
                if (prop.CanRead && prop.CanWrite)
                {
                    prop.SetValue(this, prop.GetValue(source));
                }
            }
        }
    }
}
