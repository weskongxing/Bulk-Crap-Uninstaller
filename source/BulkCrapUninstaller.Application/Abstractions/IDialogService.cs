using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace BulkCrapUninstaller.Application.Abstractions
{
    public enum DialogResultChoice
    {
        None = 0,
        Yes,
        No,
        Ok,
        Cancel
    }

    public enum DialogSeverity
    {
        Information,
        Warning,
        Error,
        Question
    }

    public interface IDialogService
    {
        Task ShowInfoAsync(string title, string message, string? details = null);
        Task ShowWarningAsync(string title, string message, string? details = null);
        Task ShowErrorAsync(string title, string message, string? details = null);
        Task ShowExceptionAsync(Exception exception, string? context = null);
        Task ShowCrashReportAsync(Exception exception);

        Task<bool> ConfirmAsync(string title, string message, string? details = null, string? primaryButtonText = null, string? closeButtonText = null, DialogSeverity severity = DialogSeverity.Question);
        Task<DialogResultChoice> ConfirmYesNoCancelAsync(string title, string message, string? details = null, string? yesText = null, string? noText = null, string? cancelText = null, DialogSeverity severity = DialogSeverity.Question);
        Task<string?> PromptTextAsync(string title, string description, string initialValue = "", string? okText = null, string? cancelText = null);

        // Domain-specific dialogs matching legacy MessageBoxes.cs
        Task<DialogResultChoice> ShowProtectedItemsWarningAsync(IReadOnlyList<string> protectedNames);
        Task<bool> ConfirmLowConfidenceJunkAsync();
        Task<bool> ConfirmRetryFailedQuietAsLoudAsync(IReadOnlyList<string> failedAppNames);
        Task<bool> ConfirmLookForJunkAsync();
        Task<bool> ConfirmDeleteRegistryKeysAsync(IReadOnlyList<string> appNames);
        Task<DialogResultChoice> ConfirmBackupLeftoversAsync();
        Task<bool> ConfirmContinueAfterBackupFailuresAsync(IReadOnlyList<string> failedItems);
        Task<bool> ConfirmCreateRestorePointAsync(int appCount);
        Task<bool> ConfirmContinueAfterRestorePointErrorAsync(string errorMessage);
        Task<bool> ConfirmStopUninstallTaskAsync();
        Task<bool> ConfirmSelfUninstallAsync();
        Task<bool> ConfirmOpenMultipleItemsAsync(string title, string message, int count);
        Task<bool> ConfirmUpdateDownloadAsync(Version latestVersion);
        Task ShowCanWalkAwayInfoAsync();
        Task ShowJunkConfidenceDetailsAsync(int rawConfidence, string positives, string negatives);
    }
}
