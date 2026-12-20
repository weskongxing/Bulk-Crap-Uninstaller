using BulkCrapUninstaller.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace BulkCrapUninstaller.WinUI.Helpers;

/// <summary>
/// Prepares every ContentDialog (both custom subclasses like AboutDialog/FeedbackDialog
/// and dynamically constructed confirmation/input/confidence dialogs) so all dialogs:
/// 1. Render crisp clean solid WinUI 3 surfaces (#2C2C2C Dark / #F3F3F3 Light), 8px rounded corners,
///    1px subtle border, and zero white flash on open/close.
/// 2. Match the active window's ActualTheme and localized language.
/// 3. Serialize cleanly through per-XamlRoot dialog gates (never deadlocking across windows).
/// </summary>
internal static class ContentDialogHelper
{
    private static AppearanceService? _appearanceService;

    private static readonly SolidColorBrush DarkDialogBg = new(Color.FromArgb(0xFF, 0x2C, 0x2C, 0x2C));
    private static readonly SolidColorBrush LightDialogBg = new(Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3));
    private static readonly Thickness HairlineBorder = new(1);
    private static readonly CornerRadius DialogCornerRadius = new(8);

    public static void Initialize(AppearanceService appearanceService)
    {
        _appearanceService = appearanceService;
    }

    public static void Prepare(ContentDialog dialog, XamlRoot xamlRoot)
    {
        var resolvedTheme = ElementTheme.Default;
        if (xamlRoot.Content is FrameworkElement rootElement && rootElement.ActualTheme != ElementTheme.Default)
        {
            resolvedTheme = rootElement.ActualTheme;
        }
        else if (_appearanceService != null)
        {
            resolvedTheme = _appearanceService.IsEffectiveDarkTheme() ? ElementTheme.Dark : ElementTheme.Light;
        }

        // Apply RequestedTheme and concrete solid surface Background BEFORE attaching Style/XamlRoot
        // so the dialog template and SmokeLayer never resolve Light theme on frame 0 in Dark mode.
        if (resolvedTheme != ElementTheme.Default)
        {
            dialog.RequestedTheme = resolvedTheme;
            dialog.Background = resolvedTheme == ElementTheme.Dark ? DarkDialogBg : LightDialogBg;
        }

        if (Microsoft.UI.Xaml.Application.Current?.Resources.TryGetValue(
                "DefaultContentDialogStyle", out var styleObj) == true &&
            styleObj is Style defaultStyle)
        {
            dialog.Style = defaultStyle;
        }

        if (Microsoft.UI.Xaml.Application.Current?.Resources.TryGetValue(
                "SurfaceStrokeColorFlyoutBrush", out var strokeObj) == true &&
            strokeObj is Brush strokeBrush)
        {
            dialog.BorderBrush = strokeBrush;
        }
        dialog.BorderThickness = HairlineBorder;
        dialog.CornerRadius = DialogCornerRadius;
        dialog.XamlRoot = xamlRoot;

        // Sync open PopupRoot theme on opening ONLY if mismatched (avoid forcing a post-open
        // theme re-evaluation flicker when PopupRoot already matches resolvedTheme), and attach
        // auto-hide scrollbars & unified popup blur for any controls inside the dialog.
        dialog.Opened += (sender, _) =>
        {
            if (resolvedTheme != ElementTheme.Default)
            {
                try
                {
                    foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot))
                    {
                        if (popup.RequestedTheme != resolvedTheme && popup.ActualTheme != resolvedTheme)
                            popup.RequestedTheme = resolvedTheme;
                        if (popup.Child is FrameworkElement childFe &&
                            childFe.RequestedTheme != resolvedTheme &&
                            childFe.ActualTheme != resolvedTheme)
                        {
                            childFe.RequestedTheme = resolvedTheme;
                        }
                    }
                }
                catch
                {
                    // Ignore transient popup enumeration errors.
                }
            }

            AutoHideScrollBarHelper.AttachToTree(sender);
            FlyoutBackdropHelper.AttachToTree(sender);
        };

        UiLocalizer.ApplyToDialog(dialog);
    }

    public static void EnsureHostWindowVisible(Window? window)
    {
        if (window == null) return;
        try
        {
            var appWindow = Win32Interop.GetAppWindow(window);
            if (!appWindow.IsVisible)
            {
                Win32Interop.SetWindowCloaked(window, false);
                appWindow.Show();
                Win32Interop.BringToFront(Win32Interop.GetHwnd(window));
                window.Activate();
            }
        }
        catch
        {
            // Ignore visibility query errors on closing windows.
        }
    }

    public static async Task<ContentDialogResult> ShowSerializedAsync(
        ContentDialog dialog,
        WindowRegistry windowRegistry,
        XamlRoot? preferredXamlRoot = null)
    {
        var root = preferredXamlRoot ?? windowRegistry.GetActiveXamlRoot();
        if (root == null)
            return ContentDialogResult.None;

        var gate = windowRegistry.GetDialogGate(root);
        await gate.WaitAsync();
        try
        {
            Prepare(dialog, root);
            return await dialog.ShowAsync();
        }
        finally
        {
            gate.Release();
        }
    }
}
