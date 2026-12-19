using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace BulkCrapUninstaller.WinUI.Backdrops;

/// <summary>
/// Custom SystemBackdrop supporting both DesktopAcrylicKind.Base (Acrylic) and DesktopAcrylicKind.Thin (Thin Acrylic)
/// with live hot-switching and safe theme synchronization (no ArgumentException on theme changes).
/// </summary>
public sealed class ConfigurableAcrylicBackdrop : SystemBackdrop
{
    private readonly DesktopAcrylicKind _kind;
    private readonly Dictionary<ICompositionSupportsSystemBackdrop, (DesktopAcrylicController Controller, SystemBackdropConfiguration Config)> _targets = new();

    public ConfigurableAcrylicBackdrop(DesktopAcrylicKind kind)
    {
        _kind = kind;
    }

    public DesktopAcrylicKind Kind => _kind;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);

        if (!DesktopAcrylicController.IsSupported())
            return;

        if (_targets.TryGetValue(connectedTarget, out var existing))
        {
            DetachController(connectedTarget, existing.Controller);
            _targets.Remove(connectedTarget);
        }

        var controller = new DesktopAcrylicController
        {
            Kind = _kind
        };

        var config = GetDefaultSystemBackdropConfiguration(connectedTarget, xamlRoot);
        UpdateConfigThemeFromXamlRoot(config, xamlRoot);
        controller.SetSystemBackdropConfiguration(config);
        controller.AddSystemBackdropTarget(connectedTarget);
        _targets[connectedTarget] = (controller, config);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        if (_targets.TryGetValue(disconnectedTarget, out var entry))
        {
            _targets.Remove(disconnectedTarget);
            DetachController(disconnectedTarget, entry.Controller);
        }

        try
        {
            base.OnTargetDisconnected(disconnectedTarget);
        }
        catch
        {
            // Ignore shutdown races.
        }
    }

    protected override void OnDefaultSystemBackdropConfigurationChanged(
        ICompositionSupportsSystemBackdrop target,
        XamlRoot xamlRoot)
    {
        if (target == null)
            return;

        try
        {
            // Base updates the existing SystemBackdropConfiguration in-place; do NOT re-call
            // GetDefaultSystemBackdropConfiguration(target, xamlRoot) which throws ArgumentException("target")
            // on theme transitions for some targets.
            base.OnDefaultSystemBackdropConfigurationChanged(target, xamlRoot);
        }
        catch
        {
            // Safely handle target theme update below.
        }

        if (_targets.TryGetValue(target, out var entry))
        {
            try
            {
                UpdateConfigThemeFromXamlRoot(entry.Config, xamlRoot);
                entry.Controller.SetSystemBackdropConfiguration(entry.Config);
            }
            catch
            {
                // Ignore if target is disconnecting.
            }
        }
    }

    private static void UpdateConfigThemeFromXamlRoot(SystemBackdropConfiguration config, XamlRoot? xamlRoot)
    {
        if (xamlRoot?.Content is FrameworkElement fe)
        {
            config.Theme = fe.ActualTheme switch
            {
                ElementTheme.Dark => SystemBackdropTheme.Dark,
                ElementTheme.Light => SystemBackdropTheme.Light,
                _ => SystemBackdropTheme.Default
            };
        }
    }

    private static void DetachController(ICompositionSupportsSystemBackdrop target, DesktopAcrylicController controller)
    {
        try
        {
            controller.RemoveSystemBackdropTarget(target);
        }
        catch
        {
            // Target may already be torn down during window shutdown.
        }

        try
        {
            controller.Dispose();
        }
        catch
        {
            // Ignore dispose failures.
        }
    }
}

/// <summary>
/// Safe SystemBackdrop factory providing Mica, Mica Alt, Acrylic, and Thin Acrylic
/// with graceful fallback on Windows 10 or systems where Mica/Acrylic is unsupported.
/// </summary>
public static class BackdropFactory
{
    public static SystemBackdrop? Create(string materialName)
    {
        return materialName switch
        {
            "Mica" => TryCreateMica(MicaKind.Base),
            "MicaAlt" => TryCreateMica(MicaKind.BaseAlt),
            "Acrylic" => TryCreateAcrylic(DesktopAcrylicKind.Base),
            "ThinAcrylic" => TryCreateAcrylic(DesktopAcrylicKind.Thin),
            _ => TryCreateMica(MicaKind.BaseAlt)
        };
    }

    private static SystemBackdrop? TryCreateMica(MicaKind kind)
    {
        if (MicaController.IsSupported())
        {
            return new MicaBackdrop { Kind = kind };
        }

        return TryCreateAcrylic(DesktopAcrylicKind.Base);
    }

    private static SystemBackdrop? TryCreateAcrylic(DesktopAcrylicKind kind)
    {
        if (DesktopAcrylicController.IsSupported())
        {
            // Use WinAppSDK's native DWM-optimized DesktopAcrylicBackdrop for standard Acrylic (smooth drag, zero trailing);
            // use ConfigurableAcrylicBackdrop only for ThinAcrylic where DesktopAcrylicKind.Thin is required.
            return kind == DesktopAcrylicKind.Base
                ? new DesktopAcrylicBackdrop()
                : new ConfigurableAcrylicBackdrop(kind);
        }

        return null;
    }
}
