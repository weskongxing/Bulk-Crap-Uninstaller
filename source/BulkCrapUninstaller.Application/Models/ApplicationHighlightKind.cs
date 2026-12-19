using BulkCrapUninstaller.Application.Configuration;

namespace BulkCrapUninstaller.Application.Models
{
    public enum ApplicationHighlightKind
    {
        None = 0,
        Verified,
        Unverified,
        Invalid,
        Unregistered,
        WindowsFeature,
        WindowsStoreApp
    }

    public sealed record ApplicationHighlightPalette(
        RgbColor Verified,
        RgbColor Unverified,
        RgbColor Invalid,
        RgbColor Unregistered,
        RgbColor WindowsFeature,
        RgbColor WindowsStoreApp)
    {
        public static readonly ApplicationHighlightPalette Normal = new(
            Verified: new RgbColor(0xCC, 0xFF, 0xCC),
            Unverified: new RgbColor(0xBB, 0xDD, 0xFF),
            Invalid: new RgbColor(0xE0, 0xE0, 0xE0),
            Unregistered: new RgbColor(0xFF, 0xDB, 0xCD),
            WindowsFeature: new RgbColor(0xE7, 0xCF, 0xFF),
            WindowsStoreApp: new RgbColor(0xA3, 0xFF, 0xFF));

        public static readonly ApplicationHighlightPalette ColorBlind = new(
            Verified: new RgbColor(0xF6, 0x38, 0x2D),
            Unverified: new RgbColor(0xFC, 0x8D, 0x59),
            Invalid: new RgbColor(0x51, 0x89, 0xD3),
            Unregistered: new RgbColor(0x91, 0xBF, 0xDB),
            WindowsFeature: new RgbColor(0xFE, 0xE0, 0x90),
            WindowsStoreApp: new RgbColor(0xC9, 0xDA, 0xDE));

        public RgbColor? GetColor(ApplicationHighlightKind kind) => kind switch
        {
            ApplicationHighlightKind.Verified => Verified,
            ApplicationHighlightKind.Unverified => Unverified,
            ApplicationHighlightKind.Invalid => Invalid,
            ApplicationHighlightKind.Unregistered => Unregistered,
            ApplicationHighlightKind.WindowsFeature => WindowsFeature,
            ApplicationHighlightKind.WindowsStoreApp => WindowsStoreApp,
            _ => null
        };
    }

    public enum ApplicationColumnId
    {
        DisplayName = 0,
        Publisher,
        Certificate,
        DisplayVersion,
        InstallDate,
        Size,
        Startup,
        Is64,
        UninstallString,
        About,
        InstallSource,
        InstallLocation,
        UninstallerKind,
        SystemComponent,
        Integrity,
        Protected,
        RegistryKeyName,
        Guid,
        QuietUninstallString,
        CustomNote
    }

    public enum FilterPreset
    {
        BasicApplications,
        AdvancedApplications,
        SystemComponents,
        Everything,
        AutomaticallyStarted,
        WebBrowsers,
        Tweaks,
        Unregistered,
        Updates,
        Invalid,
        WindowsFeatures,
        StoreApps
    }
}
