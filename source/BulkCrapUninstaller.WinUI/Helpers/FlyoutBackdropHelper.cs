using System.Numerics;
using System.Runtime.CompilerServices;
using BulkCrapUninstaller.WinUI.Backdrops;
using BulkCrapUninstaller.WinUI.Services;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace BulkCrapUninstaller.WinUI.Helpers;

/// <summary>
/// Centralizes standard Windows 11 Fluent Acrylic frosted blur backdrop and crisp 8px shadowless
/// styling across EVERY popup surface in the application:
/// - MenuFlyout & nested MenuFlyoutSubItem submenus (MenuBar, AppContextMenu, TreeMap, TableView)
/// - Flyout (DropDownButton, SplitButton, SearchFilterFlyout, LegendFlyout, ColorPicker)
/// - ComboBox dropdown popups (SettingsWindow, FirstStartWindow, PropertiesWindow, MainWindow, Dialogs)
/// - CommandBar "..." overflow popups (StartupManagerWindow, UninstallProgressWindow, etc.)
/// </summary>
internal static class FlyoutBackdropHelper
{
    private static readonly object Gate = new();
    private static readonly List<WeakReference<FlyoutBase>> TrackedFlyouts = new();
    private static readonly List<WeakReference<ComboBox>> TrackedComboBoxes = new();
    private static readonly List<WeakReference<CommandBar>> TrackedCommandBars = new();
    private static readonly ConditionalWeakTable<ComboBox, object> WiredComboBoxes = new();
    private static readonly ConditionalWeakTable<CommandBar, object> WiredCommandBars = new();
    private static readonly ConditionalWeakTable<MenuBar, object> WiredMenuBars = new();
    private static readonly ConditionalWeakTable<Window, object> WiredWindows = new();
    private static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);
    private static readonly CornerRadius OverlayRadius = new(8);
    private static readonly Thickness HairlineBorder = new(1);

    private static Brush? _cachedBorderBrush;
    private static Style? _cachedFlyoutPresenterStyle;
    private static Style? _cachedMenuFlyoutPresenterStyle;

    private static AppearanceService? _appearanceService;

    public static void Initialize(AppearanceService appearanceService)
    {
        _appearanceService = appearanceService;
        _appearanceService.AppearanceChanged += OnAppearanceChanged;
    }

    public static void AttachToWindow(Window? window)
    {
        if (window == null) return;
        if (WiredWindows.TryGetValue(window, out _)) return;
        WiredWindows.Add(window, new object());

        void AttachContent()
        {
            try
            {
                if (window.Content is DependencyObject content)
                {
                    AttachToTree(content);
                }
            }
            catch
            {
                // Ignore transient errors while window is constructing/closing.
            }
        }

        if (window.Content is FrameworkElement rootFe)
        {
            if (rootFe.IsLoaded)
            {
                AttachContent();
            }

            rootFe.Loaded += (_, _) =>
            {
                AttachContent();
                rootFe.DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Low, AttachContent);
            };
        }

        // Also re-scan once shortly after activation to catch dynamically swapped Content/Pages.
        window.DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Low, AttachContent);
    }

    public static void Attach(FlyoutBase? flyout)
    {
        if (flyout == null) return;

        bool added = false;
        lock (Gate)
        {
            TrackedFlyouts.RemoveAll(wr => !wr.TryGetTarget(out _));
            if (!TrackedFlyouts.Any(wr => wr.TryGetTarget(out var f) && ReferenceEquals(f, flyout)))
            {
                TrackedFlyouts.Add(new WeakReference<FlyoutBase>(flyout));
                added = true;
            }
        }

        ApplyToFlyout(flyout);

        if (added)
        {
            flyout.Opening += OnFlyoutOpening;
            flyout.Opened += OnFlyoutOpened;
        }
    }

    public static void AttachComboBox(ComboBox? comboBox)
    {
        if (comboBox == null) return;
        if (WiredComboBoxes.TryGetValue(comboBox, out _))
        {
            PrepareComboBoxPopup(comboBox);
            return;
        }

        WiredComboBoxes.Add(comboBox, new object());
        lock (Gate)
        {
            TrackedComboBoxes.RemoveAll(wr => !wr.TryGetTarget(out _));
            TrackedComboBoxes.Add(new WeakReference<ComboBox>(comboBox));
        }

        comboBox.Loaded += (_, _) =>
        {
            PrepareComboBoxPopup(comboBox);
            comboBox.DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Low, () => PrepareComboBoxPopup(comboBox));
        };

        comboBox.DropDownOpened += (_, _) =>
        {
            ApplyOpenComboBoxPopupBackdrop(comboBox);
            comboBox.DispatcherQueue?.TryEnqueue(() => ApplyOpenComboBoxPopupBackdrop(comboBox));
        };

        if (comboBox.IsLoaded)
        {
            PrepareComboBoxPopup(comboBox);
        }
    }

    public static void AttachCommandBar(CommandBar? commandBar)
    {
        if (commandBar == null) return;
        if (WiredCommandBars.TryGetValue(commandBar, out _))
        {
            PrepareCommandBarOverflowPopup(commandBar);
            return;
        }

        WiredCommandBars.Add(commandBar, new object());
        lock (Gate)
        {
            TrackedCommandBars.RemoveAll(wr => !wr.TryGetTarget(out _));
            TrackedCommandBars.Add(new WeakReference<CommandBar>(commandBar));
        }

        commandBar.Loaded += (_, _) =>
        {
            PrepareCommandBarOverflowPopup(commandBar);
            commandBar.DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Low, () => PrepareCommandBarOverflowPopup(commandBar));
        };

        commandBar.Opening += (_, _) =>
        {
            ApplyOpenCommandBarOverflowBackdrop(commandBar);
            commandBar.DispatcherQueue?.TryEnqueue(() => ApplyOpenCommandBarOverflowBackdrop(commandBar));
        };

        if (commandBar.IsLoaded)
        {
            PrepareCommandBarOverflowPopup(commandBar);
        }
    }

    public static void AttachMenuBar(MenuBar? menuBar)
    {
        if (menuBar == null) return;
        if (WiredMenuBars.TryGetValue(menuBar, out _)) return;
        WiredMenuBars.Add(menuBar, new object());

        menuBar.AddHandler(
            UIElement.PointerPressedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) =>
            {
                menuBar.DispatcherQueue?.TryEnqueue(() => ApplyBackdropToOpenMenuPopups(menuBar.XamlRoot, menuBar.ActualTheme));
            }),
            handledEventsToo: true);
    }

    public static void AttachToTree(DependencyObject? root)
    {
        if (root == null) return;
        AttachToObject(root, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    private static void OnAppearanceChanged(object? sender, EventArgs e)
    {
        List<FlyoutBase> flyoutSnapshot;
        List<ComboBox> comboSnapshot;
        List<CommandBar> cbSnapshot;
        lock (Gate)
        {
            TrackedFlyouts.RemoveAll(wr => !wr.TryGetTarget(out _));
            flyoutSnapshot = new List<FlyoutBase>(TrackedFlyouts.Count);
            foreach (var wr in TrackedFlyouts)
                if (wr.TryGetTarget(out var f)) flyoutSnapshot.Add(f);

            TrackedComboBoxes.RemoveAll(wr => !wr.TryGetTarget(out _));
            comboSnapshot = new List<ComboBox>(TrackedComboBoxes.Count);
            foreach (var wr in TrackedComboBoxes)
                if (wr.TryGetTarget(out var cb)) comboSnapshot.Add(cb);

            TrackedCommandBars.RemoveAll(wr => !wr.TryGetTarget(out _));
            cbSnapshot = new List<CommandBar>(TrackedCommandBars.Count);
            foreach (var wr in TrackedCommandBars)
                if (wr.TryGetTarget(out var cmd)) cbSnapshot.Add(cmd);
        }

        // Invalidate cached styles so SurfaceStrokeColorFlyoutBrush refreshes cleanly on theme change.
        _cachedBorderBrush = null;

        foreach (var flyout in flyoutSnapshot)
        {
            try { flyout.DispatcherQueue?.TryEnqueue(() => ApplyToFlyout(flyout)); } catch { }
        }
        foreach (var cb in comboSnapshot)
        {
            try { cb.DispatcherQueue?.TryEnqueue(() => PrepareComboBoxPopup(cb)); } catch { }
        }
        foreach (var cmd in cbSnapshot)
        {
            try { cmd.DispatcherQueue?.TryEnqueue(() => PrepareCommandBarOverflowPopup(cmd)); } catch { }
        }
    }

    private static void OnFlyoutOpening(object? sender, object e)
    {
        if (sender is FlyoutBase flyout)
        {
            ApplyToFlyout(flyout);
        }
    }

    private static void OnFlyoutOpened(object? sender, object e)
    {
        if (sender is not FlyoutBase flyout) return;

        try
        {
            if (flyout is Flyout f && f.Content is FrameworkElement content)
            {
                StripHaloFromAncestors(content);
                // Also attach any ComboBoxes / nested flyouts inside the Flyout content (e.g. SearchFilterFlyout).
                AttachToTree(content);
            }
            else if (flyout is MenuFlyout mf && mf.Items.Count > 0 && mf.Items[0] is FrameworkElement firstItem)
            {
                StripHaloFromAncestors(firstItem);
                // Ensure any nested MenuFlyoutSubItem popups opened from this menu also get crisp acrylic + zero halo.
                foreach (var item in mf.Items)
                {
                    if (item is MenuFlyoutSubItem sub)
                    {
                        WireSubMenuItem(sub);
                    }
                }
            }
        }
        catch
        {
            // Ignore transient visual tree errors.
        }
    }

    private static readonly ConditionalWeakTable<MenuFlyoutSubItem, object> WiredSubMenuItems = new();

    private static void WireSubMenuItem(MenuFlyoutSubItem sub)
    {
        if (WiredSubMenuItems.TryGetValue(sub, out _)) return;
        WiredSubMenuItems.Add(sub, new object());

        sub.PointerEntered += (_, _) =>
        {
            sub.DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                ApplyBackdropToOpenMenuPopups(sub.XamlRoot, sub.ActualTheme);
            });
        };

        foreach (var child in sub.Items)
        {
            if (child is MenuFlyoutSubItem nested)
                WireSubMenuItem(nested);
        }
    }

    private static Brush? ResolveFlyoutBorderBrush()
    {
        return Microsoft.UI.Xaml.Application.Current?.Resources.TryGetValue(
            "SurfaceStrokeColorFlyoutBrush", out var bObj) == true && bObj is Brush bb
            ? bb
            : null;
    }

    public static void ApplyToFlyout(FlyoutBase flyout)
    {
        try
        {
            // ALL Flyouts & MenuFlyouts (MenuBar, AppContextMenu, SearchFilterFlyout, LegendFlyout,
            // ColorPicker, Toolbar overflow, TableView menus) use Windows 11's crisp DesktopAcrylicController
            // (DesktopAcrylicKind.Base) via ConfigurableAcrylicBackdrop so they match Fig 1 identically
            // and NEVER drop to opaque fallback when a nested ComboBox takes focus.
            flyout.ShouldConstrainToRootBounds = false;

            if (DesktopAcrylicController.IsSupported() && flyout.SystemBackdrop is not ConfigurableAcrylicBackdrop)
            {
                flyout.SystemBackdrop = new ConfigurableAcrylicBackdrop(DesktopAcrylicKind.Base);
            }

            var borderBrush = ResolveFlyoutBorderBrush();

            if (!ReferenceEquals(_cachedBorderBrush, borderBrush) ||
                _cachedFlyoutPresenterStyle == null ||
                _cachedMenuFlyoutPresenterStyle == null)
            {
                _cachedBorderBrush = borderBrush;

                var fStyle = new Style(typeof(FlyoutPresenter));
                fStyle.Setters.Add(new Setter(Control.BackgroundProperty, TransparentBrush));
                if (borderBrush != null)
                    fStyle.Setters.Add(new Setter(Control.BorderBrushProperty, borderBrush));
                fStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, HairlineBorder));
                fStyle.Setters.Add(new Setter(Control.CornerRadiusProperty, OverlayRadius));
                fStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(14, 12, 14, 12)));
                fStyle.Setters.Add(new Setter(FlyoutPresenter.IsDefaultShadowEnabledProperty, false));
                _cachedFlyoutPresenterStyle = fStyle;

                var mfStyle = new Style(typeof(MenuFlyoutPresenter));
                mfStyle.Setters.Add(new Setter(Control.BackgroundProperty, TransparentBrush));
                if (borderBrush != null)
                    mfStyle.Setters.Add(new Setter(Control.BorderBrushProperty, borderBrush));
                mfStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, HairlineBorder));
                mfStyle.Setters.Add(new Setter(Control.CornerRadiusProperty, OverlayRadius));
                mfStyle.Setters.Add(new Setter(MenuFlyoutPresenter.IsDefaultShadowEnabledProperty, false));
                _cachedMenuFlyoutPresenterStyle = mfStyle;
            }

            var exactType = flyout.GetType();
            if (exactType == typeof(Flyout) && flyout is Flyout f &&
                !ReferenceEquals(f.FlyoutPresenterStyle, _cachedFlyoutPresenterStyle))
            {
                f.FlyoutPresenterStyle = _cachedFlyoutPresenterStyle;
            }
            else if (exactType == typeof(MenuFlyout) && flyout is MenuFlyout mf &&
                     !ReferenceEquals(mf.MenuFlyoutPresenterStyle, _cachedMenuFlyoutPresenterStyle))
            {
                mf.MenuFlyoutPresenterStyle = _cachedMenuFlyoutPresenterStyle;
            }
        }
        catch
        {
            // Graceful fallback on platforms/versions where FlyoutBase.SystemBackdrop is unavailable.
        }
    }

    private static AcrylicBrush CreatePopupAcrylicBrush(ElementTheme theme)
    {
        var isDark = theme == ElementTheme.Dark ||
            (theme == ElementTheme.Default && (_appearanceService?.IsEffectiveDarkTheme() ?? true));

        // Match Windows 11 DesktopAcrylicKind.Base (Fig 1 crisp dark/light frosted glass — never milky/washed-out).
        return isDark
            ? new AcrylicBrush
            {
                TintColor = Windows.UI.Color.FromArgb(0xFF, 0x20, 0x20, 0x20),
                TintOpacity = 0.08,
                TintLuminosityOpacity = 0.82,
                AlwaysUseFallback = false,
                FallbackColor = Windows.UI.Color.FromArgb(0xF0, 0x24, 0x24, 0x24)
            }
            : new AcrylicBrush
            {
                TintColor = Windows.UI.Color.FromArgb(0xFF, 0xFC, 0xFC, 0xFC),
                TintOpacity = 0.0,
                TintLuminosityOpacity = 0.85,
                AlwaysUseFallback = false,
                FallbackColor = Windows.UI.Color.FromArgb(0xF0, 0xF9, 0xF9, 0xF9)
            };
    }

    private static void PrepareComboBoxPopup(ComboBox comboBox)
    {
        try
        {
            var popup = FindTemplateDescendant<Popup>(comboBox, p => p.Name == "Popup")
                ?? FindTemplateDescendant<Popup>(comboBox);
            if (popup == null) return;

            ApplyInAppAcrylicToPopup(popup, comboBox.ActualTheme);
            var border = ResolvePopupBorder(popup.Child);
            if (border != null)
            {
                StylePopupSurfaceBorder(border, comboBox.ActualTheme);
            }
        }
        catch
        {
            // Ignore unloaded template access.
        }
    }

    private static void ApplyOpenComboBoxPopupBackdrop(ComboBox comboBox)
    {
        try
        {
            PrepareComboBoxPopup(comboBox);

            if (comboBox.XamlRoot == null) return;
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(comboBox.XamlRoot))
            {
                var border = ResolvePopupBorder(popup.Child);
                if (border != null &&
                    (border.Name == "PopupBorder" ||
                     FindTemplateDescendant<ComboBoxItem>(border) != null ||
                     FindTemplateDescendant<ScrollViewer>(border, sv => sv.Name == "ScrollViewer") != null))
                {
                    ApplyInAppAcrylicToPopup(popup, comboBox.ActualTheme);
                    StylePopupSurfaceBorder(border, comboBox.ActualTheme);
                }
            }
        }
        catch
        {
            // Ignore transient popup enumeration errors.
        }
    }

    private static Border? ResolvePopupBorder(UIElement? popupChild)
    {
        if (popupChild is Border directBorder)
            return directBorder;
        if (popupChild is DependencyObject dep)
        {
            return FindTemplateDescendant<Border>(dep, b => b.Name == "PopupBorder")
                ?? FindTemplateDescendant<Border>(dep);
        }
        return null;
    }

    private static void PrepareCommandBarOverflowPopup(CommandBar commandBar)
    {
        try
        {
            var popup = FindTemplateDescendant<Popup>(commandBar, p => p.Name == "OverflowPopup")
                ?? FindTemplateDescendant<Popup>(commandBar);
            if (popup == null) return;

            ApplyInAppAcrylicToPopup(popup, commandBar.ActualTheme);
            if (popup.Child is CommandBarOverflowPresenter cbop)
            {
                StyleCommandBarOverflowPresenter(cbop, commandBar.ActualTheme);
            }
            else if (popup.Child is DependencyObject child &&
                     FindTemplateDescendant<CommandBarOverflowPresenter>(child) is { } nestedCbop)
            {
                StyleCommandBarOverflowPresenter(nestedCbop, commandBar.ActualTheme);
            }
        }
        catch
        {
            // Ignore unloaded template access.
        }
    }

    private static void ApplyOpenCommandBarOverflowBackdrop(CommandBar commandBar)
    {
        try
        {
            PrepareCommandBarOverflowPopup(commandBar);

            if (commandBar.XamlRoot == null) return;
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(commandBar.XamlRoot))
            {
                if (popup.Child is CommandBarOverflowPresenter cbop)
                {
                    ApplyInAppAcrylicToPopup(popup, commandBar.ActualTheme);
                    StyleCommandBarOverflowPresenter(cbop, commandBar.ActualTheme);
                }
                else if (popup.Child is DependencyObject child &&
                         FindTemplateDescendant<CommandBarOverflowPresenter>(child) is { } nestedCbop)
                {
                    ApplyInAppAcrylicToPopup(popup, commandBar.ActualTheme);
                    StyleCommandBarOverflowPresenter(nestedCbop, commandBar.ActualTheme);
                }
            }
        }
        catch
        {
            // Ignore transient popup enumeration errors.
        }
    }

    private static void ApplyInAppAcrylicToPopup(Popup popup, ElementTheme theme)
    {
        // Keep ComboBox / CommandBar popups inside the window's PopupRoot so WinUI 3's in-app
        // AcrylicBrush BackdropBrush blurs the live window surface directly behind the dropdown!
        if (!popup.IsOpen && !popup.ShouldConstrainToRootBounds)
            popup.ShouldConstrainToRootBounds = true;

        if (popup.SystemBackdrop != null)
            popup.SystemBackdrop = null;

        if (theme != ElementTheme.Default && popup.RequestedTheme != theme && popup.ActualTheme != theme)
            popup.RequestedTheme = theme;
    }

    public static void ApplyBackdropToOpenMenuPopups(XamlRoot? xamlRoot, ElementTheme theme)
    {
        if (xamlRoot == null) return;
        try
        {
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot))
            {
                if (popup.Child is MenuFlyoutPresenter mfp)
                {
                    ApplyAcrylicToPopup(popup, theme);
                    StripHaloFromAncestors(mfp);
                }
                else if (popup.Child is DependencyObject child &&
                         FindTemplateDescendant<MenuFlyoutPresenter>(child) is { } nestedMfp)
                {
                    ApplyAcrylicToPopup(popup, theme);
                    StripHaloFromAncestors(nestedMfp);
                }
            }
        }
        catch
        {
            // Ignore transient popup enumeration errors.
        }
    }

    private static void ApplyAcrylicToPopup(Popup popup, ElementTheme theme)
    {
        // ShouldConstrainToRootBounds must be false so DesktopAcrylicBackdrop renders on a dedicated
        // WinUI popup island with true Windows 11 frosted blur identical to MenuFlyout/Flyout.
        if (popup.ShouldConstrainToRootBounds)
            popup.ShouldConstrainToRootBounds = false;

        if (DesktopAcrylicController.IsSupported() && popup.SystemBackdrop is not ConfigurableAcrylicBackdrop)
            popup.SystemBackdrop = new ConfigurableAcrylicBackdrop(DesktopAcrylicKind.Base);

        if (theme != ElementTheme.Default && popup.RequestedTheme != theme && popup.ActualTheme != theme)
            popup.RequestedTheme = theme;
    }

    private static void StylePopupSurfaceBorder(Border border, ElementTheme theme)
    {
        border.Background = CreatePopupAcrylicBrush(theme);

        if (border.Child is Control innerCtrl && !ReferenceEquals(innerCtrl.Background, TransparentBrush))
        {
            innerCtrl.Background = TransparentBrush;
        }

        var borderBrush = ResolveFlyoutBorderBrush();
        if (borderBrush != null && !ReferenceEquals(border.BorderBrush, borderBrush))
            border.BorderBrush = borderBrush;

        if (border.BorderThickness != HairlineBorder)
            border.BorderThickness = HairlineBorder;
        if (border.CornerRadius != OverlayRadius)
            border.CornerRadius = OverlayRadius;
        if (border.Shadow != null)
            border.Shadow = null;
        if (border.Translation != Vector3.Zero)
            border.Translation = Vector3.Zero;
    }

    private static void StyleCommandBarOverflowPresenter(CommandBarOverflowPresenter cbop, ElementTheme theme)
    {
        cbop.Background = CreatePopupAcrylicBrush(theme);

        var borderBrush = ResolveFlyoutBorderBrush();
        if (borderBrush != null && !ReferenceEquals(cbop.BorderBrush, borderBrush))
            cbop.BorderBrush = borderBrush;

        if (cbop.BorderThickness != HairlineBorder)
            cbop.BorderThickness = HairlineBorder;
        if (cbop.CornerRadius != OverlayRadius)
            cbop.CornerRadius = OverlayRadius;
        if (cbop.Shadow != null)
            cbop.Shadow = null;
        if (cbop.Translation != Vector3.Zero)
            cbop.Translation = Vector3.Zero;
    }

    public static void StripHaloFromAncestors(FrameworkElement element)
    {
        DependencyObject? cur = element;
        for (var i = 0; i < 6 && cur != null; i++)
        {
            if (cur is FlyoutPresenter fp)
            {
                if (fp.IsDefaultShadowEnabled) fp.IsDefaultShadowEnabled = false;
                if (fp.Shadow != null) fp.Shadow = null;
                if (fp.Translation != Vector3.Zero) fp.Translation = Vector3.Zero;
                if (!ReferenceEquals(fp.Background, TransparentBrush)) fp.Background = TransparentBrush;
                if (fp.CornerRadius != OverlayRadius) fp.CornerRadius = OverlayRadius;
            }
            else if (cur is MenuFlyoutPresenter mfp)
            {
                if (mfp.IsDefaultShadowEnabled) mfp.IsDefaultShadowEnabled = false;
                if (mfp.Shadow != null) mfp.Shadow = null;
                if (mfp.Translation != Vector3.Zero) mfp.Translation = Vector3.Zero;
                if (!ReferenceEquals(mfp.Background, TransparentBrush)) mfp.Background = TransparentBrush;
                if (mfp.CornerRadius != OverlayRadius) mfp.CornerRadius = OverlayRadius;
            }
            else if (cur is CommandBarOverflowPresenter cbop)
            {
                StyleCommandBarOverflowPresenter(cbop, cbop.ActualTheme);
            }

            cur = VisualTreeHelper.GetParent(cur) ?? (cur as FrameworkElement)?.Parent;
        }
    }

    private static T? FindTemplateDescendant<T>(DependencyObject root, Func<T, bool>? predicate = null)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && (predicate == null || predicate(match)))
                return match;
            var nested = FindTemplateDescendant(child, predicate);
            if (nested != null)
                return nested;
        }
        return null;
    }

    private static void AttachToObject(object obj, HashSet<object> visited)
    {
        if (!visited.Add(obj)) return;

        switch (obj)
        {
            case ComboBox cb:
                AttachComboBox(cb);
                break;
            case CommandBar cmdBar:
                AttachCommandBar(cmdBar);
                foreach (var cmd in cmdBar.PrimaryCommands)
                    AttachToObject(cmd, visited);
                foreach (var cmd in cmdBar.SecondaryCommands)
                    AttachToObject(cmd, visited);
                break;
            case MenuBar menuBar:
                AttachMenuBar(menuBar);
                break;
            case DropDownButton ddb when ddb.Flyout != null:
                Attach(ddb.Flyout);
                break;
            case SplitButton sb when sb.Flyout != null:
                Attach(sb.Flyout);
                break;
            case Button btn when btn.Flyout != null:
                Attach(btn.Flyout);
                break;
            case AppBarButton abb when abb.Flyout != null:
                Attach(abb.Flyout);
                break;
        }

        if (obj is FrameworkElement fe && fe.ContextFlyout != null)
        {
            Attach(fe.ContextFlyout);
        }

        if (obj is SettingsExpander expander)
        {
            if (expander.Content != null)
                AttachToObject(expander.Content, visited);
            if (expander.Items != null)
            {
                foreach (var item in expander.Items)
                    if (item != null) AttachToObject(item, visited);
            }
        }
        else if (obj is Panel panel)
        {
            foreach (var child in panel.Children)
                AttachToObject(child, visited);
        }
        else if (obj is Border border && border.Child != null)
        {
            AttachToObject(border.Child, visited);
        }
        else if (obj is NavigationView nav)
        {
            if (nav.Content != null)
                AttachToObject(nav.Content, visited);
        }
        else if (obj is ContentControl cc && cc.Content != null)
        {
            AttachToObject(cc.Content, visited);
        }
        else if (obj is ContentPresenter cp && cp.Content != null)
        {
            AttachToObject(cp.Content, visited);
        }
        else if (obj is UserControl uc && uc.Content != null)
        {
            AttachToObject(uc.Content, visited);
        }
        else if (obj is ItemsControl ic)
        {
            foreach (var item in ic.Items)
                if (item != null) AttachToObject(item, visited);
        }

        if (obj is UIElement visualRoot)
        {
            try
            {
                var count = VisualTreeHelper.GetChildrenCount(visualRoot);
                for (var i = 0; i < count; i++)
                {
                    var child = VisualTreeHelper.GetChild(visualRoot, i);
                    if (child != null)
                        AttachToObject(child, visited);
                }
            }
            catch
            {
                // Ignore unrealized visual children.
            }
        }
    }
}
