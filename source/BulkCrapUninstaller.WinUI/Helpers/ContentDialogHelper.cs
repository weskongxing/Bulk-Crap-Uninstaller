using BulkCrapUninstaller.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BulkCrapUninstaller.WinUI.Helpers;

/// <summary>
/// Prepares every ContentDialog (both custom subclasses like AboutDialog/FeedbackDialog
/// and dynamically constructed confirmation/input dialogs) so all dialogs:
/// 1. Inherit WinUI 3's DefaultContentDialogStyle with crisp 8px rounded corners (never Win10 square corners).
/// 2. Match the active window's ActualTheme and localized language.
/// 3. Serialize cleanly through WindowRegistry.DialogGate so concurrent calls never fail with 0x80000019.
/// </summary>
internal static class ContentDialogHelper
{
    private static AppearanceService? _appearanceService;

    public static void Initialize(AppearanceService appearanceService)
    {
        _appearanceService = appearanceService;
    }

    public static void Prepare(ContentDialog dialog, XamlRoot xamlRoot)
    {
        dialog.XamlRoot = xamlRoot;

        if (Microsoft.UI.Xaml.Application.Current?.Resources.TryGetValue(
                "DefaultContentDialogStyle", out var styleObj) == true &&
            styleObj is Style defaultStyle)
        {
            dialog.Style = defaultStyle;
        }

        dialog.CornerRadius = new CornerRadius(8);

        var resolvedTheme = ElementTheme.Default;
        if (xamlRoot.Content is FrameworkElement rootElement && rootElement.ActualTheme != ElementTheme.Default)
        {
            resolvedTheme = rootElement.ActualTheme;
        }
        else if (_appearanceService != null)
        {
            resolvedTheme = _appearanceService.IsEffectiveDarkTheme() ? ElementTheme.Dark : ElementTheme.Light;
        }

        if (resolvedTheme != ElementTheme.Default)
        {
            dialog.RequestedTheme = resolvedTheme;
        }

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
        await windowRegistry.DialogGate.WaitAsync();
        try
        {
            var root = preferredXamlRoot ?? windowRegistry.GetActiveXamlRoot();
            if (root == null)
                return ContentDialogResult.None;

            Prepare(dialog, root);
            return await dialog.ShowAsync();
        }
        finally
        {
            windowRegistry.DialogGate.Release();
        }
    }
}
