using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Resources;
using Klocman;
using Klocman.Extensions;
using Klocman.IO;
using Klocman.Tools;
using UninstallTools;
using UninstallTools.Factory;
using UninstallTools.Factory.InfoAdders;
using UninstallTools.Junk.Containers;
using UninstallTools.Uninstaller;

namespace BulkCrapUninstaller.Application.Services
{
    public interface IUninstallWorkflowService
    {
        object PublicUninstallLock { get; }
        bool IsUninstallRunning { get; }

        Task<bool> RunBulkUninstallAsync(
            IEnumerable<ApplicationUninstallerEntry> selectedUninstallers,
            IEnumerable<ApplicationUninstallerEntry> allUninstallers,
            bool quiet);

        Task<bool> RunManualUninstallAsync(
            IEnumerable<ApplicationUninstallerEntry> selectedUninstallers,
            IEnumerable<ApplicationUninstallerEntry> allUninstallers);

        Task<bool> RunMsiUninstallAsync(
            MsiUninstallModes mode,
            IEnumerable<ApplicationUninstallerEntry> selectedUninstallers);

        Task<bool> RunModifyAsync(IEnumerable<ApplicationUninstallerEntry> selectedUninstallers);

        Task<bool> RunProgramFilesCleanupAsync(IEnumerable<ApplicationUninstallerEntry> allUninstallers);

        Task<bool> RunUninstallFromDirectoryAsync(IEnumerable<ApplicationUninstallerEntry> allUninstallers);

        Task<IReadOnlyList<ApplicationUninstallerEntry>> ResolveAppsFromDirectoriesAsync(
            IEnumerable<ApplicationUninstallerEntry> allUninstallers,
            IEnumerable<DirectoryInfo> directories);

        Task<bool> BeginSystemRestoreAsync(int appCount, bool askUser = true);
        void EndSystemRestore();
        void CancelSystemRestore();

        Task RunExternalCommandsAsync(string commands, IProgressReporter? progress = null);

        Task<bool> AskToSelfUninstallAsync();

        Task<bool> SearchForAndRemoveJunkAsync(
            IEnumerable<ApplicationUninstallerEntry> targetUninstallers,
            IEnumerable<ApplicationUninstallerEntry> allUninstallers);

        event EventHandler<bool>? ApplicationLockChanged;
        event EventHandler? ListRefreshRequested;
        event EventHandler<IReadOnlyList<ApplicationUninstallerEntry>>? EntriesUninstalled;
    }

    public sealed class UninstallWorkflowService : IUninstallWorkflowService
    {
        private readonly AppSettings _settings;
        private readonly IDialogService _dialogService;
        private readonly IProgressService _progressService;
        private readonly IWindowService _windowService;
        private readonly IFilePickerService _filePickerService;
        private readonly IProcessLauncher _processLauncher;
        private readonly IProcessInspectorService _processInspector;
        private readonly IJunkCleanupService _junkCleanupService;
        private readonly SemaphoreSlim _uninstallLock = new(1, 1);

        private long _currentRestoreId = long.MinValue;
        private int _isRunningFlag;

        public UninstallWorkflowService(
            AppSettings settings,
            IDialogService dialogService,
            IProgressService progressService,
            IWindowService windowService,
            IFilePickerService filePickerService,
            IProcessLauncher processLauncher,
            IProcessInspectorService processInspector,
            IJunkCleanupService junkCleanupService)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _progressService = progressService ?? throw new ArgumentNullException(nameof(progressService));
            _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
            _filePickerService = filePickerService ?? throw new ArgumentNullException(nameof(filePickerService));
            _processLauncher = processLauncher ?? throw new ArgumentNullException(nameof(processLauncher));
            _processInspector = processInspector ?? throw new ArgumentNullException(nameof(processInspector));
            _junkCleanupService = junkCleanupService ?? throw new ArgumentNullException(nameof(junkCleanupService));
        }

        public object PublicUninstallLock { get; } = new();
        public bool IsUninstallRunning => Volatile.Read(ref _isRunningFlag) != 0;

        public event EventHandler<bool>? ApplicationLockChanged;
        public event EventHandler? ListRefreshRequested;
        public event EventHandler<IReadOnlyList<ApplicationUninstallerEntry>>? EntriesUninstalled;

        /// <summary>
        /// 100% original multi-factor heuristic sorting algorithm from legacy AppUninstaller.SortIntelligently.
        /// </summary>
        public static IEnumerable<T> SortIntelligently<T>(IEnumerable<T> entries, Func<T, BulkUninstallEntry> entryGetter)
        {
            return from x in entries
                   let item = entryGetter(x)
                   orderby
                       // For safety always run simple deletes last so that actual uninstallers have a chance to run
                       item.UninstallerEntry.UninstallerKind == UninstallerType.SimpleDelete ascending,
                       // Always run loud first so later user can have some time to watch cat pics
                       item.IsSilentPossible ascending,
                       // Updates usually get uninstalled by their parent uninstallers
                       item.UninstallerEntry.IsUpdate ascending,
                       // SysCmps and Protected usually get uninstalled by their parent, user-visible uninstallers
                       item.UninstallerEntry.SystemComponent ascending,
                       item.UninstallerEntry.IsProtected ascending,
                       // Calculate number of digits (Floor of Log10 + 1) and divide it by 4 to create buckets of sizes
                       Math.Round(Math.Floor(Math.Log10(item.UninstallerEntry.EstimatedSize.GetKbSize(true)) + 1) / 4) descending,
                       // Prioritize Msi uninstallers because they tend to take the longest
                       item.UninstallerEntry.UninstallerKind == UninstallerType.Msiexec descending,
                       // Final sorting to get things deterministic
                       item.UninstallerEntry.EstimatedSize.GetKbSize(true) descending
                   select x;
        }

        public static IEnumerable<BulkUninstallEntry> SortIntelligently(IEnumerable<BulkUninstallEntry> taskEntries)
            => SortIntelligently(taskEntries, entry => entry);

        public async Task<bool> RunBulkUninstallAsync(
            IEnumerable<ApplicationUninstallerEntry> selectedUninstallers,
            IEnumerable<ApplicationUninstallerEntry> allUninstallers,
            bool quiet)
        {
            if (!await TryAcquireLockAsync().ConfigureAwait(false))
                return false;

            var listRefreshNeeded = false;

            try
            {
                var targetList = selectedUninstallers.ToList();
                var allList = allUninstallers.ToList();

                if (!_settings.AdvancedDisableProtection)
                {
                    var protectedTargets = targetList.Where(x => x.IsProtected).ToList();
                    if (protectedTargets.Count > 0)
                    {
                        var choice = await _dialogService.ShowProtectedItemsWarningAsync(
                            protectedTargets.Select(x => x.DisplayName).ToList()).ConfigureAwait(false);
                        if (choice == DialogResultChoice.Cancel)
                            return false;

                        foreach (var p in protectedTargets)
                            targetList.Remove(p);
                    }
                }

                if (targetList.Count == 0)
                {
                    await _dialogService.ShowInfoAsync(
                        Localisable.MessageBoxes_NoUninstallersSelectedInfo_Title,
                        Localisable.MessageBoxes_NoUninstallersSelectedInfo_Message).ConfigureAwait(false);
                    return false;
                }

                ApplicationLockChanged?.Invoke(this, true);

                var taskEntries = await _windowService.ShowUninstallWizardAsync(targetList, allList, quiet).ConfigureAwait(false);
                if (taskEntries == null || taskEntries.Count == 0)
                {
                    CancelSystemRestore();
                    return false;
                }

                _windowService.SetMainWindowVisible(false);
                listRefreshNeeded = true;

                if (_settings.MessagesRestorePoints != YesNoAsk.No)
                {
                    try
                    {
                        await BeginSystemRestoreAsync(taskEntries.Count, _settings.MessagesRestorePoints == YesNoAsk.Ask).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false);
                    }
                }

                if (_settings.ExternalEnable && _settings.ExternalPreCommands.IsNotEmpty())
                {
                    await _progressService.RunWithProgressAsync(
                        Localisable.LoadingDialogTitlePreUninstallCommands,
                        reporter => RunExternalCommandsAsync(_settings.ExternalPreCommands, reporter),
                        canCancel: false).ConfigureAwait(false);
                }

                var config = new BulkUninstallConfiguration(
                    _settings.AdvancedDisableProtection,
                    quiet,
                    _settings.AdvancedSimulate,
                    _settings.QuietAutoKillStuck,
                    _settings.QuietRetryFailedOnce);

                var status = UninstallManager.CreateBulkUninstallTask(taskEntries.ToList(), config);
                status.OneLoudLimit = _settings.UninstallConcurrentOneLoud;
                status.ConcurrentUninstallerCount = _settings.UninstallConcurrency
                    ? Math.Max(1, _settings.UninstallConcurrentMaxCount)
                    : 1;
                status.Start();

                await _windowService.ShowUninstallProgressAsync(
                    status,
                    entries => SearchForAndRemoveJunkAsync(entries, allList)).ConfigureAwait(false);

                var junkTargets = status.AllUninstallersList
                    .Where(e => e.CurrentStatus == UninstallStatus.Completed
                             || e.CurrentStatus == UninstallStatus.Invalid
                             || (e.CurrentStatus == UninstallStatus.Skipped && !e.UninstallerEntry.RegKeyStillExists()))
                    .Select(e => e.UninstallerEntry)
                    .ToList();

                // Immediately prune uninstalled entries from the visible list BEFORE MainWindow becomes
                // visible again for junk confirmation/review, so the user never sees a stale uninstalled app
                // sitting in MainWindow while JunkRemoveWindow is open (full authoritative rescan still runs in finally).
                if (!_settings.AdvancedSimulate && junkTargets.Count > 0)
                {
                    EntriesUninstalled?.Invoke(this, junkTargets);
                }

                // Restore MainWindow visibility BEFORE showing ConfirmLookForJunkAsync / ProgressOverlayDialog
                // so WinUI never attempts to display a ContentDialog on a hidden Window.
                _windowService.SetMainWindowVisible(true);

                var shouldLookForJunk = _settings.MessagesRemoveJunk == YesNoAsk.Yes
                    || (_settings.MessagesRemoveJunk == YesNoAsk.Ask && await _dialogService.ConfirmLookForJunkAsync().ConfigureAwait(false));

                if (shouldLookForJunk && junkTargets.Count > 0)
                {
                    await SearchForAndRemoveJunkAsync(junkTargets, allList).ConfigureAwait(false);
                }

                if (_settings.ExternalEnable && _settings.ExternalPostCommands.IsNotEmpty())
                {
                    await _progressService.RunWithProgressAsync(
                        Localisable.LoadingDialogTitlePostUninstallCommands,
                        reporter => RunExternalCommandsAsync(_settings.ExternalPostCommands, reporter),
                        canCancel: false).ConfigureAwait(false);
                }

                return true;
            }
            finally
            {
                EndSystemRestore();
                ReleaseLock();
                ApplicationLockChanged?.Invoke(this, false);
                _windowService.SetMainWindowVisible(true);
                if (listRefreshNeeded)
                    ListRefreshRequested?.Invoke(this, EventArgs.Empty);
            }
        }

        public async Task<bool> RunManualUninstallAsync(
            IEnumerable<ApplicationUninstallerEntry> selectedUninstallers,
            IEnumerable<ApplicationUninstallerEntry> allUninstallers)
        {
            if (!await TryAcquireLockAsync().ConfigureAwait(false))
                return false;

            var listRefreshNeeded = false;
            try
            {
                var items = selectedUninstallers.ToList();
                var allList = allUninstallers.ToList();

                if (!_settings.AdvancedDisableProtection)
                {
                    var protectedItems = items.Where(x => x.IsProtected).ToList();
                    if (protectedItems.Count > 0)
                    {
                        var choice = await _dialogService.ShowProtectedItemsWarningAsync(
                            protectedItems.Select(x => x.DisplayName).ToList()).ConfigureAwait(false);
                        if (choice == DialogResultChoice.Cancel)
                            return false;

                        foreach (var p in protectedItems)
                            items.Remove(p);
                    }
                }

                if (items.Count == 0)
                {
                    await _dialogService.ShowInfoAsync(
                        Localisable.MessageBoxes_NoUninstallersSelectedInfo_Title,
                        Localisable.MessageBoxes_NoUninstallersSelectedInfo_Message).ConfigureAwait(false);
                    return false;
                }

                ApplicationLockChanged?.Invoke(this, true);
                listRefreshNeeded = await SearchForAndRemoveJunkAsync(items, allList).ConfigureAwait(false);
                return listRefreshNeeded;
            }
            finally
            {
                ReleaseLock();
                ApplicationLockChanged?.Invoke(this, false);
                if (listRefreshNeeded)
                    ListRefreshRequested?.Invoke(this, EventArgs.Empty);
            }
        }

        public async Task<bool> SearchForAndRemoveJunkAsync(
            IEnumerable<ApplicationUninstallerEntry> targetUninstallers,
            IEnumerable<ApplicationUninstallerEntry> allUninstallers)
        {
            IReadOnlyList<IJunkResult> junk = Array.Empty<IJunkResult>();

            var error = await _progressService.RunWithProgressAsync(
                Localisable.LoadingDialogTitleLookingForJunk,
                async reporter =>
                {
                    junk = await _junkCleanupService.FindJunkAsync(targetUninstallers, allUninstallers, reporter).ConfigureAwait(false);
                }).ConfigureAwait(false);

            if (error != null)
            {
                if (error is not OperationCanceledException)
                    await _dialogService.ShowExceptionAsync(error).ConfigureAwait(false);
                return false;
            }

            return await ShowJunkReviewAndDeleteAsync(junk).ConfigureAwait(false);
        }

        private async Task<bool> ShowJunkReviewAndDeleteAsync(IReadOnlyList<IJunkResult> junk)
        {
            if (!_junkCleanupService.HasDisplayableJunk(junk))
            {
                await _dialogService.ShowInfoAsync(
                    Localisable.MessageBoxes_Title_Junk_Leftover_removal,
                    Localisable.MessageBoxes_NoJunkFoundInfo_Message).ConfigureAwait(false);
                return false;
            }

            var selectedJunk = await _windowService.ShowJunkRemoveAsync(junk).ConfigureAwait(false);
            if (selectedJunk == null || selectedJunk.Count == 0)
                return false;

            var relatedPids = _processInspector.GetRelatedProcessIds(selectedJunk);
            if (relatedPids.Length > 0)
            {
                var proceed = await _windowService.ShowRunningProcessesWaiterAsync(relatedPids, doNotKillSteam: false).ConfigureAwait(false);
                if (!proceed)
                    return false;
            }

            JunkDeletionResult? deletionResult = null;
            await _progressService.RunWithProgressAsync(
                Localisable.LoadingDialogTitleRemovingJunk,
                async reporter =>
                {
                    deletionResult = await _junkCleanupService.DeleteJunkAsync(selectedJunk, _settings.AdvancedSimulate, reporter).ConfigureAwait(false);
                },
                canCancel: false).ConfigureAwait(false);

            if (deletionResult != null && (deletionResult.ScheduledForRebootPaths.Count > 0 || deletionResult.Failures.Count > 0))
            {
                var summaryLines = new List<string>();
                if (deletionResult.DeletedCount > 0)
                {
                    summaryLines.Add(string.Format(
                        UiStrings.GetString("UI.Junk.DeleteDeletedFormat", "Successfully removed {0} item(s)."),
                        deletionResult.DeletedCount));
                }

                if (deletionResult.ScheduledForRebootPaths.Count > 0)
                {
                    summaryLines.Add(string.Format(
                        UiStrings.GetString("UI.Junk.DeleteScheduledRebootFormat", "{0} locked item(s) could not be removed immediately and were scheduled for deletion on next Windows restart."),
                        deletionResult.ScheduledForRebootPaths.Count));
                }

                if (deletionResult.Failures.Count > 0)
                {
                    summaryLines.Add(string.Format(
                        UiStrings.GetString("UI.Junk.DeleteFailuresFormat", "{0} item(s) could not be removed:"),
                        deletionResult.Failures.Count));
                }

                var detailLines = new List<string>();
                foreach (var p in deletionResult.ScheduledForRebootPaths)
                    detailLines.Add($"[Reboot] {p}");
                foreach (var (item, err) in deletionResult.Failures)
                    detailLines.Add($"• {item.GetDisplayName()}: {err.Message}");

                var title = UiStrings.GetString("UI.Junk.DeleteResultTitle", "Leftover Removal Summary");
                var message = string.Join(Environment.NewLine, summaryLines);
                var details = detailLines.Count > 0 ? string.Join(Environment.NewLine, detailLines) : null;

                if (deletionResult.Failures.Count > 0)
                    await _dialogService.ShowWarningAsync(title, message, details).ConfigureAwait(false);
                else
                    await _dialogService.ShowInfoAsync(title, message, details).ConfigureAwait(false);
            }

            return true;
        }

        public async Task<bool> RunProgramFilesCleanupAsync(IEnumerable<ApplicationUninstallerEntry> allUninstallers)
        {
            if (!await TryAcquireLockAsync().ConfigureAwait(false))
                return false;

            try
            {
                ApplicationLockChanged?.Invoke(this, true);
                IReadOnlyList<IJunkResult> junk = Array.Empty<IJunkResult>();

                var error = await _progressService.RunWithProgressAsync(
                    Localisable.LoadingDialogTitleLookingForJunk,
                    async _ =>
                    {
                        junk = await _junkCleanupService.FindProgramFilesJunkAsync(allUninstallers).ConfigureAwait(false);
                    }).ConfigureAwait(false);

                if (error != null)
                {
                    await _dialogService.ShowExceptionAsync(error).ConfigureAwait(false);
                    return false;
                }

                return await ShowJunkReviewAndDeleteAsync(junk).ConfigureAwait(false);
            }
            finally
            {
                ReleaseLock();
                ApplicationLockChanged?.Invoke(this, false);
            }
        }

        public async Task<bool> RunMsiUninstallAsync(
            MsiUninstallModes mode,
            IEnumerable<ApplicationUninstallerEntry> selectedUninstallers)
        {
            if (!await TryAcquireLockAsync().ConfigureAwait(false))
                return false;

            var listRefreshNeeded = false;
            try
            {
                ApplicationLockChanged?.Invoke(this, true);
                var results = selectedUninstallers.Take(2).ToList();
                if (results.Count != 1)
                {
                    await _dialogService.ShowInfoAsync(
                        Localisable.MessageBoxes_CanSelectOnlyOneItemInfo_Title,
                        Localisable.MessageBoxes_CanSelectOnlyOneItemInfo_Message).ConfigureAwait(false);
                    return false;
                }

                var selected = results[0];
                if (!_settings.AdvancedDisableProtection && selected.IsProtected)
                {
                    await _dialogService.ShowErrorAsync(
                        Localisable.MessageBoxes_Title_Modify_protected_items,
                        string.Format(Localisable.MessageBoxes_ProtectedItemError_Message, selected.DisplayName)).ConfigureAwait(false);
                    return false;
                }

                if (selected.BundleProviderKey.IsEmpty())
                {
                    await _dialogService.ShowErrorAsync(
                        Localisable.MessageBoxes_UninstallMsiGuidMissing_Title,
                        Localisable.MessageBoxes_UninstallMsiGuidMissing_Message).ConfigureAwait(false);
                    return false;
                }

                var pids = _processInspector.GetRelatedProcessIds(new[] { selected }, doNotKillSteam: true);
                if (pids.Length > 0 && !await _windowService.ShowRunningProcessesWaiterAsync(pids, doNotKillSteam: true).ConfigureAwait(false))
                    return false;

                try
                {
                    await Task.Run(() => selected.UninstallUsingMsi(mode, _settings.AdvancedSimulate)).ConfigureAwait(false);
                    listRefreshNeeded = true;
                    return true;
                }
                catch (Exception ex)
                {
                    await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false);
                    return false;
                }
            }
            finally
            {
                ReleaseLock();
                ApplicationLockChanged?.Invoke(this, false);
                if (listRefreshNeeded)
                    ListRefreshRequested?.Invoke(this, EventArgs.Empty);
            }
        }

        public async Task<bool> RunModifyAsync(IEnumerable<ApplicationUninstallerEntry> selectedUninstallers)
        {
            if (!await TryAcquireLockAsync().ConfigureAwait(false))
                return false;

            var listRefreshNeeded = false;
            try
            {
                ApplicationLockChanged?.Invoke(this, true);
                var results = selectedUninstallers.Take(2).ToList();
                if (results.Count != 1)
                {
                    await _dialogService.ShowInfoAsync(
                        Localisable.MessageBoxes_CanSelectOnlyOneItemInfo_Title,
                        Localisable.MessageBoxes_CanSelectOnlyOneItemInfo_Message).ConfigureAwait(false);
                    return false;
                }

                var selected = results[0];
                if (!_settings.AdvancedDisableProtection && selected.IsProtected)
                {
                    await _dialogService.ShowErrorAsync(
                        Localisable.MessageBoxes_Title_Modify_protected_items,
                        string.Format(Localisable.MessageBoxes_ProtectedItemError_Message, selected.DisplayName)).ConfigureAwait(false);
                    return false;
                }

                if (string.IsNullOrEmpty(selected.ModifyPath))
                {
                    await _dialogService.ShowErrorAsync(
                        Localisable.MessageBoxes_ModifyCommandMissing_Title,
                        Localisable.MessageBoxes_ModifyCommandMissing_Message).ConfigureAwait(false);
                    return false;
                }

                var pids = _processInspector.GetRelatedProcessIds(new[] { selected }, doNotKillSteam: true);
                if (pids.Length > 0 && !await _windowService.ShowRunningProcessesWaiterAsync(pids, doNotKillSteam: true).ConfigureAwait(false))
                    return false;

                try
                {
                    await Task.Run(() => selected.Modify(_settings.AdvancedSimulate)).ConfigureAwait(false);
                    listRefreshNeeded = true;
                    return true;
                }
                catch (Exception ex)
                {
                    await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false);
                    return false;
                }
            }
            finally
            {
                ReleaseLock();
                ApplicationLockChanged?.Invoke(this, false);
                if (listRefreshNeeded)
                    ListRefreshRequested?.Invoke(this, EventArgs.Empty);
            }
        }

        public async Task<bool> RunUninstallFromDirectoryAsync(IEnumerable<ApplicationUninstallerEntry> allUninstallers)
        {
            if (!await TryAcquireLockAsync().ConfigureAwait(false))
                return false;

            var listRefreshNeeded = false;
            var allEntries = allUninstallers.ToList();

            try
            {
                var folder = await _filePickerService.PickFolderAsync(Localisable.UninstallFromDirectory_FolderBrowse).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(folder))
                    return false;

                var items = new List<ApplicationUninstallerEntry>();
                await _progressService.RunWithProgressAsync(
                    Localisable.UninstallFromDirectory_ScanningTitle,
                    async _ =>
                    {
                        var found = await Task.Run(() =>
                            DirectoryFactory.TryCreateFromDirectory(new DirectoryInfo(folder), Array.Empty<string>()).ToList()).ConfigureAwait(false);
                        items.AddRange(found);
                    }).ConfigureAwait(false);

                if (items.Count == 0)
                    items.AddRange(allEntries.Where(x => PathTools.PathsEqual(folder, x.InstallLocation)));

                if (items.Count == 0)
                {
                    await _dialogService.ShowWarningAsync(
                        Localisable.MessageBoxes_UninstallFromDirectory_Title,
                        Localisable.MessageBoxes_UninstallFromDirectoryNothingFound_Message).ConfigureAwait(false);
                    return false;
                }

                foreach (var item in items.ToList())
                {
                    if (item.UninstallPossible && item.UninstallerKind != UninstallerType.SimpleDelete &&
                        await _dialogService.ConfirmAsync(
                            Localisable.MessageBoxes_UninstallFromDirectory_Title,
                            string.Format(Localisable.MessageBoxes_UninstallFromDirectoryUninstallerFound_Message, item.DisplayName, item.UninstallString)).ConfigureAwait(false))
                    {
                        try
                        {
                            await Task.Run(() => item.RunUninstaller(false, _settings.AdvancedSimulate)?.WaitForExit(60000)).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false);
                        }
                        items.Remove(item);
                        listRefreshNeeded = true;
                    }
                    else
                    {
                        var found = allEntries.Where(x => PathTools.PathsEqual(item.InstallLocation, x.InstallLocation)).ToList();
                        if (found.Count == 0) continue;

                        items.Remove(item);
                        foreach (var entry in found)
                        {
                            if (entry.UninstallPossible && entry.UninstallerKind != UninstallerType.SimpleDelete &&
                                await _dialogService.ConfirmAsync(
                                    Localisable.MessageBoxes_UninstallFromDirectory_Title,
                                    string.Format(Localisable.MessageBoxes_UninstallFromDirectoryUninstallerFound_Message, entry.DisplayName, entry.UninstallString)).ConfigureAwait(false))
                            {
                                try
                                {
                                    await Task.Run(() => entry.RunUninstaller(false, _settings.AdvancedSimulate)?.WaitForExit(60000)).ConfigureAwait(false);
                                }
                                catch (Exception ex)
                                {
                                    await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false);
                                }
                                listRefreshNeeded = true;
                            }
                            else
                            {
                                items.Add(entry);
                            }
                        }
                    }
                }

                if (items.Count > 0)
                {
                    var remainingAll = allEntries.Where(x => !items.Any(y => PathTools.PathsEqual(y.InstallLocation, x.InstallLocation))).ToList();
                    if (await SearchForAndRemoveJunkAsync(items, remainingAll).ConfigureAwait(false))
                        listRefreshNeeded = true;
                }

                return listRefreshNeeded;
            }
            finally
            {
                ReleaseLock();
                ApplicationLockChanged?.Invoke(this, false);
                if (listRefreshNeeded)
                    ListRefreshRequested?.Invoke(this, EventArgs.Empty);
            }
        }

        public async Task<IReadOnlyList<ApplicationUninstallerEntry>> ResolveAppsFromDirectoriesAsync(
            IEnumerable<ApplicationUninstallerEntry> allUninstallers,
            IEnumerable<DirectoryInfo> directories)
        {
            var output = new List<ApplicationUninstallerEntry>();
            var processed = new List<DirectoryInfo>();

            foreach (var dir in directories.Distinct(PathTools.PathsEqual).OrderBy(x => x.FullName))
            {
                if (processed.Any(x => x.FullName.Contains(dir.FullName, StringComparison.InvariantCultureIgnoreCase)))
                    continue;
                processed.Add(dir);
            }

            var exceptions = allUninstallers.Where(x => x.InstallLocation != null).ToList();
            var infoAdder = new InfoAdderManager();

            foreach (var dir in processed)
            {
                var matched = exceptions
                    .Where(x => x.InstallLocation.Contains(dir.FullName, StringComparison.InvariantCultureIgnoreCase))
                    .ToList();

                if (matched.Count > 0)
                {
                    output.AddRange(matched);
                    continue;
                }

                var created = await Task.Run(() => DirectoryFactory.TryCreateFromDirectory(dir, exceptions).ToList()).ConfigureAwait(false);
                if (created.Count == 0)
                {
                    await _dialogService.ShowWarningAsync(
                        Localisable.Uninstaller_GetApplicationsFromDirectories_NothingFound_Title,
                        string.Format(Localisable.Uninstaller_GetApplicationsFromDirectories_NothingFound_Message, dir.FullName)).ConfigureAwait(false);
                    continue;
                }

                foreach (var result in created)
                {
                    infoAdder.AddMissingInformation(result);
                    output.Add(result);
                }
            }

            return output;
        }

        public async Task<bool> BeginSystemRestoreAsync(int appCount, bool askUser = true)
        {
            if (!SysRestore.SysRestoreAvailable())
                return false;

            if (_currentRestoreId != long.MinValue)
                return true;

            if (askUser)
            {
                var confirmed = await _dialogService.ConfirmCreateRestorePointAsync(appCount).ConfigureAwait(false);
                if (!confirmed)
                    return false;
            }

            var description = appCount > 0
                ? string.Format(Localisable.MessageBoxes_GetSystemRestoreDescription, appCount)
                : Localisable.MessageBoxes_Title_Create_restore_point;

            var error = await _progressService.RunWithProgressAsync(
                Localisable.LoadingDialogTitleCreatingRestorePoint,
                async _ =>
                {
                    await Task.Run(() =>
                    {
                        EndSystemRestore();
                        var res = SysRestore.StartRestore(description, out _currentRestoreId, 3);
                        if (res < 0)
                            throw new IOException(Localisable.SysRestoreGenericError);
                    }).ConfigureAwait(false);
                },
                canCancel: false).ConfigureAwait(false);

            if (error == null)
                return true;

            return await _dialogService.ConfirmContinueAfterRestorePointErrorAsync(error.Message).ConfigureAwait(false);
        }

        public void EndSystemRestore()
        {
            try
            {
                if (_currentRestoreId != long.MinValue)
                    SysRestore.EndRestore(_currentRestoreId);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
            finally
            {
                _currentRestoreId = long.MinValue;
            }
        }

        public void CancelSystemRestore()
        {
            try
            {
                if (_currentRestoreId != long.MinValue)
                    SysRestore.CancelRestore(_currentRestoreId);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
            finally
            {
                _currentRestoreId = long.MinValue;
            }
        }

        public async Task RunExternalCommandsAsync(string commands, IProgressReporter? progress = null)
        {
            var lines = (commands ?? string.Empty).SplitNewlines(StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < lines.Length; i++)
            {
                progress?.SetPrimaryProgress(i, lines.Length, lines[i]);
                var line = lines[i];
                try
                {
                    var cmd = ProcessTools.SeparateArgsFromCommand(line);
                    cmd.FileName = Path.GetFullPath(cmd.FileName);
                    if (!File.Exists(cmd.FileName))
                        throw new IOException(Localisable.Error_FileNotFound);

                    await _processLauncher.StartAndWaitAsync(cmd.FileName, cmd.Arguments).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    await _dialogService.ShowErrorAsync(
                        Localisable.MessageBoxes_ExternalCommandFailed_Title,
                        string.Format(Localisable.MessageBoxes_ExternalCommandFailed_Message, line) +
                        Localisable.MessageBoxes_Error_details + ex.Message).ConfigureAwait(false);
                }
            }
            progress?.SetPrimaryProgress(lines.Length, lines.Length);
        }

        public async Task<bool> AskToSelfUninstallAsync()
        {
            if (!await _dialogService.ConfirmSelfUninstallAsync().ConfigureAwait(false))
                return false;

            if (!await TryAcquireLockAsync().ConfigureAwait(false))
                return false;

            try
            {
                var fullPath = AppEnvironment.GetBundledFilePath("unins000.exe");
                if (string.IsNullOrEmpty(fullPath))
                    return false;

                _processLauncher.StartProcess(fullPath, useShellExecute: true);
                _windowService.CloseMainWindow();
                return true;
            }
            catch (Exception ex)
            {
                await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false);
                return false;
            }
            finally
            {
                ReleaseLock();
            }
        }

        private async Task<bool> TryAcquireLockAsync()
        {
            if (!_uninstallLock.Wait(0))
            {
                await _dialogService.ShowWarningAsync(
                    Localisable.MessageBoxes_UninstallAlreadyRunning_Message,
                    Localisable.MessageBoxes_UninstallAlreadyRunning_Message).ConfigureAwait(false);
                return false;
            }

            // Do NOT acquire a thread-affined Monitor across async/await boundaries (ConfigureAwait(false)
            // resumes on ThreadPool threads where Monitor.IsEntered is false, permanently leaking the lock).
            // _uninstallLock (SemaphoreSlim) + _isRunningFlag provide thread-agnostic mutual exclusion.
            Interlocked.Exchange(ref _isRunningFlag, 1);
            return true;
        }

        private void ReleaseLock()
        {
            if (Interlocked.Exchange(ref _isRunningFlag, 0) != 0)
            {
                try
                {
                    _uninstallLock.Release();
                }
                catch (SemaphoreFullException)
                {
                    // Guard against unexpected double release.
                }
            }
        }
    }
}
