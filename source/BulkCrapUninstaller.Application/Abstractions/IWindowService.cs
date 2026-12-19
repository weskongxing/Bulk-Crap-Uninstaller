using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UninstallTools;
using UninstallTools.Junk.Containers;
using UninstallTools.Startup;
using UninstallTools.Uninstaller;

namespace BulkCrapUninstaller.Application.Abstractions
{
    public interface IWindowService
    {
        void SetMainWindowVisible(bool visible);
        void ActivateMainWindow();
        void CloseMainWindow();

        Task<IReadOnlyList<BulkUninstallEntry>?> ShowUninstallWizardAsync(
            IReadOnlyList<ApplicationUninstallerEntry> selectedApps,
            IReadOnlyList<ApplicationUninstallerEntry> allApps,
            bool quiet);

        Task ShowUninstallProgressAsync(
            BulkUninstallTask task,
            Func<IEnumerable<ApplicationUninstallerEntry>, Task<bool>> manualUninstallCallback);

        Task<IReadOnlyList<IJunkResult>?> ShowJunkRemoveAsync(IReadOnlyList<IJunkResult> junkItems);

        Task<IReadOnlyList<StartupEntryBase>?> ShowStartupManagerAsync();

        Task ShowPropertiesAsync(IReadOnlyList<ApplicationUninstallerEntry> entries);

        Task ShowSettingsAsync(int initialTabIndex = 0);

        Task ShowFirstStartWizardAsync(bool canCancel);

        Task<IReadOnlyList<string>?> ShowTargetWindowAsync();

        Task ShowAdvancedClipboardCopyAsync(IReadOnlyList<ApplicationUninstallerEntry> entries);

        Task<string?> ShowCustomNoteDialogAsync(string title, string existingNote);

        Task<bool> ShowRunningProcessesWaiterAsync(IReadOnlyList<int> processIds, bool doNotKillSteam);

        Task ShowAboutDialogAsync();
        Task ShowFeedbackDialogAsync(bool isNag = false);
        Task ShowNewsDialogAsync();
        Task ShowDebugWindowAsync();
    }
}
