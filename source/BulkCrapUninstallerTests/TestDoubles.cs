using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Services;
using UninstallTools;
using UninstallTools.Junk;
using UninstallTools.Junk.Confidence;
using UninstallTools.Junk.Containers;
using UninstallTools.Startup;
using UninstallTools.Uninstaller;

namespace BulkCrapUninstallerTests
{
    internal sealed class FakeDialogService : IDialogService
    {
        public DialogResultChoice ProtectedItemsResponse { get; set; } = DialogResultChoice.Yes;
        public bool LowConfidenceResponse { get; set; } = true;
        public bool RetryFailedQuietAsLoudResponse { get; set; } = true;
        public bool LookForJunkResponse { get; set; }
        public DialogResultChoice BackupLeftoversResponse { get; set; } = DialogResultChoice.No;
        public bool ContinueAfterBackupFailuresResponse { get; set; } = true;
        public bool CreateRestorePointResponse { get; set; }
        public bool ContinueAfterRestorePointErrorResponse { get; set; } = true;
        public bool StopUninstallTaskResponse { get; set; } = true;
        public bool SelfUninstallResponse { get; set; }
        public bool OpenMultipleItemsResponse { get; set; } = true;
        public bool ConfirmResponse { get; set; } = true;

        public List<string> InfoMessages { get; } = new();
        public List<string> WarningMessages { get; } = new();
        public List<string> ErrorMessages { get; } = new();
        public List<Exception> Exceptions { get; } = new();
        public int ProtectedWarningCallCount { get; private set; }
        public int LowConfidencePromptCount { get; private set; }
        public int RetryFailedQuietPromptCount { get; private set; }
        public int WalkAwayInfoCount { get; private set; }
        public int BackupFailuresPromptCount { get; private set; }
        public int ConfirmCallCount { get; private set; }
        public int OpenMultipleCallCount { get; private set; }
        public (int Raw, string Positives, string Negatives)? LastConfidenceDetails { get; private set; }

        public Task ShowInfoAsync(string title, string message, string? details = null)
        {
            InfoMessages.Add($"{title}: {message}");
            return Task.CompletedTask;
        }

        public Task ShowWarningAsync(string title, string message, string? details = null)
        {
            WarningMessages.Add($"{title}: {message}");
            return Task.CompletedTask;
        }

        public Task ShowErrorAsync(string title, string message, string? details = null)
        {
            ErrorMessages.Add($"{title}: {message}");
            return Task.CompletedTask;
        }

        public Task ShowExceptionAsync(Exception exception, string? context = null)
        {
            Exceptions.Add(exception);
            return Task.CompletedTask;
        }

        public Task ShowCrashReportAsync(Exception exception)
        {
            Exceptions.Add(exception);
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(string title, string message, string? details = null, string? primaryButtonText = null, string? closeButtonText = null, DialogSeverity severity = DialogSeverity.Question)
        {
            ConfirmCallCount++;
            return Task.FromResult(ConfirmResponse);
        }

        public Task<DialogResultChoice> ConfirmYesNoCancelAsync(string title, string message, string? details = null, string? yesText = null, string? noText = null, string? cancelText = null, DialogSeverity severity = DialogSeverity.Question)
            => Task.FromResult(ConfirmResponse ? DialogResultChoice.Yes : DialogResultChoice.Cancel);

        public Task<string?> PromptTextAsync(string title, string description, string initialValue = "", string? okText = null, string? cancelText = null)
            => Task.FromResult<string?>(initialValue);

        public Task<DialogResultChoice> ShowProtectedItemsWarningAsync(IReadOnlyList<string> protectedNames)
        {
            ProtectedWarningCallCount++;
            return Task.FromResult(ProtectedItemsResponse);
        }

        public Task<bool> ConfirmLowConfidenceJunkAsync()
        {
            LowConfidencePromptCount++;
            return Task.FromResult(LowConfidenceResponse);
        }

        public Task<bool> ConfirmRetryFailedQuietAsLoudAsync(IReadOnlyList<string> failedAppNames)
        {
            RetryFailedQuietPromptCount++;
            return Task.FromResult(RetryFailedQuietAsLoudResponse);
        }

        public Task<bool> ConfirmLookForJunkAsync() => Task.FromResult(LookForJunkResponse);

        public Task<bool> ConfirmDeleteRegistryKeysAsync(IReadOnlyList<string> appNames) => Task.FromResult(ConfirmResponse);

        public Task<DialogResultChoice> ConfirmBackupLeftoversAsync() => Task.FromResult(BackupLeftoversResponse);

        public Task<bool> ConfirmContinueAfterBackupFailuresAsync(IReadOnlyList<string> failedItems)
        {
            BackupFailuresPromptCount++;
            return Task.FromResult(ContinueAfterBackupFailuresResponse);
        }

        public Task<bool> ConfirmCreateRestorePointAsync(int appCount) => Task.FromResult(CreateRestorePointResponse);

        public Task<bool> ConfirmContinueAfterRestorePointErrorAsync(string errorMessage) => Task.FromResult(ContinueAfterRestorePointErrorResponse);

        public Task<bool> ConfirmStopUninstallTaskAsync() => Task.FromResult(StopUninstallTaskResponse);

        public Task<bool> ConfirmSelfUninstallAsync() => Task.FromResult(SelfUninstallResponse);

        public Task<bool> ConfirmOpenMultipleItemsAsync(string title, string message, int count)
        {
            OpenMultipleCallCount++;
            return Task.FromResult(OpenMultipleItemsResponse);
        }

        public Task<bool> ConfirmUpdateDownloadAsync(Version latestVersion) => Task.FromResult(ConfirmResponse);

        public Task ShowCanWalkAwayInfoAsync()
        {
            WalkAwayInfoCount++;
            return Task.CompletedTask;
        }

        public Task ShowJunkConfidenceDetailsAsync(int rawConfidence, string positives, string negatives)
        {
            LastConfidenceDetails = (rawConfidence, positives, negatives);
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeProgressReporter : IProgressReporter
    {
        public CancellationToken CancellationToken { get; init; } = CancellationToken.None;
        public List<(int Current, int Max, string? Message)> PrimaryUpdates { get; } = new();

        public void SetTitle(string title) { }

        public void SetPrimaryProgress(int current, int maximum, string? message = null)
        {
            PrimaryUpdates.Add((current, maximum, message));
        }

        public void SetPrimaryIndeterminate(string? message = null) { }
        public void SetSecondaryVisible(bool visible) { }
        public void SetSecondaryProgress(int current, int maximum, string? message = null) { }
        public void SetSecondaryIndeterminate(string? message = null) { }
    }

    internal sealed class FakeProgressService : IProgressService
    {
        public List<string> Titles { get; } = new();

        public async Task<Exception?> RunWithProgressAsync(string title, Func<IProgressReporter, Task> work, bool canCancel = true)
        {
            Titles.Add(title);
            try
            {
                await work(new FakeProgressReporter()).ConfigureAwait(false);
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        }
    }

    internal sealed class FakeWindowService : IWindowService
    {
        public bool MainWindowVisible { get; private set; } = true;
        public List<bool> VisibilityHistory { get; } = new();
        public Func<IReadOnlyList<ApplicationUninstallerEntry>, IReadOnlyList<ApplicationUninstallerEntry>, bool, IReadOnlyList<BulkUninstallEntry>?>? WizardHandler { get; set; }
        public Func<BulkUninstallTask, Task>? ProgressHandler { get; set; }
        public Func<IReadOnlyList<IJunkResult>, IReadOnlyList<IJunkResult>?>? JunkRemoveHandler { get; set; }
        public bool RunningProcessesProceed { get; set; } = true;

        public void SetMainWindowVisible(bool visible)
        {
            MainWindowVisible = visible;
            VisibilityHistory.Add(visible);
        }

        public void ActivateMainWindow() { }
        public void CloseMainWindow() { }

        public Task<IReadOnlyList<BulkUninstallEntry>?> ShowUninstallWizardAsync(
            IReadOnlyList<ApplicationUninstallerEntry> selectedApps,
            IReadOnlyList<ApplicationUninstallerEntry> allApps,
            bool quiet)
        {
            if (WizardHandler != null)
                return Task.FromResult(WizardHandler(selectedApps, allApps, quiet));

            var entries = selectedApps
                .Select(a => new BulkUninstallEntry(a, quiet && a.QuietUninstallPossible, UninstallStatus.Waiting))
                .ToList();
            return Task.FromResult<IReadOnlyList<BulkUninstallEntry>?>(entries);
        }

        public async Task ShowUninstallProgressAsync(
            BulkUninstallTask task,
            Func<IEnumerable<ApplicationUninstallerEntry>, Task<bool>> manualUninstallCallback)
        {
            if (ProgressHandler != null)
            {
                await ProgressHandler(task).ConfigureAwait(false);
                return;
            }

            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!task.Finished && DateTime.UtcNow < deadline)
                await Task.Delay(25).ConfigureAwait(false);
        }

        public Task<IReadOnlyList<IJunkResult>?> ShowJunkRemoveAsync(IReadOnlyList<IJunkResult> junkItems)
            => Task.FromResult(JunkRemoveHandler != null ? JunkRemoveHandler(junkItems) : junkItems);

        public Func<IReadOnlyList<StartupEntryBase>?>? StartupManagerHandler { get; set; }
        public Task<IReadOnlyList<StartupEntryBase>?> ShowStartupManagerAsync()
            => Task.FromResult(StartupManagerHandler != null ? StartupManagerHandler() : null);
        public Task ShowPropertiesAsync(IReadOnlyList<ApplicationUninstallerEntry> entries) => Task.CompletedTask;
        public Task ShowSettingsAsync(int initialTabIndex = 0) => Task.CompletedTask;
        public Task ShowFirstStartWizardAsync(bool canCancel) => Task.CompletedTask;
        public Task<IReadOnlyList<string>?> ShowTargetWindowAsync() => Task.FromResult<IReadOnlyList<string>?>(null);
        public Task ShowAdvancedClipboardCopyAsync(IReadOnlyList<ApplicationUninstallerEntry> entries) => Task.CompletedTask;
        public Task<string?> ShowCustomNoteDialogAsync(string title, string existingNote) => Task.FromResult<string?>(existingNote);
        public Task<bool> ShowRunningProcessesWaiterAsync(IReadOnlyList<int> processIds, bool doNotKillSteam) => Task.FromResult(RunningProcessesProceed);
        public Task ShowAboutDialogAsync() => Task.CompletedTask;
        public Task ShowFeedbackDialogAsync(bool isNag = false) => Task.CompletedTask;
        public Task ShowNewsDialogAsync() => Task.CompletedTask;
        public Task ShowDebugWindowAsync() => Task.CompletedTask;
    }

    internal sealed class FakeFilePickerService : IFilePickerService
    {
        public string? NextFolderPath { get; set; }
        public string? NextOpenFilePath { get; set; }
        public string? NextSaveFilePath { get; set; }

        public Task<string?> PickOpenFileAsync(string title, IReadOnlyList<FileTypeFilter> filters, string? initialDirectory = null)
            => Task.FromResult(NextOpenFilePath);

        public Task<string?> PickSaveFileAsync(string title, string suggestedFileName, IReadOnlyList<FileTypeFilter> filters, string? initialDirectory = null)
            => Task.FromResult(NextSaveFilePath);

        public Task<string?> PickFolderAsync(string title, string? initialDirectory = null)
            => Task.FromResult(NextFolderPath);
    }

    internal sealed class FakeProcessLauncher : IProcessLauncher
    {
        public List<(string FileName, string? Arguments)> ExecutedCommands { get; } = new();
        public List<string> OpenedControlPanelApplets { get; } = new();
        public List<string> OpenedUrls { get; } = new();
        public bool NetworkAvailable { get; set; }
        public Func<string, bool>? StartProcessResultOverride { get; set; }
        public Func<string, bool>? OpenControlPanelAppletResultOverride { get; set; }

        public bool StartProcess(string fileName, string? arguments = null, bool useShellExecute = true, string? workingDirectory = null)
        {
            ExecutedCommands.Add((fileName, arguments));
            return StartProcessResultOverride?.Invoke(fileName) ?? true;
        }

        public Task<int> StartAndWaitAsync(string fileName, string? arguments = null, string? workingDirectory = null, CancellationToken cancellationToken = default)
        {
            ExecutedCommands.Add((fileName, arguments));
            return Task.FromResult(0);
        }

        public bool OpenUrl(string url)
        {
            OpenedUrls.Add(url);
            return true;
        }
        public bool OpenFolder(string path) => true;
        public bool OpenExplorerFocusedOn(string fileOrFolderPath) => true;
        public bool OpenRegeditAt(string registryPath) => true;
        public bool OpenControlPanelApplet(string canonicalName)
        {
            OpenedControlPanelApplets.Add(canonicalName);
            return OpenControlPanelAppletResultOverride?.Invoke(canonicalName) ?? true;
        }
        public bool TakeOwnershipOfDirectory(string directoryPath) => true;
        public bool IsNetworkAvailable() => NetworkAvailable;
    }

    internal sealed class FakeProcessInspectorService : IProcessInspectorService
    {
        public int[] RelatedPids { get; set; } = Array.Empty<int>();
        public List<RunningProcessItem> Processes { get; set; } = new();
        public int GetRelatedProcessIdsCallCount { get; private set; }

        public int[] GetRelatedProcessIds(IEnumerable<ApplicationUninstallerEntry> entries, bool doNotKillSteam)
        {
            GetRelatedProcessIdsCallCount++;
            return RelatedPids;
        }

        public int[] GetRelatedProcessIds(IEnumerable<IJunkResult> junkEntries) => RelatedPids;
        public int[] GetRelatedProcessIds(string[] pathFilters, bool doNotKillSteam) => RelatedPids;
        public IReadOnlyList<RunningProcessItem> GetRunningProcesses(IEnumerable<int> processIds) => Processes;
        public IEnumerable<ApplicationUninstallerEntry> GetApplicationsFromProcess(IEnumerable<ApplicationUninstallerEntry> allApplications, string? executableFilePath) => Enumerable.Empty<ApplicationUninstallerEntry>();
        public bool TryCloseGracefully(int processId) => true;
        public bool TryKill(int processId) => true;
    }

    internal sealed class FakeStartupItemsService : IStartupItemsService
    {
        public IReadOnlyList<StartupEntryBase> Items { get; set; } = Array.Empty<StartupEntryBase>();

        public Task<IReadOnlyList<StartupEntryBase>> GetAllStartupItemsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Items);

        public IReadOnlyList<StartupItemModel> FilterByCategory(IEnumerable<StartupItemModel> items, StartupFilterCategory category)
            => items.Where(i => category == StartupFilterCategory.All || i.Category == category).ToList();

        public void SetDisabled(IEnumerable<StartupEntryBase> entries, bool disabled)
        {
            foreach (var entry in entries)
                entry.Disabled = disabled;
        }
        public void SetAllUsers(IEnumerable<StartupEntryBase> entries, bool allUsers) { }
        public void MoveToRegistry(IEnumerable<StartupEntryBase> entries) { }
        public void Delete(IEnumerable<StartupEntryBase> entries) { }
        public void CreateBackup(IEnumerable<StartupEntryBase> entries, string backupDirectory) { }
        public void OpenStartupLocations(IEnumerable<StartupEntryBase> entries) { }
        public void OpenCommandFileLocations(IEnumerable<StartupEntryBase> entries) { }
        public void RunCommands(IEnumerable<StartupEntryBase> entries) { }
    }

    internal sealed class DummyStartupEntry : StartupEntryBase
    {
        public DummyStartupEntry(string name)
        {
            ProgramName = name;
            Command = $@"C:\Apps\{name}.exe";
        }

        public override bool Disabled { get; set; }
        public override void Delete() { }
        public override bool StillExists() => true;
        public override void CreateBackup(string backupPath) { }
        public override string ToString() => ProgramName ?? string.Empty;
    }

    internal sealed class FakeSystemPowerService : ISystemPowerService
    {
        public int PreventSleepCount { get; private set; }
        public int AllowSleepCount { get; private set; }
        public int PutToSleepCount { get; private set; }
        public int FlashCount { get; private set; }
        public int SoundCount { get; private set; }

        public void PreventSleepOrShutdown(string reason) => PreventSleepCount++;
        public void AllowSleepOrShutdown() => AllowSleepCount++;
        public void PutToSleep() => PutToSleepCount++;
        public void FlashMainWindow() => FlashCount++;
        public void PlayCompletionSound() => SoundCount++;
    }

    internal sealed class FakeClipboardService : IClipboardService
    {
        public string? Text { get; private set; }
        public Task SetTextAsync(string text) { Text = text; return Task.CompletedTask; }
        public Task<string?> GetTextAsync() => Task.FromResult(Text);
    }

    internal sealed class FakeJunkResult : IJunkResult
    {
        private readonly string _displayName;
        private readonly Action<string>? _onBackup;
        private readonly Action? _onDelete;

        public FakeJunkResult(
            string displayName,
            ConfidenceCollection confidence,
            ApplicationUninstallerEntry? app = null,
            Action? onDelete = null,
            Action<string>? onBackup = null)
        {
            _displayName = displayName;
            Confidence = confidence;
            Application = app ?? new ApplicationUninstallerEntry { DisplayName = "TestApp" };
            _onDelete = onDelete;
            _onBackup = onBackup;
        }

        public ApplicationUninstallerEntry Application { get; }
        public ConfidenceCollection Confidence { get; }
        public IJunkCreator? Source { get; set; }
        public int DeleteCalls { get; private set; }
        public int BackupCalls { get; private set; }

        public void Backup(string backupDirectory)
        {
            BackupCalls++;
            _onBackup?.Invoke(backupDirectory);
        }

        public void Delete()
        {
            DeleteCalls++;
            _onDelete?.Invoke();
        }

        public void Open() { }

        public string GetDisplayName() => _displayName;

        public string ToLongString() => $"{Application.DisplayName} - {_displayName}";
    }

    internal sealed class FakeAppearanceService : IAppearanceService
    {
        public BulkCrapUninstaller.Application.Configuration.AppThemeMode CurrentThemeMode { get; private set; }
        public BulkCrapUninstaller.Application.Configuration.AccentColorMode CurrentAccentColorMode { get; private set; }
        public string CurrentCustomAccentHex { get; private set; } = "#0078D4";
        public BulkCrapUninstaller.Application.Configuration.WindowBackdropMaterial CurrentBackdropMaterial { get; private set; }

        public event EventHandler? SystemAccentChanged;
        public event EventHandler? AppearanceChanged;

        public void ApplyAll(
            BulkCrapUninstaller.Application.Configuration.AppThemeMode themeMode,
            BulkCrapUninstaller.Application.Configuration.AccentColorMode accentMode,
            string customAccentHex,
            BulkCrapUninstaller.Application.Configuration.WindowBackdropMaterial backdropMaterial)
        {
            CurrentThemeMode = themeMode;
            CurrentAccentColorMode = accentMode;
            CurrentCustomAccentHex = customAccentHex;
            CurrentBackdropMaterial = backdropMaterial;
            AppearanceChanged?.Invoke(this, EventArgs.Empty);
        }

        public void ApplyTheme(BulkCrapUninstaller.Application.Configuration.AppThemeMode themeMode)
        {
            CurrentThemeMode = themeMode;
            AppearanceChanged?.Invoke(this, EventArgs.Empty);
        }

        public void ApplyAccent(BulkCrapUninstaller.Application.Configuration.AccentColorMode accentMode, string customAccentHex)
        {
            CurrentAccentColorMode = accentMode;
            CurrentCustomAccentHex = customAccentHex;
            AppearanceChanged?.Invoke(this, EventArgs.Empty);
        }

        public void ApplyBackdrop(BulkCrapUninstaller.Application.Configuration.WindowBackdropMaterial backdropMaterial)
        {
            CurrentBackdropMaterial = backdropMaterial;
            AppearanceChanged?.Invoke(this, EventArgs.Empty);
        }

        public string GetEffectiveAccentHex() => CurrentCustomAccentHex;
        public string GetSystemAccentHex() => "#0078D4";
        public bool IsBackdropSupported(BulkCrapUninstaller.Application.Configuration.WindowBackdropMaterial material) => true;
        public void RaiseSystemAccentChanged() => SystemAccentChanged?.Invoke(this, EventArgs.Empty);
    }

    internal sealed class FakeAppDiscoveryService : IAppDiscoveryService
    {
        public IReadOnlyList<ApplicationUninstallerEntry> Apps { get; set; } = Array.Empty<ApplicationUninstallerEntry>();
        public Func<CancellationToken, Task<IReadOnlyList<ApplicationUninstallerEntry>>>? DiscoverOverride { get; set; }
        public int ReassignStartupEntriesCallCount { get; private set; }

        public Task<IReadOnlyList<ApplicationUninstallerEntry>> DiscoverApplicationsAsync(
            IProgress<AppDiscoveryProgress>? progress = null,
            CancellationToken cancellationToken = default)
            => DiscoverOverride != null ? DiscoverOverride(cancellationToken) : Task.FromResult(Apps);

        public void ReassignStartupEntries(
            IEnumerable<ApplicationUninstallerEntry> applications,
            IEnumerable<StartupEntryBase>? startupEntries = null)
        {
            ReassignStartupEntriesCallCount++;
        }
    }

    internal sealed class FakeUpdateCheckService : IUpdateCheckService
    {
        public Task<UpdateCheckResult> CheckForUpdatesAsync(Version? currentVersion = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new UpdateCheckResult(true, false, currentVersion));
    }

    internal sealed class FakeUsageTrackingService : IUsageTrackingService
    {
        public bool IsEnabled => false;
        public void RecordEvent(string eventName) { }
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ClearStoredData() { }
    }
}
