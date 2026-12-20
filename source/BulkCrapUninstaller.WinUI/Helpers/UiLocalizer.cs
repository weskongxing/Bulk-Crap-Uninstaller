using System.Collections;
using System.Globalization;
using System.Resources;
using System.Runtime.CompilerServices;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.Resources;
using BulkCrapUninstaller.WinUI.Services;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using WinUI.TableView;

namespace BulkCrapUninstaller.WinUI.Helpers;

/// <summary>
/// Live, reversible WinUI 3 visual &amp; logical tree localizer powered by ILocalizationService and UiStrings.
/// Automatically maps every UI.* resource key, remembers each control's canonical key in a ConditionalWeakTable,
/// and translates all open windows &amp; dialogs instantaneously on startup and whenever CultureChanged fires.
/// </summary>
internal static class UiLocalizer
{
    private static readonly Dictionary<string, string> EnglishToKey = BuildEnglishToKeyMap();
    private static readonly ConditionalWeakTable<object, Dictionary<string, string>> BoundKeys = new();

    private static ILocalizationService? _localization;
    private static WindowRegistry? _windowRegistry;

    public static void Initialize(ILocalizationService localization, WindowRegistry windowRegistry)
    {
        _localization = localization;
        _windowRegistry = windowRegistry;

        _windowRegistry.WindowRegistered += OnWindowRegistered;
        _localization.CultureChanged += OnCultureChanged;
    }

    public static string T(string key, string? fallback = null)
    {
        return _localization?.Get(key, fallback) ?? fallback ?? key;
    }

    public static void ApplyToWindow(Window window)
    {
        if (_localization == null || window == null) return;

        TranslateProperty(window, "Title", () => window.Title, v => window.Title = v);

        if (window.Content is DependencyObject root)
        {
            ApplyToObject(root, new HashSet<object>(ReferenceEqualityComparer.Instance));
        }
    }

    public static void ApplyToDialog(ContentDialog dialog)
    {
        if (_localization == null || dialog == null) return;

        TranslateProperty(dialog, "Title", () => dialog.Title as string, v => dialog.Title = v);
        TranslateProperty(dialog, "PrimaryButtonText", () => dialog.PrimaryButtonText, v => dialog.PrimaryButtonText = v);
        TranslateProperty(dialog, "SecondaryButtonText", () => dialog.SecondaryButtonText, v => dialog.SecondaryButtonText = v);
        TranslateProperty(dialog, "CloseButtonText", () => dialog.CloseButtonText, v => dialog.CloseButtonText = v);

        if (dialog.Content is DependencyObject contentRoot)
        {
            ApplyToObject(contentRoot, new HashSet<object>(ReferenceEqualityComparer.Instance));
        }
    }

    public static void ApplyToObject(object? obj)
    {
        if (_localization == null || obj == null) return;
        ApplyToObject(obj, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    private static void OnWindowRegistered(Window window)
    {
        ApplyToWindow(window);
        if (window.Content is FrameworkElement fe)
        {
            fe.Loaded += (_, _) => ApplyToWindow(window);
        }
    }

    private static void OnCultureChanged(object? sender, CultureInfo culture)
    {
        ProcessLanguageHelper.ApplyLanguage(culture.Name);
        if (_windowRegistry == null) return;
        foreach (var window in _windowRegistry.GetAllOpenWindows())
        {
            window.DispatcherQueue.TryEnqueue(() => ApplyToWindow(window));
        }
    }

    private static void ApplyToObject(object obj, HashSet<object> visited)
    {
        if (!visited.Add(obj))
            return;

        // ToolTip on any DependencyObject
        if (obj is DependencyObject depObj)
        {
            var tip = ToolTipService.GetToolTip(depObj);
            if (tip is string tipStr)
            {
                TranslateProperty(depObj, "ToolTip", () => ToolTipService.GetToolTip(depObj) as string, v => ToolTipService.SetToolTip(depObj, v));
            }
            else if (tip != null)
            {
                ApplyToObject(tip, visited);
            }
        }

        switch (obj)
        {
            case MenuBar menuBar:
                foreach (var item in menuBar.Items)
                    ApplyToObject(item, visited);
                break;

            case MenuBarItem menuBarItem:
                TranslateProperty(menuBarItem, "Title", () => menuBarItem.Title, v => menuBarItem.Title = v);
                foreach (var item in menuBarItem.Items)
                    ApplyToObject(item, visited);
                break;

            case MenuFlyout menuFlyout:
                foreach (var item in menuFlyout.Items)
                    ApplyToObject(item, visited);
                break;

            case MenuFlyoutSubItem subItem:
                TranslateProperty(subItem, "Text", () => subItem.Text, v => subItem.Text = v);
                foreach (var item in subItem.Items)
                    ApplyToObject(item, visited);
                break;

            case ToggleMenuFlyoutItem toggleMenuItem:
                TranslateProperty(toggleMenuItem, "Text", () => toggleMenuItem.Text, v => toggleMenuItem.Text = v);
                break;

            case MenuFlyoutItem menuItem:
                TranslateProperty(menuItem, "Text", () => menuItem.Text, v => menuItem.Text = v);
                break;

            case Flyout flyout:
                if (flyout.Content != null)
                    ApplyToObject(flyout.Content, visited);
                break;

            case CommandBar commandBar:
                foreach (var cmd in commandBar.PrimaryCommands)
                    ApplyToObject(cmd, visited);
                foreach (var cmd in commandBar.SecondaryCommands)
                    ApplyToObject(cmd, visited);
                break;

            case AppBarButton appBarButton:
                TranslateProperty(appBarButton, "Label", () => appBarButton.Label, v => appBarButton.Label = v);
                if (appBarButton.Flyout != null)
                    ApplyToObject(appBarButton.Flyout, visited);
                break;

            case AppBarToggleButton appBarToggle:
                TranslateProperty(appBarToggle, "Label", () => appBarToggle.Label, v => appBarToggle.Label = v);
                break;

            case SettingsExpander settingsExpander:
                TranslateProperty(settingsExpander, "Header", () => settingsExpander.Header as string, v => settingsExpander.Header = v);
                TranslateProperty(settingsExpander, "Description", () => settingsExpander.Description as string, v => settingsExpander.Description = v);
                if (settingsExpander.Content != null)
                    ApplyToObject(settingsExpander.Content, visited);
                foreach (var item in settingsExpander.Items)
                    ApplyToObject(item, visited);
                break;

            case SettingsCard settingsCard:
                TranslateProperty(settingsCard, "Header", () => settingsCard.Header as string, v => settingsCard.Header = v);
                TranslateProperty(settingsCard, "Description", () => settingsCard.Description as string, v => settingsCard.Description = v);
                if (settingsCard.Content is string scStr)
                    TranslateProperty(settingsCard, "Content", () => settingsCard.Content as string, v => settingsCard.Content = v);
                else if (settingsCard.Content != null)
                    ApplyToObject(settingsCard.Content, visited);
                break;

            case NavigationView navView:
                foreach (var item in navView.MenuItems)
                    ApplyToObject(item, visited);
                foreach (var item in navView.FooterMenuItems)
                    ApplyToObject(item, visited);
                if (navView.Content != null)
                    ApplyToObject(navView.Content, visited);
                break;

            case NavigationViewItem navItem:
                TranslateProperty(navItem, "Content", () => navItem.Content as string, v => navItem.Content = v);
                foreach (var child in navItem.MenuItems)
                    ApplyToObject(child, visited);
                break;

            case TableView tableView:
                foreach (var col in tableView.Columns)
                {
                    TranslateProperty(col, "Header", () => col.Header as string, v => col.Header = v);
                }
                if (tableView.ContextFlyout != null)
                    ApplyToObject(tableView.ContextFlyout, visited);
                break;

            case AutoSuggestBox autoSuggest:
                TranslateProperty(autoSuggest, "PlaceholderText", () => autoSuggest.PlaceholderText, v => autoSuggest.PlaceholderText = v);
                TranslateProperty(autoSuggest, "Header", () => autoSuggest.Header as string, v => autoSuggest.Header = v);
                break;

            case TextBox textBox:
                TranslateProperty(textBox, "Header", () => textBox.Header as string, v => textBox.Header = v);
                TranslateProperty(textBox, "PlaceholderText", () => textBox.PlaceholderText, v => textBox.PlaceholderText = v);
                break;

            case NumberBox numberBox:
                TranslateProperty(numberBox, "Header", () => numberBox.Header as string, v => numberBox.Header = v);
                break;

            case ToggleSwitch toggleSwitch:
                TranslateProperty(toggleSwitch, "Header", () => toggleSwitch.Header as string, v => toggleSwitch.Header = v);
                TranslateProperty(toggleSwitch, "OnContent", () => toggleSwitch.OnContent as string, v => toggleSwitch.OnContent = v);
                TranslateProperty(toggleSwitch, "OffContent", () => toggleSwitch.OffContent as string, v => toggleSwitch.OffContent = v);
                break;

            case InfoBar infoBar:
                TranslateProperty(infoBar, "Title", () => infoBar.Title, v => infoBar.Title = v);
                TranslateProperty(infoBar, "Message", () => infoBar.Message, v => infoBar.Message = v);
                if (infoBar.ActionButton != null)
                    ApplyToObject(infoBar.ActionButton, visited);
                break;

            case SelectorBar selectorBar:
                foreach (var item in selectorBar.Items)
                    ApplyToObject(item, visited);
                break;

            case SelectorBarItem selectorBarItem:
                TranslateProperty(selectorBarItem, "Text", () => selectorBarItem.Text, v => selectorBarItem.Text = v);
                break;

            case Segmented segmented:
                foreach (var item in segmented.Items)
                    ApplyToObject(item, visited);
                break;

            case SegmentedItem segmentedItem:
                TranslateProperty(segmentedItem, "Content", () => segmentedItem.Content as string, v => segmentedItem.Content = v);
                break;

            case ComboBox comboBox:
                TranslateProperty(comboBox, "Header", () => comboBox.Header as string, v => comboBox.Header = v);
                TranslateProperty(comboBox, "PlaceholderText", () => comboBox.PlaceholderText, v => comboBox.PlaceholderText = v);
                foreach (var item in comboBox.Items)
                {
                    if (item is ComboBoxItem cbi)
                        TranslateProperty(cbi, "Content", () => cbi.Content as string, v => cbi.Content = v);
                }
                break;

            case Expander expander:
                TranslateProperty(expander, "Header", () => expander.Header as string, v => expander.Header = v);
                if (expander.Content != null)
                    ApplyToObject(expander.Content, visited);
                break;

            case TeachingTip tip:
                TranslateProperty(tip, "Title", () => tip.Title, v => tip.Title = v);
                TranslateProperty(tip, "Subtitle", () => tip.Subtitle, v => tip.Subtitle = v);
                if (tip.Content != null)
                    ApplyToObject(tip.Content, visited);
                break;

            case TextBlock tb:
                TranslateProperty(tb, "Text", () => tb.Text, v => tb.Text = v);
                break;

            case DropDownButton ddb:
                if (ddb.Content is string ddbStr)
                    TranslateProperty(ddb, "Content", () => ddb.Content as string, v => ddb.Content = v);
                else if (ddb.Content != null)
                    ApplyToObject(ddb.Content, visited);
                if (ddb.Flyout != null)
                    ApplyToObject(ddb.Flyout, visited);
                break;

            case ButtonBase btn:
                if (btn.Content is string btnStr)
                    TranslateProperty(btn, "Content", () => btn.Content as string, v => btn.Content = v);
                else if (btn.Content != null)
                    ApplyToObject(btn.Content, visited);
                if (btn is Button b && b.Flyout != null)
                    ApplyToObject(b.Flyout, visited);
                break;

            case ContentControl cc:
                if (cc.Content is string ccStr)
                    TranslateProperty(cc, "Content", () => cc.Content as string, v => cc.Content = v);
                else if (cc.Content != null)
                    ApplyToObject(cc.Content, visited);
                break;

            case ContentPresenter cp:
                if (cp.Content != null)
                    ApplyToObject(cp.Content, visited);
                break;

            case Border border:
                if (border.Child != null)
                    ApplyToObject(border.Child, visited);
                break;

            case Panel panel:
                foreach (var child in panel.Children)
                    ApplyToObject(child, visited);
                break;

            case UserControl uc:
                if (uc.Content != null)
                    ApplyToObject(uc.Content, visited);
                break;
        }

        if (obj is FrameworkElement fe && fe.ContextFlyout != null)
        {
            ApplyToObject(fe.ContextFlyout, visited);
        }

        // Also walk visual children for UIElements (ScrollViewer, Pivot, etc.) — never call VisualTreeHelper on non-UIElement DependencyObjects!
        if (obj is UIElement visualRoot)
        {
            try
            {
                var count = VisualTreeHelper.GetChildrenCount(visualRoot);
                for (var i = 0; i < count; i++)
                {
                    var child = VisualTreeHelper.GetChild(visualRoot, i);
                    if (child != null)
                        ApplyToObject(child, visited);
                }
            }
            catch
            {
                // Ignore elements not yet in visual tree.
            }
        }
    }

    private static void TranslateProperty(object target, string propName, Func<string?> getter, Action<string> setter)
    {
        var map = BoundKeys.GetOrCreateValue(target);
        if (!map.TryGetValue(propName, out var key))
        {
            var current = getter();
            if (string.IsNullOrWhiteSpace(current))
                return;

            if (!TryLookupKey(current, out key))
                return;

            map[propName] = key;
        }

        var localized = _localization?.Get(key);
        if (!string.IsNullOrEmpty(localized) &&
            !string.Equals(localized, key, StringComparison.Ordinal) &&
            !string.Equals(getter(), localized, StringComparison.Ordinal))
        {
            setter(localized);
        }
    }

    private static bool TryLookupKey(string englishText, out string key)
    {
        var trimmed = englishText.Trim();
        if (EnglishToKey.TryGetValue(trimmed, out key!))
            return true;

        key = string.Empty;
        return false;
    }

    private static Dictionary<string, string> BuildEnglishToKeyMap()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            var set = UiStrings.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, true);
            if (set != null)
            {
                foreach (DictionaryEntry entry in set)
                {
                    if (entry.Key is string k && k.StartsWith("UI.", StringComparison.Ordinal) &&
                        entry.Value is string v && !string.IsNullOrWhiteSpace(v))
                    {
                        map.TryAdd(v.Trim(), k);
                    }
                }
            }
        }
        catch
        {
            // Fallback to empty map if resources cannot be enumerated.
        }

        // Extra UI aliases matching concise button labels and cards
        map.TryAdd("Color Picker", "UI.Settings.OpenColorPicker");
        map.TryAdd("Follow System Accent Color", "UI.Settings.FollowSystemAccent");
        map.TryAdd("Automatically synchronize with the Windows system accent color in real time.", "UI.Settings.FollowSystemAccentDesc");
        map.TryAdd("Customize accent color with instant 7-shade Fluent palette refresh (no restart required).", "UI.Settings.AccentColorDesc");
        map.TryAdd("Click any swatch to apply immediately.", "UI.Settings.FluentPresetsDesc");
        map.TryAdd("Custom Color & 7-Shade Ramp", "UI.Settings.CustomHex");
        map.TryAdd("Enter #RRGGBB or open the color picker to customize live.", "UI.Settings.CustomHexDesc");
        map.TryAdd("Interface language has been updated.", "UI.Settings.LanguageUpdatedMessage");
        map.TryAdd("System", "UI.Settings.FollowSystem");
        map.TryAdd("Open Feedback Form in Browser", "UI.Dialog.Feedback.OpenForm");
        map.TryAdd("Open GitHub Issues", "UI.Dialog.Feedback.OpenIssues");
        map.TryAdd("GitHub Issue", "UI.Dialog.Crash.ReportGithub");
        map.TryAdd("You can copy the diagnostic report below or open an issue on GitHub so this problem can be fixed.", "UI.Crash.Subtitle");
        map.TryAdd("Delete Selected Leftovers", "UI.Junk.RemoveSelected");
        map.TryAdd("Skip / Cancel", "UI.Junk.SkipCancel");
        map.TryAdd("Why?", "UI.Junk.Why");
        map.TryAdd("Application Properties", "UI.Properties.Header");
        map.TryAdd("Application:", "UI.Properties.ApplicationLabel");
        map.TryAdd("Unsaved list *", "UI.AdvFilter.UnsavedList");
        map.TryAdd("Export...", "UI.Common.Export");
        map.TryAdd("Application Status Color Legend", "UI.Legend.Title");
        map.TryAdd("Verified digital certificate", "UI.Legend.Verified");
        map.TryAdd("Unverified / unsigned executable", "UI.Legend.Unverified");
        map.TryAdd("Invalid / broken uninstaller entry", "UI.Legend.Invalid");
        map.TryAdd("Unregistered / orphan application", "UI.Legend.Unregistered");
        map.TryAdd("Microsoft Store App (AppX/MSIX)", "UI.Legend.StoreApp");
        map.TryAdd("Rename", "UI.Menu.Op.Rename");
        map.TryAdd("Take Ownership of Directory", "UI.Menu.Op.TakeOwnership");
        map.TryAdd("Uninstall Settings", "UI.Wizard.Step3Title");
        map.TryAdd("These applications appear closely related to your selection. Check any you also want to uninstall.", "UI.Wizard.Step0Subtitle");
        map.TryAdd("Close or terminate the running processes below to avoid file-lock errors during uninstallation.", "UI.Wizard.Step2Subtitle");
        map.TryAdd("Loading startup entries...", "UI.Startup.Loading");
        map.TryAdd("Choose Visible Columns (20 Available)", "UI.MainPage.ColumnsChooserTitle");
        map.TryAdd("Choose Visible Columns (21 Available)", "UI.MainPage.ColumnsChooserTitle");
        map.TryAdd("Open Manual (BCU_manual.html)", "UI.Menu.Help.Manual");
        map.TryAdd("Display Name", "UI.Column.DisplayName");
        map.TryAdd("Select None", "UI.Toolbar.SelectNone");
        map.TryAdd("All remaining uninstallers are quiet or automated and require no further input.", "UI.Dialog.WalkAway.Message");
        map.TryAdd("Close running applications before proceeding", "UI.RunningProc.HeaderTitle");
        map.TryAdd("These processes are currently using files belonging to the target application(s).", "UI.RunningProc.Message");
        map.TryAdd("Checked items will be permanently removed from disk. Uncheck anything you want to keep.", "UI.Universal.SelectToDelete");
        map.TryAdd("Click or drag to pick any open application window", "UI.Target.PickWindowDesc");
        map.TryAdd("Your feedback helps improve detection accuracy, leftover rules, and Windows 11 support.", "UI.Dialog.Feedback.Body");
        map.TryAdd("Acrylic (Base)", "UI.Settings.Acrylic");
        map.TryAdd("Enjoy native Mica/Acrylic materials, customizable live accent colors, Segoe UI Variable typography, and full feature parity.", "UI.Dialog.About.Description");

        return map;
    }
}
