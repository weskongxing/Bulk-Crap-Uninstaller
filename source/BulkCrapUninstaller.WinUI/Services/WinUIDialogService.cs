using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.WinUI.Helpers;
using BulkCrapUninstaller.WinUI.Views.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BulkCrapUninstaller.WinUI.Services;

/// <summary>
/// Thread-safe Fluent ContentDialog service implementing every confirmation, prompt,
/// domain-specific warning (matching legacy MessageBoxes.cs), and crash report dialog.
/// Serializes ContentDialog displays via WindowRegistry.DialogGate so concurrent calls never collide.
/// </summary>
public sealed class WinUIDialogService : IDialogService
{
    private readonly WindowRegistry _windowRegistry;
    private readonly ILocalizationService _localization;

    public WinUIDialogService(WindowRegistry windowRegistry, ILocalizationService localization)
    {
        _windowRegistry = windowRegistry;
        _localization = localization;
    }

    private string T(string key, string fallback) => _localization.Get(key, fallback);

    private string Fmt(string key, string fallback, params object[] args)
    {
        try { return string.Format(T(key, fallback), args); }
        catch { return string.Format(fallback, args); }
    }

    public Task ShowInfoAsync(string title, string message, string? details = null)
        => ShowSimpleDialogAsync(title, message, details, T("UI.Common.Ok", "OK"), null, null, DialogSeverity.Information);

    public Task ShowWarningAsync(string title, string message, string? details = null)
        => ShowSimpleDialogAsync(title, message, details, T("UI.Common.Ok", "OK"), null, null, DialogSeverity.Warning);

    public Task ShowErrorAsync(string title, string message, string? details = null)
        => ShowSimpleDialogAsync(title, message, details, T("UI.Common.Ok", "OK"), null, null, DialogSeverity.Error);

    public Task ShowExceptionAsync(Exception exception, string? context = null)
    {
        var title = string.IsNullOrWhiteSpace(context) ? T("UI.Dialog.Common.ErrorTitle", "Error") : context;
        return ShowSimpleDialogAsync(title, exception.Message, exception.ToString(), T("UI.Common.Ok", "OK"), null, null, DialogSeverity.Error);
    }

    public async Task ShowCrashReportAsync(Exception exception)
    {
        await RunDialogOnUiThreadAsync(async xamlRoot =>
        {
            var dialog = new CrashReportDialog(exception);
            Helpers.ContentDialogHelper.Prepare(dialog, xamlRoot);
            await dialog.ShowAsync();
            return DialogResultChoice.Ok;
        });
    }

    public async Task<bool> ConfirmAsync(
        string title,
        string message,
        string? details = null,
        string? primaryButtonText = null,
        string? closeButtonText = null,
        DialogSeverity severity = DialogSeverity.Question)
    {
        var choice = await ShowSimpleDialogAsync(
            title,
            message,
            details,
            primaryButtonText ?? T("UI.Common.Yes", "Yes"),
            null,
            closeButtonText ?? T("UI.Common.Cancel", "Cancel"),
            severity);

        return choice is DialogResultChoice.Yes or DialogResultChoice.Ok;
    }

    public Task<DialogResultChoice> ConfirmYesNoCancelAsync(
        string title,
        string message,
        string? details = null,
        string? yesText = null,
        string? noText = null,
        string? cancelText = null,
        DialogSeverity severity = DialogSeverity.Question)
    {
        return ShowSimpleDialogAsync(
            title,
            message,
            details,
            yesText ?? T("UI.Common.Yes", "Yes"),
            noText ?? T("UI.Common.No", "No"),
            cancelText ?? T("UI.Common.Cancel", "Cancel"),
            severity);
    }

    public Task<string?> PromptTextAsync(
        string title,
        string description,
        string initialValue = "",
        string? okText = null,
        string? cancelText = null)
    {
        return RunDialogOnUiThreadAsync<string?>(async xamlRoot =>
        {
            var textBox = new TextBox
            {
                Text = initialValue ?? string.Empty,
                AcceptsReturn = false
            };
            textBox.SelectAll();

            var panel = new StackPanel { Spacing = 8, MinWidth = 380 };
            if (!string.IsNullOrWhiteSpace(description))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = description,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            panel.Children.Add(textBox);

            var dialog = new ContentDialog
            {
                Title = title,
                Content = panel,
                PrimaryButtonText = okText ?? T("UI.Common.Ok", "OK"),
                CloseButtonText = cancelText ?? T("UI.Common.Cancel", "Cancel"),
                DefaultButton = ContentDialogButton.Primary
            };
            ContentDialogHelper.Prepare(dialog, xamlRoot);

            var res = await dialog.ShowAsync();
            return res == ContentDialogResult.Primary ? textBox.Text : null;
        });
    }

    public Task<DialogResultChoice> ShowProtectedItemsWarningAsync(IReadOnlyList<string> protectedNames)
    {
        var list = string.Join(Environment.NewLine, protectedNames.Select(n => $"• {n}"));
        return ConfirmYesNoCancelAsync(
            T("UI.Dialog.ProtectedItems.Title", "Protected Applications Selected"),
            Fmt("UI.Dialog.ProtectedItems.MessageFormat", "You selected {0} protected application(s). Removing protected system items may cause instability.", protectedNames.Count),
            list,
            T("UI.Dialog.ProtectedItems.ExcludeBtn", "Exclude Protected"),
            T("UI.Dialog.ProtectedItems.KeepBtn", "Keep Protected"),
            T("UI.Common.Cancel", "Cancel"),
            DialogSeverity.Warning);
    }

    public Task<bool> ConfirmLowConfidenceJunkAsync()
        => ConfirmAsync(
            T("UI.Dialog.LowConfidence.Title", "Show Low-Confidence Leftovers?"),
            T("UI.Dialog.LowConfidence.Message", "Low-confidence items have a higher chance of being false positives or belonging to other installed programs. Review every item carefully before deleting."),
            primaryButtonText: T("UI.Dialog.LowConfidence.ShowBtn", "Show Low Confidence"),
            closeButtonText: T("UI.Dialog.LowConfidence.KeepHiddenBtn", "Keep Hidden"),
            severity: DialogSeverity.Warning);

    public Task<bool> ConfirmRetryFailedQuietAsLoudAsync(IReadOnlyList<string> failedAppNames)
    {
        var details = string.Join(Environment.NewLine, failedAppNames.Select(n => $"• {n}"));
        return ConfirmAsync(
            T("UI.Dialog.RetryQuiet.Title", "Retry Failed Quiet Uninstalls?"),
            Fmt("UI.Dialog.RetryQuiet.MessageFormat", "{0} quiet uninstaller(s) failed or did not finish cleanly. Would you like to retry them interactively (loud mode)?", failedAppNames.Count),
            details,
            T("UI.Dialog.RetryQuiet.RetryBtn", "Retry Interactively"),
            T("UI.Common.Skip", "Skip"),
            DialogSeverity.Warning);
    }

    public Task<bool> ConfirmLookForJunkAsync()
        => ConfirmAsync(
            T("UI.Dialog.ScanLeftovers.Title", "Scan for Leftovers?"),
            T("UI.Dialog.ScanLeftovers.Message", "Uninstallation finished. Would you like to scan for leftover files, folders, and registry keys?"),
            primaryButtonText: T("UI.Dialog.ScanLeftovers.ScanBtn", "Scan Leftovers"),
            closeButtonText: T("UI.Common.Skip", "Skip"),
            severity: DialogSeverity.Question);

    public Task<bool> ConfirmDeleteRegistryKeysAsync(IReadOnlyList<string> appNames)
    {
        var details = string.Join(Environment.NewLine, appNames.Select(n => $"• {n}"));
        return ConfirmAsync(
            T("UI.Dialog.DeleteRegKeys.Title", "Delete Registry Entries?"),
            Fmt("UI.Dialog.DeleteRegKeys.MessageFormat", "This removes only the uninstaller registry entry for {0} item(s) without running their uninstallers. Continue?", appNames.Count),
            details,
            T("UI.Dialog.DeleteRegKeys.DeleteBtn", "Delete Keys"),
            T("UI.Common.Cancel", "Cancel"),
            DialogSeverity.Warning);
    }

    public Task<DialogResultChoice> ConfirmBackupLeftoversAsync()
        => ConfirmYesNoCancelAsync(
            T("UI.Dialog.BackupLeftovers.Title", "Back Up Leftovers Before Deletion?"),
            T("UI.Dialog.BackupLeftovers.Message", "Would you like to create a compressed NTFS backup of the selected leftovers before deleting them?"),
            null,
            T("UI.Dialog.BackupLeftovers.BackupBtn", "Back Up & Delete"),
            T("UI.Dialog.BackupLeftovers.DeleteDirectBtn", "Delete Directly"),
            T("UI.Common.Cancel", "Cancel"),
            DialogSeverity.Question);

    public Task<bool> ConfirmContinueAfterBackupFailuresAsync(IReadOnlyList<string> failedItems)
    {
        var details = string.Join(Environment.NewLine, failedItems.Select(n => $"• {n}"));
        return ConfirmAsync(
            T("UI.Dialog.BackupFailed.Title", "Some Backups Failed"),
            Fmt("UI.Dialog.BackupFailed.MessageFormat", "{0} leftover item(s) could not be backed up. Continue deleting anyway?", failedItems.Count),
            details,
            T("UI.Dialog.BackupFailed.ContinueBtn", "Continue Deleting"),
            T("UI.Common.Abort", "Abort"),
            DialogSeverity.Warning);
    }

    public Task<bool> ConfirmCreateRestorePointAsync(int appCount)
        => ConfirmAsync(
            T("UI.Dialog.RestorePoint.Title", "Create System Restore Point?"),
            Fmt("UI.Dialog.RestorePoint.MessageFormat", "Would you like to create a Windows System Restore Point before uninstalling {0} application(s)?", appCount),
            primaryButtonText: T("UI.Dialog.RestorePoint.CreateBtn", "Create Restore Point"),
            closeButtonText: T("UI.Common.Skip", "Skip"),
            severity: DialogSeverity.Question);

    public Task<bool> ConfirmContinueAfterRestorePointErrorAsync(string errorMessage)
        => ConfirmAsync(
            T("UI.Dialog.RestorePointFailed.Title", "Restore Point Creation Failed"),
            T("UI.Dialog.RestorePointFailed.Message", "Failed to create a System Restore Point. Do you want to continue uninstalling anyway?"),
            errorMessage,
            T("UI.Dialog.RestorePointFailed.ContinueBtn", "Continue Anyway"),
            T("UI.Common.Cancel", "Cancel"),
            DialogSeverity.Warning);

    public Task<bool> ConfirmStopUninstallTaskAsync()
        => ConfirmAsync(
            T("UI.Dialog.StopTask.Title", "Abort Uninstall Queue?"),
            T("UI.Dialog.StopTask.Message", "Are you sure you want to stop the running uninstallation queue? Currently running installers may still need to finish."),
            primaryButtonText: T("UI.Dialog.StopTask.AbortBtn", "Abort Queue"),
            closeButtonText: T("UI.Dialog.StopTask.KeepRunningBtn", "Keep Running"),
            severity: DialogSeverity.Warning);

    public Task<bool> ConfirmSelfUninstallAsync()
        => ConfirmAsync(
            T("UI.Dialog.SelfUninstall.Title", "Uninstall Fluent Uninstaller?"),
            T("UI.Dialog.SelfUninstall.Message", "Are you sure you want to uninstall Fluent Uninstaller itself?"),
            primaryButtonText: T("UI.Dialog.SelfUninstall.ConfirmBtn", "Uninstall FU"),
            closeButtonText: T("UI.Common.Cancel", "Cancel"),
            severity: DialogSeverity.Warning);

    public Task<bool> ConfirmOpenMultipleItemsAsync(string title, string message, int count)
        => ConfirmAsync(
            title,
            Fmt("UI.Dialog.OpenMultiple.MessageFormat", "{0} ({1} items)", message, count),
            primaryButtonText: T("UI.Dialog.OpenMultiple.OpenAllBtn", "Open All"),
            closeButtonText: T("UI.Common.Cancel", "Cancel"),
            severity: DialogSeverity.Warning);

    public Task<bool> ConfirmUpdateDownloadAsync(Version latestVersion)
        => ConfirmAsync(
            T("UI.Dialog.UpdateDownload.Title", "Update Available"),
            Fmt("UI.Dialog.UpdateDownload.MessageFormat", "A newer version of Fluent Uninstaller (v{0}) is available. Open the download page?", latestVersion),
            primaryButtonText: T("UI.Dialog.UpdateDownload.OpenBtn", "Download"),
            closeButtonText: T("UI.Dialog.UpdateDownload.LaterBtn", "Later"),
            severity: DialogSeverity.Information);

    public Task ShowCanWalkAwayInfoAsync()
        => ShowInfoAsync(
            T("UI.Dialog.WalkAway.Title", "You Can Walk Away"),
            T("UI.Dialog.WalkAway.Message", "All remaining uninstallers in the queue are running quietly or automatically. You can safely leave your PC unattended until they finish."));

    public Task ShowJunkConfidenceDetailsAsync(int rawConfidence, string positives, string negatives)
    {
        var noneText = T("UI.Dialog.JunkBreakdown.None", "(none)");
        var rawLine = Fmt("UI.Dialog.JunkBreakdown.RawScoreFormat", "Raw Confidence Score: {0}", rawConfidence);
        var posHeader = T("UI.Dialog.JunkBreakdown.Positives", "Positive Signals:");
        var negHeader = T("UI.Dialog.JunkBreakdown.Negatives", "Negative Signals:");
        var details = $"{rawLine}\n\n{posHeader}\n{(string.IsNullOrWhiteSpace(positives) ? noneText : positives)}\n\n{negHeader}\n{(string.IsNullOrWhiteSpace(negatives) ? noneText : negatives)}";
        return ShowInfoAsync(
            T("UI.Dialog.JunkBreakdown.Title", "Leftover Confidence Breakdown"),
            Fmt("UI.Dialog.JunkBreakdown.TotalFormat", "Total confidence score: {0}", rawConfidence),
            details);
    }

    private Task<DialogResultChoice> ShowSimpleDialogAsync(
        string title,
        string message,
        string? details,
        string? primaryText,
        string? secondaryText,
        string? closeText,
        DialogSeverity severity)
    {
        return RunDialogOnUiThreadAsync(async xamlRoot =>
        {
            var stack = new StackPanel { Spacing = 10, MinWidth = 380, MaxWidth = 520 };

            if (severity is DialogSeverity.Warning or DialogSeverity.Error)
            {
                stack.Children.Add(new InfoBar
                {
                    IsOpen = true,
                    IsClosable = false,
                    Severity = severity == DialogSeverity.Error ? InfoBarSeverity.Error : InfoBarSeverity.Warning,
                    Message = message
                });
            }
            else
            {
                stack.Children.Add(new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            if (!string.IsNullOrWhiteSpace(details))
            {
                var detailsText = new TextBlock
                {
                    Text = details,
                    IsTextSelectionEnabled = true,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0)
                };
                if (Microsoft.UI.Xaml.Application.Current?.Resources.TryGetValue(
                        "TextFillColorSecondaryBrush", out var secObj) == true &&
                    secObj is Microsoft.UI.Xaml.Media.Brush secBrush)
                {
                    detailsText.Foreground = secBrush;
                }

                stack.Children.Add(new ScrollViewer
                {
                    Content = detailsText,
                    MaxHeight = 220,
                    Padding = new Thickness(0),
                    HorizontalScrollMode = ScrollMode.Disabled,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                });
            }

            var dialog = new ContentDialog
            {
                Title = title,
                Content = stack,
                PrimaryButtonText = primaryText ?? string.Empty,
                SecondaryButtonText = secondaryText ?? string.Empty,
                CloseButtonText = closeText ?? string.Empty,
                DefaultButton = !string.IsNullOrEmpty(primaryText)
                    ? ContentDialogButton.Primary
                    : ContentDialogButton.Close
            };
            Helpers.ContentDialogHelper.Prepare(dialog, xamlRoot);

            var okLabel = T("UI.Common.Ok", "OK");
            var res = await dialog.ShowAsync();
            return res switch
            {
                ContentDialogResult.Primary => string.Equals(primaryText, "OK", StringComparison.OrdinalIgnoreCase) ||
                                               string.Equals(primaryText, okLabel, StringComparison.OrdinalIgnoreCase)
                    ? DialogResultChoice.Ok
                    : DialogResultChoice.Yes,
                ContentDialogResult.Secondary => DialogResultChoice.No,
                _ => DialogResultChoice.Cancel
            };
        });
    }

    private async Task<T> RunDialogOnUiThreadAsync<T>(Func<XamlRoot, Task<T>> showAsync)
    {
        var dispatcher = _windowRegistry.UiDispatcher
            ?? (_windowRegistry.GetActiveWindow() ?? _windowRegistry.GetMainWindow())?.DispatcherQueue;
        if (dispatcher == null)
            return default!;

        async Task<T> ExecuteSerializedOnUiThreadAsync()
        {
            var window = _windowRegistry.GetActiveWindow() ?? _windowRegistry.GetMainWindow();
            Helpers.ContentDialogHelper.EnsureHostWindowVisible(window);
            var root = _windowRegistry.TryGetXamlRoot(window) ?? _windowRegistry.GetActiveXamlRoot();
            if (root == null) return default!;

            var gate = _windowRegistry.GetDialogGate(root);
            await gate.WaitAsync();
            try
            {
                root = _windowRegistry.TryGetXamlRoot(window) ?? _windowRegistry.GetActiveXamlRoot();
                if (root == null) return default!;
                return await showAsync(root);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[WinUIDialogService] " + ex);
                return default!;
            }
            finally
            {
                gate.Release();
            }
        }

        if (dispatcher.HasThreadAccess)
        {
            return await ExecuteSerializedOnUiThreadAsync();
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        async void RunCore()
        {
            try
            {
                var result = await ExecuteSerializedOnUiThreadAsync();
                tcs.TrySetResult(result);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[WinUIDialogService] " + ex);
                tcs.TrySetResult(default!);
            }
        }

        if (!dispatcher.TryEnqueue(RunCore))
        {
            var mainDq = _windowRegistry.GetMainWindow()?.DispatcherQueue;
            if (mainDq == null || !mainDq.TryEnqueue(RunCore))
                return default!;
        }

        return await tcs.Task;
    }
}
