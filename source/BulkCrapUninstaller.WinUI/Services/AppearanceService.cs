using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.WinUI.Backdrops;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace BulkCrapUninstaller.WinUI.Services;

/// <summary>
/// Full Windows 11 Fluent Design Appearance Engine:
/// - Live Theme Mode (System / Light / Dark) across all open windows + TitleBar caption button color sync
/// - Live Accent Color (Follow System via UISettings.ColorValuesChanged OR Custom 7-shade ramp with
///   in-place SolidColorBrush.Color mutation + safe visual refresh, zero restart)
/// - Live 4-Material Window Backdrop hot-switching (Mica, MicaAlt, Acrylic, ThinAcrylic) with graceful fallback
/// </summary>
public sealed class AppearanceService : IAppearanceService
{
    private readonly WindowRegistry _windowRegistry;
    private readonly UISettings _uiSettings = new();
    private DispatcherQueue? _dispatcherQueue;

    public AppThemeMode CurrentThemeMode { get; private set; } = AppThemeMode.System;
    public AccentColorMode CurrentAccentColorMode { get; private set; } = AccentColorMode.System;
    public string CurrentCustomAccentHex { get; private set; } = AccentColorPaletteGenerator.DefaultAccentHex;
    public WindowBackdropMaterial CurrentBackdropMaterial { get; private set; } = WindowBackdropMaterial.MicaAlt;

    public event EventHandler? SystemAccentChanged;
    public event EventHandler? AppearanceChanged;

    public AppearanceService(WindowRegistry windowRegistry)
    {
        _windowRegistry = windowRegistry;
        _windowRegistry.WindowRegistered += OnWindowRegistered;
        _uiSettings.ColorValuesChanged += OnSystemColorValuesChanged;
    }

    public void InitializeDispatcher(DispatcherQueue dispatcherQueue)
    {
        _dispatcherQueue = dispatcherQueue;
    }

    public void ApplyAll(
        AppThemeMode themeMode,
        AccentColorMode accentMode,
        string customAccentHex,
        WindowBackdropMaterial backdropMaterial)
    {
        CurrentThemeMode = themeMode;
        CurrentAccentColorMode = accentMode;
        CurrentCustomAccentHex = AccentColorPaletteGenerator.NormalizeHex(customAccentHex);
        CurrentBackdropMaterial = backdropMaterial;

        RunOnUiThread(() =>
        {
            ApplyAccentResourcesCore();
            foreach (var window in _windowRegistry.GetAllOpenWindows())
            {
                ApplyBackdropToWindow(window);
                ApplyThemeToWindow(window, forceAccentRefresh: true);
            }

            AppearanceChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    public void ApplyTheme(AppThemeMode themeMode)
    {
        CurrentThemeMode = themeMode;
        RunOnUiThread(() =>
        {
            foreach (var window in _windowRegistry.GetAllOpenWindows())
            {
                ApplyThemeToWindow(window, forceAccentRefresh: false);
            }

            AppearanceChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    public void ApplyAccent(AccentColorMode accentMode, string customAccentHex)
    {
        CurrentAccentColorMode = accentMode;
        CurrentCustomAccentHex = AccentColorPaletteGenerator.NormalizeHex(customAccentHex);

        RunOnUiThread(() =>
        {
            ApplyAccentResourcesCore();
            foreach (var window in _windowRegistry.GetAllOpenWindows())
            {
                ApplyThemeToWindow(window, forceAccentRefresh: true);
            }

            AppearanceChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    public void ApplyBackdrop(WindowBackdropMaterial backdropMaterial)
    {
        CurrentBackdropMaterial = backdropMaterial;
        RunOnUiThread(() =>
        {
            foreach (var window in _windowRegistry.GetAllOpenWindows())
            {
                ApplyBackdropToWindow(window);
            }

            AppearanceChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    public string GetEffectiveAccentHex()
    {
        return CurrentAccentColorMode == AccentColorMode.System
            ? GetSystemAccentHex()
            : CurrentCustomAccentHex;
    }

    public string GetSystemAccentHex()
    {
        try
        {
            var color = _uiSettings.GetColorValue(UIColorType.Accent);
            return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        }
        catch
        {
            return AccentColorPaletteGenerator.DefaultAccentHex;
        }
    }

    public bool IsBackdropSupported(WindowBackdropMaterial material)
    {
        return material switch
        {
            WindowBackdropMaterial.Mica or WindowBackdropMaterial.MicaAlt => MicaController.IsSupported(),
            WindowBackdropMaterial.Acrylic or WindowBackdropMaterial.ThinAcrylic => DesktopAcrylicController.IsSupported(),
            _ => false
        };
    }

    private void OnWindowRegistered(Window window)
    {
        _dispatcherQueue ??= window.DispatcherQueue;
        ApplyBackdropToWindow(window);
        ApplyThemeToWindow(window, forceAccentRefresh: false);
    }

    private void OnSystemColorValuesChanged(UISettings sender, object args)
    {
        RunOnUiThread(() =>
        {
            if (CurrentAccentColorMode == AccentColorMode.System)
            {
                ApplyAccentResourcesCore();
            }

            foreach (var window in _windowRegistry.GetAllOpenWindows())
            {
                ApplyThemeToWindow(window, forceAccentRefresh: CurrentAccentColorMode == AccentColorMode.System);
            }

            SystemAccentChanged?.Invoke(this, EventArgs.Empty);
            AppearanceChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    private void ApplyBackdropToWindow(Window window)
    {
        try
        {
            if (window.Content == null)
                return;

            // Detach existing backdrop cleanly only when hot-switching an already-attached material.
            if (window.SystemBackdrop != null)
            {
                window.SystemBackdrop = null;
            }
            var backdrop = BackdropFactory.Create(CurrentBackdropMaterial.ToString());
            window.SystemBackdrop = backdrop;

            if (backdrop == null && window.Content is Microsoft.UI.Xaml.Controls.Panel panel)
            {
                panel.Background = Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(
                    "SolidBackgroundFillColorBaseBrush", out var b) && b is Brush brush
                    ? brush
                    : null;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[AppearanceService.ApplyBackdrop] " + ex);
        }
    }

    private void ApplyThemeToWindow(Window window, bool forceAccentRefresh)
    {
        try
        {
            if (window.Content is not FrameworkElement root)
                return;

            var requested = CurrentThemeMode switch
            {
                AppThemeMode.Light => ElementTheme.Light,
                AppThemeMode.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default
            };

            if (forceAccentRefresh)
            {
                // Bounce RequestedTheme safely (without re-creating SystemBackdrop) so controls that
                // bind directly to SystemAccentColor* Color resources re-evaluate immediately.
                var actualDark = IsEffectiveDarkTheme(root);
                root.RequestedTheme = actualDark ? ElementTheme.Light : ElementTheme.Dark;
            }

            root.RequestedTheme = requested;
            SyncTitleBarColors(window, IsEffectiveDarkTheme(root));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[AppearanceService.ApplyTheme] " + ex);
        }
    }

    public bool IsEffectiveDarkTheme()
    {
        if (CurrentThemeMode == AppThemeMode.Dark) return true;
        if (CurrentThemeMode == AppThemeMode.Light) return false;
        try
        {
            var bg = _uiSettings.GetColorValue(UIColorType.Background);
            return (bg.R + bg.G + bg.B) < 384;
        }
        catch
        {
            return false;
        }
    }

    private bool IsEffectiveDarkTheme(FrameworkElement root)
    {
        if (CurrentThemeMode == AppThemeMode.Dark) return true;
        if (CurrentThemeMode == AppThemeMode.Light) return false;
        if (root.ActualTheme == ElementTheme.Dark) return true;
        if (root.ActualTheme == ElementTheme.Light) return false;

        return IsEffectiveDarkTheme();
    }

    private static void SyncTitleBarColors(Window window, bool isDark)
    {
        try
        {
            Helpers.Win32Interop.ApplyImmersiveDarkMode(window, isDark);

            var appWindow = Helpers.Win32Interop.GetAppWindow(window);
            if (!AppWindowTitleBar.IsCustomizationSupported()) return;

            var titleBar = appWindow.TitleBar;
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

            if (isDark)
            {
                titleBar.ButtonForegroundColor = Colors.White;
                titleBar.ButtonHoverForegroundColor = Colors.White;
                titleBar.ButtonHoverBackgroundColor = Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF);
                titleBar.ButtonPressedForegroundColor = Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF);
                titleBar.ButtonPressedBackgroundColor = Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF);
                titleBar.ButtonInactiveForegroundColor = Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF);
            }
            else
            {
                titleBar.ButtonForegroundColor = Color.FromArgb(0xFF, 0x1A, 0x1A, 0x1A);
                titleBar.ButtonHoverForegroundColor = Colors.Black;
                titleBar.ButtonHoverBackgroundColor = Color.FromArgb(0x12, 0x00, 0x00, 0x00);
                titleBar.ButtonPressedForegroundColor = Color.FromArgb(0xCC, 0x00, 0x00, 0x00);
                titleBar.ButtonPressedBackgroundColor = Color.FromArgb(0x0A, 0x00, 0x00, 0x00);
                titleBar.ButtonInactiveForegroundColor = Color.FromArgb(0x88, 0x1A, 0x1A, 0x1A);
            }
        }
        catch
        {
            // Ignore when AppWindow is already closing.
        }
    }

    private void ApplyAccentResourcesCore()
    {
        var res = Microsoft.UI.Xaml.Application.Current?.Resources;
        if (res == null) return;

        var hex = GetEffectiveAccentHex();
        var palette = AccentColorPaletteGenerator.Generate(hex);

        var cBase = ToWinUIColor(palette.Base);
        var cL1 = ToWinUIColor(palette.Light1);
        var cL2 = ToWinUIColor(palette.Light2);
        var cL3 = ToWinUIColor(palette.Light3);
        var cD1 = ToWinUIColor(palette.Dark1);
        var cD2 = ToWinUIColor(palette.Dark2);
        var cD3 = ToWinUIColor(palette.Dark3);

        var lightFg = ToWinUIColor(AccentColorPaletteGenerator.Generate(palette.Dark1).ForegroundOnBase);
        var darkFg = ToWinUIColor(AccentColorPaletteGenerator.Generate(palette.Light2).ForegroundOnBase);

        SetAccentTokens(res, cBase, cL1, cL2, cL3, cD1, cD2, cD3, lightFg, isDark: false);

        var lightDict = GetOrCreateThemeDictionary(res, "Light");
        SetAccentTokens(lightDict, cBase, cL1, cL2, cL3, cD1, cD2, cD3, lightFg, isDark: false);

        var darkDict = GetOrCreateThemeDictionary(res, "Dark");
        SetAccentTokens(darkDict, cBase, cL1, cL2, cL3, cD1, cD2, cD3, darkFg, isDark: true);
    }

    private static ResourceDictionary GetOrCreateThemeDictionary(ResourceDictionary parent, string key)
    {
        if (parent.ThemeDictionaries.TryGetValue(key, out var existing) && existing is ResourceDictionary dict)
            return dict;

        var created = new ResourceDictionary();
        parent.ThemeDictionaries[key] = created;
        return created;
    }

    private static void SetAccentTokens(
        ResourceDictionary dict,
        Color cBase,
        Color cL1,
        Color cL2,
        Color cL3,
        Color cD1,
        Color cD2,
        Color cD3,
        Color fgOnAccent,
        bool isDark)
    {
        dict["SystemAccentColor"] = cBase;
        dict["SystemAccentColorLight1"] = cL1;
        dict["SystemAccentColorLight2"] = cL2;
        dict["SystemAccentColorLight3"] = cL3;
        dict["SystemAccentColorDark1"] = cD1;
        dict["SystemAccentColorDark2"] = cD2;
        dict["SystemAccentColorDark3"] = cD3;

        var primaryFill = isDark ? cL2 : cD1;
        var secondaryFill = Color.FromArgb(0xE6, primaryFill.R, primaryFill.G, primaryFill.B);
        var tertiaryFill = Color.FromArgb(0xCC, primaryFill.R, primaryFill.G, primaryFill.B);
        var textPrimary = isDark ? cL3 : cD2;
        var textSecondary = isDark ? cL3 : cD3;
        var textTertiary = isDark ? cL2 : cD1;
        var fgSecondary = Color.FromArgb(0xB3, fgOnAccent.R, fgOnAccent.G, fgOnAccent.B);

        // Mutate existing SolidColorBrush.Color IN-PLACE whenever possible so every live control
        // in the visual tree updates instantaneously without requiring a restart.
        SetOrMutateBrush(dict, "AccentFillColorDefaultBrush", primaryFill);
        SetOrMutateBrush(dict, "AccentFillColorSecondaryBrush", secondaryFill);
        SetOrMutateBrush(dict, "AccentFillColorTertiaryBrush", tertiaryFill);
        SetOrMutateBrush(dict, "AccentTextFillColorPrimaryBrush", textPrimary);
        SetOrMutateBrush(dict, "AccentTextFillColorSecondaryBrush", textSecondary);
        SetOrMutateBrush(dict, "AccentTextFillColorTertiaryBrush", textTertiary);
        SetOrMutateBrush(dict, "TextOnAccentFillColorPrimaryBrush", fgOnAccent);
        SetOrMutateBrush(dict, "TextOnAccentFillColorSecondaryBrush", fgSecondary);

        SetOrMutateBrush(dict, "SystemControlHighlightAccentBrush", cBase);
        SetOrMutateBrush(dict, "SystemControlForegroundAccentBrush", textPrimary);
        SetOrMutateBrush(dict, "SystemControlBackgroundAccentBrush", cBase);
        SetOrMutateBrush(dict, "SystemControlHighlightListAccentLowBrush", Color.FromArgb(0x66, cBase.R, cBase.G, cBase.B));
        SetOrMutateBrush(dict, "SystemControlHighlightListAccentMediumBrush", Color.FromArgb(0x99, cBase.R, cBase.G, cBase.B));
        SetOrMutateBrush(dict, "SystemControlHighlightListAccentHighBrush", Color.FromArgb(0xB3, cBase.R, cBase.G, cBase.B));

        SetOrMutateBrush(dict, "ToggleSwitchFillOn", primaryFill);
        SetOrMutateBrush(dict, "ToggleSwitchFillOnPointerOver", secondaryFill);
        SetOrMutateBrush(dict, "ToggleSwitchFillOnPressed", tertiaryFill);

        SetOrMutateBrush(dict, "CheckBoxCheckBackgroundFillChecked", primaryFill);
        SetOrMutateBrush(dict, "CheckBoxCheckBackgroundFillCheckedPointerOver", secondaryFill);
        SetOrMutateBrush(dict, "CheckBoxCheckBackgroundFillCheckedPressed", tertiaryFill);
        SetOrMutateBrush(dict, "CheckBoxCheckBackgroundStrokeChecked", primaryFill);
        SetOrMutateBrush(dict, "CheckBoxCheckBackgroundStrokeCheckedPointerOver", secondaryFill);
        SetOrMutateBrush(dict, "CheckBoxCheckBackgroundStrokeCheckedPressed", tertiaryFill);

        SetOrMutateBrush(dict, "NavigationViewSelectionIndicatorForeground", primaryFill);

        // Standard Windows 11 Fluent input focus: subtle neutral 3-side outer stroke + 2px bottom accent underline ONLY!
        var neutralBorder = isDark ? Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0F, 0x00, 0x00, 0x00);
        SetOrMutateBottomAccentGradient(dict, "TextControlElevationBorderFocusedBrush", primaryFill, neutralBorder);
        SetOrMutateBottomAccentGradient(dict, "TextControlBorderBrushFocused", primaryFill, neutralBorder);
        SetOrMutateBrush(dict, "ProgressBarForegroundThemeBrush", primaryFill);

        SetOrMutateBrush(dict, "SliderTrackValueFill", primaryFill);
        SetOrMutateBrush(dict, "SliderTrackValueFillPointerOver", secondaryFill);
        SetOrMutateBrush(dict, "SliderTrackValueFillPressed", tertiaryFill);
        SetOrMutateBrush(dict, "SliderThumbBackground", primaryFill);
        SetOrMutateBrush(dict, "SliderThumbBackgroundPointerOver", secondaryFill);
        SetOrMutateBrush(dict, "SliderThumbBackgroundPressed", tertiaryFill);
    }

    private static void SetOrMutateBrush(ResourceDictionary dict, string key, Color color)
    {
        if (dict.TryGetValue(key, out var existing) && existing is SolidColorBrush brush)
        {
            brush.Color = color;
        }
        else
        {
            dict[key] = new SolidColorBrush(color);
        }
    }

    private static void SetOrMutateBottomAccentGradient(
        ResourceDictionary dict,
        string key,
        Color bottomAccentColor,
        Color neutralBorderColor)
    {
        if (dict.TryGetValue(key, out var existing) && existing is LinearGradientBrush lgb && lgb.GradientStops.Count >= 2)
        {
            lgb.GradientStops[0].Color = bottomAccentColor;
            lgb.GradientStops[1].Color = neutralBorderColor;
            return;
        }

        var gradient = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(0, 2),
            RelativeTransform = new ScaleTransform { ScaleY = -1, CenterY = 0.5 }
        };
        gradient.GradientStops.Add(new GradientStop { Offset = 1.0, Color = bottomAccentColor });
        gradient.GradientStops.Add(new GradientStop { Offset = 1.0, Color = neutralBorderColor });
        dict[key] = gradient;
    }

    private static Color ToWinUIColor(RgbColor rgb) => Color.FromArgb(255, rgb.R, rgb.G, rgb.B);

    private void RunOnUiThread(Action action)
    {
        var dq = _dispatcherQueue ?? _windowRegistry.GetActiveWindow()?.DispatcherQueue;
        if (dq == null || dq.HasThreadAccess)
        {
            action();
        }
        else
        {
            dq.TryEnqueue(() => action());
        }
    }
}
