using System;
using BulkCrapUninstaller.Application.Configuration;

namespace BulkCrapUninstaller.Application.Abstractions
{
    public interface IAppearanceService
    {
        AppThemeMode CurrentThemeMode { get; }
        AccentColorMode CurrentAccentColorMode { get; }
        string CurrentCustomAccentHex { get; }
        WindowBackdropMaterial CurrentBackdropMaterial { get; }

        void ApplyAll(AppThemeMode themeMode, AccentColorMode accentMode, string customAccentHex, WindowBackdropMaterial backdropMaterial);
        void ApplyTheme(AppThemeMode themeMode);
        void ApplyAccent(AccentColorMode accentMode, string customAccentHex);
        void ApplyBackdrop(WindowBackdropMaterial backdropMaterial);

        string GetEffectiveAccentHex();
        string GetSystemAccentHex();
        bool IsBackdropSupported(WindowBackdropMaterial material);

        event EventHandler? SystemAccentChanged;
        event EventHandler? AppearanceChanged;
    }
}
