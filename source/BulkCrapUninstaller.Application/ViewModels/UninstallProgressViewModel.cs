using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UninstallTools;
using UninstallTools.Uninstaller;

namespace BulkCrapUninstaller.Application.ViewModels
{
    /// <summary>
    /// Full UninstallProgressWindow ViewModel supporting PreventSleep, 30-second sleep countdown,
    /// WalkAway detection, failed-silent retry-as-loud prompt, live concurrency adjustment,
    /// Skip/Terminate/ForceRunLoud/ManualUninstall, and completion flash+sound.
    /// </summary>
    public partial class UninstallProgressViewModel : ObservableObject, IDisposable
    {
        public const int SleepDelaySeconds = 30;

        private readonly AppSettings _settings;
        private readonly IDialogService _dialogService;
        private readonly IWindowService _windowService;
        private readonly ISystemPowerService _systemPowerService;
        private readonly IProcessLauncher _processLauncher;

        private BulkUninstallTask? _task;
        private Func<IEnumerable<ApplicationUninstallerEntry>, Task<bool>>? _manualUninstallCallback;
        private Timer? _sleepCountdownTimer;
        private SynchronizationContext? _uiSyncContext;
        private Action<Action>? _uiDispatcher;
        private int _sleepSecondsElapsed;
        private bool _walkAwayShown;
        private bool _completionHandled;
        private bool _disposed;

        public UninstallProgressViewModel(
            AppSettings settings,
            IDialogService dialogService,
            IWindowService windowService,
            ISystemPowerService systemPowerService,
            IProcessLauncher processLauncher)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
            _systemPowerService = systemPowerService ?? throw new ArgumentNullException(nameof(systemPowerService));
            _processLauncher = processLauncher ?? throw new ArgumentNullException(nameof(processLauncher));
            _uiSyncContext = SynchronizationContext.Current;
        }

        public void SetUiDispatcher(Action<Action> dispatcher)
        {
            _uiDispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        }

        private void RunOnUiThread(Action action)
        {
            if (_disposed) return;

            var dispatcher = _uiDispatcher;
            if (dispatcher != null)
            {
                dispatcher(action);
                return;
            }

            var syncCtx = _uiSyncContext;
            if (syncCtx != null && SynchronizationContext.Current != syncCtx)
            {
                syncCtx.Post(_ =>
                {
                    if (!_disposed)
                        action();
                }, null);
                return;
            }

            action();
        }

        public ObservableCollection<BulkUninstallItemModel> Items { get; } = new();
        public ObservableCollection<BulkUninstallItemModel> SelectedItems { get; } = new();

        [ObservableProperty] private string _statusText = string.Empty;
        [ObservableProperty] private int _progressValue;
        [ObservableProperty] private int _progressMaximum = 1;
        [ObservableProperty] private bool _isFinished;
        [ObservableProperty] private bool _isAborted;
        [ObservableProperty] private bool _canClose = true;
        [ObservableProperty] private bool _sleepWhenFinished;
        [ObservableProperty] private bool _canToggleSleepWhenFinished = true;
        [ObservableProperty] private bool _canWalkAway;
        [ObservableProperty] private int _sleepCountdownRemaining = SleepDelaySeconds;
        [ObservableProperty] private bool _preventSleepOrShutdown;

        [ObservableProperty] private bool _canOpenFolder;
        [ObservableProperty] private bool _canViewProperties;
        [ObservableProperty] private bool _canForceRunLoud;
        [ObservableProperty] private bool _canSkip;
        [ObservableProperty] private bool _canTerminate;
        [ObservableProperty] private bool _canManualUninstall;

        public event EventHandler? CloseRequested;

        public void AttachTask(
            BulkUninstallTask task,
            Func<IEnumerable<ApplicationUninstallerEntry>, Task<bool>> manualUninstallCallback)
        {
            _uiSyncContext ??= SynchronizationContext.Current;
            _task = task ?? throw new ArgumentNullException(nameof(task));
            _manualUninstallCallback = manualUninstallCallback ?? throw new ArgumentNullException(nameof(manualUninstallCallback));
            _completionHandled = false;
            _walkAwayShown = false;
            _sleepSecondsElapsed = 0;

            PreventSleepOrShutdown = _settings.UninstallPreventShutdown;
            ApplySleepPrevention();

            Items.Clear();
            foreach (var entry in task.AllUninstallersList)
                Items.Add(new BulkUninstallItemModel(entry));

            ProgressMaximum = Math.Max(1, task.AllUninstallersList.Count);
            task.OnStatusChanged += OnTaskStatusChanged;

            _sleepCountdownTimer = new Timer(_ => OnSleepTimerTick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

            RefreshTaskState();
        }

        partial void OnPreventSleepOrShutdownChanged(bool value)
        {
            _settings.UninstallPreventShutdown = value;
            ApplySleepPrevention();
        }

        public void UpdateSelection(IEnumerable<BulkUninstallItemModel> selected)
        {
            SelectedItems.Clear();
            foreach (var item in selected)
                SelectedItems.Add(item);

            var list = SelectedItems.Select(x => x.Entry).ToList();
            CanOpenFolder = list.Any(x => !string.IsNullOrEmpty(x.UninstallerEntry.InstallLocation));
            CanViewProperties = list.Count > 0;
            CanForceRunLoud = list.Any(x =>
                x.CurrentStatus is UninstallStatus.Waiting or UninstallStatus.Failed or UninstallStatus.Skipped);
            CanSkip = list.Any(x =>
                x.CurrentStatus != UninstallStatus.Skipped &&
                x.CurrentStatus != UninstallStatus.Completed &&
                x.CurrentStatus != UninstallStatus.Invalid &&
                x.CurrentStatus != UninstallStatus.Protected &&
                !(x.CurrentStatus == UninstallStatus.Uninstalling && x.UninstallerEntry.UninstallerKind == UninstallerType.Msiexec));
            CanTerminate = list.Any(x => x.CurrentStatus == UninstallStatus.Uninstalling);
            CanManualUninstall = list.Any(x => !x.IsRunning);
        }

        public async Task<bool> CanCloseWindowAsync()
        {
            if (_task == null || _task.Finished || _task.Aborted)
            {
                _task?.Dispose();
                return true;
            }

            if (await _dialogService.ConfirmStopUninstallTaskAsync())
            {
                _task.Aborted = true;
                IsAborted = true;
                CanClose = false;
            }

            return false;
        }

        [RelayCommand]
        public async Task RequestCloseOrCancelAsync()
        {
            if (await CanCloseWindowAsync())
                CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        [RelayCommand]
        public async Task OpenConcurrencySettingsAsync()
        {
            await _windowService.ShowSettingsAsync(initialTabIndex: 1);
            ApplyLiveConcurrencySettings();
        }

        public void ApplyLiveConcurrencySettings()
        {
            if (_task == null)
                return;

            _task.OneLoudLimit = _settings.UninstallConcurrentOneLoud;
            _task.ConcurrentUninstallerCount = _settings.UninstallConcurrency
                ? Math.Max(1, _settings.UninstallConcurrentMaxCount)
                : 1;
        }

        [RelayCommand]
        public async Task OpenPropertiesAsync()
        {
            var entries = SelectedItems.Select(x => x.Entry.UninstallerEntry).ToList();
            if (entries.Count > 0)
                await _windowService.ShowPropertiesAsync(entries).ConfigureAwait(false);
        }

        [RelayCommand]
        public async Task OpenInstallFoldersAsync()
        {
            var dirs = SelectedItems
                .Select(x => x.Entry.UninstallerEntry.InstallLocation)
                .Where(d => !string.IsNullOrEmpty(d))
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (dirs.Count == 0)
                return;

            if (dirs.Count == 1 ||
                await _dialogService.ConfirmOpenMultipleItemsAsync(
                    UiStrings.GetString("UI.Dialog.OpenFolders.Title", "Open Folders"),
                    string.Format(UiStrings.GetString("UI.Dialog.OpenFolders.MessageFormat", "Open {0} folder(s)?"), dirs.Count),
                    dirs.Count))
            {
                foreach (var dir in dirs)
                    _processLauncher.OpenFolder(dir);
            }
        }

        [RelayCommand]
        public async Task ForceRunLoudAsync()
        {
            if (_task == null) return;
            var entries = SelectedItems.Select(x => x.Entry).ToList();
            var running = entries.Where(x => x.IsRunning).ToList();
            var notRunning = entries.Where(x => !x.IsRunning).ToList();

            if (running.Count > 0)
            {
                await _dialogService.ShowWarningAsync(
                    Localisable.MessageBoxes_ForceRunUninstallFailedError_Title,
                    string.Join(", ", running.Select(x => x.UninstallerEntry.DisplayName).OrderBy(x => x)));
            }

            if (notRunning.Count == 0)
                return;

            foreach (var entry in notRunning)
            {
                entry.Reset();
                entry.IsSilentPossible = false;
            }

            _completionHandled = false;
            RefreshTaskState();

            if (_task.Finished)
                await Task.Run(() => _task.Start());
        }

        [RelayCommand]
        public void SkipSelected()
        {
            foreach (var item in SelectedItems)
                item.Entry.SkipWaiting(false);
            RefreshTaskState();
        }

        [RelayCommand]
        public void TerminateSelected()
        {
            foreach (var item in SelectedItems)
                item.Entry.SkipWaiting(true);
            RefreshTaskState();
        }

        [RelayCommand]
        public async Task ManualUninstallSelectedAsync()
        {
            if (_task == null || _manualUninstallCallback == null)
                return;

            var entries = SelectedItems.Select(x => x.Entry).ToList();
            var running = entries.Where(x => x.IsRunning).ToList();
            var notRunning = entries.Where(x => !x.IsRunning).ToList();

            if (running.Count > 0)
            {
                await _dialogService.ShowWarningAsync(
                    Localisable.MessageBoxes_ForceRunUninstallFailedError_Title,
                    string.Join(", ", running.Select(x => x.UninstallerEntry.DisplayName).OrderBy(x => x)));
            }

            if (notRunning.Count == 0)
                return;

            foreach (var entry in notRunning)
                entry.Pause();

            var removed = await _manualUninstallCallback(notRunning.Select(x => x.UninstallerEntry));

            foreach (var entry in notRunning)
            {
                if (removed)
                    entry.ForceFinished();
                else
                    entry.Resume();
            }

            RefreshTaskState();
        }

        public static bool ShouldShowWalkAway(IList<BulkUninstallEntry> list)
        {
            return list.Any(x => !x.IsSilentPossible)
                   && !list.Any(x => !x.IsSilentPossible && x.CurrentStatus is UninstallStatus.Waiting or UninstallStatus.Uninstalling)
                   && list.Any(x => x.IsSilentPossible && x.CurrentStatus is UninstallStatus.Waiting or UninstallStatus.Uninstalling);
        }

        public static IReadOnlyList<BulkUninstallEntry> GetFailedSilentEntries(BulkUninstallTask task)
        {
            if (task.Aborted || !task.Configuration.PreferQuiet)
                return Array.Empty<BulkUninstallEntry>();

            return task.AllUninstallersList
                .Where(x => x.CurrentStatus == UninstallStatus.Failed && x.IsSilentPossible)
                .ToList();
        }

        private void OnTaskStatusChanged(object? sender, EventArgs e)
        {
            RunOnUiThread(RefreshTaskState);
        }

        public void RefreshTaskState()
        {
            if (_task == null)
                return;

            foreach (var item in Items)
                item.Refresh();

            var list = _task.AllUninstallersList;
            IsAborted = _task.Aborted;

            if (_task.Finished)
            {
                _ = HandleFinishedAsync();
                return;
            }

            IsFinished = false;
            CanClose = true;

            if (!_walkAwayShown && ShouldShowWalkAway(list))
            {
                _walkAwayShown = true;
                CanWalkAway = true;
                _ = _dialogService.ShowCanWalkAwayInfoAsync();
            }

            var progress = list.Count(x => x.CurrentStatus != UninstallStatus.Waiting);
            var activeNames = string.Join("; ",
                list.Where(x => x.CurrentStatus == UninstallStatus.Uninstalling)
                    .Select(x => x.UninstallerEntry.DisplayName));

            StatusText = string.Format(CultureInfo.CurrentCulture, "{0} {1}/{2}: {3}",
                Localisable.UninstallProgressWindow_Uninstalling, progress, list.Count, activeNames);
            ProgressValue = Math.Max(0, progress - 1);
        }

        private async Task HandleFinishedAsync()
        {
            if (_task == null || _completionHandled)
                return;

            _completionHandled = true;
            CanWalkAway = false;

            var failedSilent = GetFailedSilentEntries(_task);
            if (failedSilent.Count > 0)
            {
                var retry = await _dialogService.ConfirmRetryFailedQuietAsLoudAsync(
                    failedSilent.Select(x => x.UninstallerEntry.DisplayName).ToList());

                if (retry)
                {
                    foreach (var entry in failedSilent)
                    {
                        entry.Reset();
                        entry.IsSilentPossible = false;
                    }
                    _completionHandled = false;
                    RunOnUiThread(() =>
                    {
                        foreach (var item in Items)
                            item.Refresh();
                    });
                    var taskToRestart = _task;
                    _ = Task.Run(() =>
                    {
                        if (!_disposed)
                            taskToRestart.Start();
                    });
                    return;
                }
            }

            RunOnUiThread(() =>
            {
                IsFinished = true;
                ProgressValue = ProgressMaximum;
                StatusText = Localisable.UninstallProgressWindow_TaskDoneNextStep;
                CanClose = true;
            });

            _systemPowerService.FlashMainWindow();
            _systemPowerService.PlayCompletionSound();
        }

        private void OnSleepTimerTick()
        {
            if (_task == null || _disposed)
                return;

            RunOnUiThread(() =>
            {
                if (_task == null || _disposed)
                    return;

                if (_task.Finished && SleepWhenFinished)
                {
                    _sleepSecondsElapsed++;
                    var remaining = Math.Max(0, SleepDelaySeconds - _sleepSecondsElapsed);
                    SleepCountdownRemaining = remaining;
                    StatusText = Localisable.UninstallProgressWindow_TaskDone + "\n" +
                                 string.Format(Localisable.UninstallProgressWindow_StatusPuttingToSleepInSeconds, remaining);

                    if (_sleepSecondsElapsed > SleepDelaySeconds)
                    {
                        SleepWhenFinished = false;
                        CanToggleSleepWhenFinished = false;
                        _systemPowerService.AllowSleepOrShutdown();
                        _systemPowerService.PutToSleep();
                    }
                }
                else
                {
                    _sleepSecondsElapsed = 0;
                    SleepCountdownRemaining = SleepDelaySeconds;
                }
            });
        }

        private void ApplySleepPrevention()
        {
            if (PreventSleepOrShutdown)
                _systemPowerService.PreventSleepOrShutdown(UiStrings.GetString("UI.Progress.SleepPreventionReason", "Bulk uninstallation is in progress."));
            else
                _systemPowerService.AllowSleepOrShutdown();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _sleepCountdownTimer?.Dispose();
            if (_task != null)
                _task.OnStatusChanged -= OnTaskStatusChanged;
            _systemPowerService.AllowSleepOrShutdown();
        }
    }
}
