using System.Numerics;
using BulkCrapUninstaller.WinUI.Services;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace BulkCrapUninstaller.WinUI.Helpers;

/// <summary>
/// Centralizes standard Windows 11 Fluent Acrylic frosted blur backdrop and crisp 8px shadowless
/// styling for all Flyout and MenuFlyout instances across the application (never window Mica/MicaAlt).
/// </summary>
internal static class FlyoutBackdropHelper
{
    private static readonly object Gate = new();
    private static readonly List<WeakReference<FlyoutBase>> TrackedFlyouts = new();
    private static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);

    private static AppearanceService? _appearanceService;

    public static void Initialize(AppearanceService appearanceService)
    {
        _appearanceService = appearanceService;
        _appearanceService.AppearanceChanged += OnAppearanceChanged;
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

    public static void AttachToTree(DependencyObject? root)
    {
        if (root == null) return;
        AttachToObject(root, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    private static void OnAppearanceChanged(object? sender, EventArgs e)
    {
        List<FlyoutBase> snapshot;
        lock (Gate)
        {
            TrackedFlyouts.RemoveAll(wr => !wr.TryGetTarget(out _));
            snapshot = new List<FlyoutBase>(TrackedFlyouts.Count);
            foreach (var wr in TrackedFlyouts)
            {
                if (wr.TryGetTarget(out var f))
                    snapshot.Add(f);
            }
        }

        foreach (var flyout in snapshot)
        {
            try
            {
                flyout.DispatcherQueue?.TryEnqueue(() => ApplyToFlyout(flyout));
            }
            catch
            {
                // Ignore flyouts whose window is closing.
            }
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
            }
            else if (flyout is MenuFlyout mf && mf.Items.Count > 0 && mf.Items[0] is FrameworkElement firstItem)
            {
                StripHaloFromAncestors(firstItem);
            }
        }
        catch
        {
            // Ignore transient visual tree errors.
        }
    }

    public static void ApplyToFlyout(FlyoutBase flyout)
    {
        try
        {
            // All menus and flyouts use standard Windows 11 Fluent Acrylic frosted blur (never Mica/MicaAlt).
            flyout.ShouldConstrainToRootBounds = false;

            if (DesktopAcrylicController.IsSupported() && flyout.SystemBackdrop is not DesktopAcrylicBackdrop)
            {
                flyout.SystemBackdrop = new DesktopAcrylicBackdrop();
            }

            var borderBrush = Microsoft.UI.Xaml.Application.Current?.Resources.TryGetValue(
                "SurfaceStrokeColorFlyoutBrush", out var bObj) == true && bObj is Brush bb
                ? bb
                : null;

            if (flyout is Flyout f)
            {
                var style = new Style(typeof(FlyoutPresenter));
                style.Setters.Add(new Setter(Control.BackgroundProperty, TransparentBrush));
                if (borderBrush != null)
                    style.Setters.Add(new Setter(Control.BorderBrushProperty, borderBrush));
                style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
                style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(8)));
                style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(14, 12, 14, 12)));
                style.Setters.Add(new Setter(FlyoutPresenter.IsDefaultShadowEnabledProperty, false));
                f.FlyoutPresenterStyle = style;
            }
            else if (flyout is MenuFlyout mf)
            {
                var style = new Style(typeof(MenuFlyoutPresenter));
                style.Setters.Add(new Setter(Control.BackgroundProperty, TransparentBrush));
                if (borderBrush != null)
                    style.Setters.Add(new Setter(Control.BorderBrushProperty, borderBrush));
                style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
                style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(8)));
                style.Setters.Add(new Setter(MenuFlyoutPresenter.IsDefaultShadowEnabledProperty, false));
                mf.MenuFlyoutPresenterStyle = style;
            }
        }
        catch
        {
            // Graceful fallback on platforms/versions where FlyoutBase.SystemBackdrop is unavailable.
        }
    }

    public static void StripHaloFromAncestors(FrameworkElement element)
    {
        DependencyObject? cur = element;
        for (var i = 0; i < 6 && cur != null; i++)
        {
            if (cur is FlyoutPresenter fp)
            {
                fp.IsDefaultShadowEnabled = false;
                fp.Shadow = null;
                fp.Translation = Vector3.Zero;
                fp.Background = TransparentBrush;
                fp.CornerRadius = new CornerRadius(8);
            }
            else if (cur is MenuFlyoutPresenter mfp)
            {
                mfp.IsDefaultShadowEnabled = false;
                mfp.Shadow = null;
                mfp.Translation = Vector3.Zero;
                mfp.Background = TransparentBrush;
                mfp.CornerRadius = new CornerRadius(8);
            }
            else if (cur is CommandBarOverflowPresenter cbop)
            {
                cbop.Shadow = null;
                cbop.Translation = Vector3.Zero;
                cbop.CornerRadius = new CornerRadius(8);
            }

            cur = VisualTreeHelper.GetParent(cur) ?? (cur as FrameworkElement)?.Parent;
        }
    }

    private static void AttachToObject(object obj, HashSet<object> visited)
    {
        if (!visited.Add(obj)) return;

        switch (obj)
        {
            case Button btn when btn.Flyout != null:
                Attach(btn.Flyout);
                break;
            case DropDownButton ddb when ddb.Flyout != null:
                Attach(ddb.Flyout);
                break;
            case AppBarButton abb when abb.Flyout != null:
                Attach(abb.Flyout);
                break;
        }

        if (obj is FrameworkElement fe && fe.ContextFlyout != null)
        {
            Attach(fe.ContextFlyout);
        }

        if (obj is Panel panel)
        {
            foreach (var child in panel.Children)
                AttachToObject(child, visited);
        }
        else if (obj is Border border && border.Child != null)
        {
            AttachToObject(border.Child, visited);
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
