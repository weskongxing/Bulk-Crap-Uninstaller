using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Resources;
using BulkCrapUninstaller.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Klocman;
using UninstallTools.Junk.Confidence;
using UninstallTools.Junk.Containers;

namespace BulkCrapUninstaller.Application.ViewModels
{
    public partial class JunkRemoveViewModel : ObservableObject
    {
        private readonly AppSettings _settings;
        private readonly IJunkCleanupService _junkCleanupService;
        private readonly IJunkBackupService _junkBackupService;
        private readonly IProcessInspectorService _processInspector;
        private readonly IExportService _exportService;
        private readonly IDialogService _dialogService;
        private readonly IFilePickerService _filePickerService;
        private readonly IWindowService _windowService;
        private readonly IClipboardService _clipboardService;

        private readonly List<JunkItemModel> _allItems = new();
        private bool _lowConfidenceConfirmed;

        public JunkRemoveViewModel(
            AppSettings settings,
            IJunkCleanupService junkCleanupService,
            IJunkBackupService junkBackupService,
            IProcessInspectorService processInspector,
            IExportService exportService,
            IDialogService dialogService,
            IFilePickerService filePickerService,
            IWindowService windowService,
            IClipboardService clipboardService)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _junkCleanupService = junkCleanupService ?? throw new ArgumentNullException(nameof(junkCleanupService));
            _junkBackupService = junkBackupService ?? throw new ArgumentNullException(nameof(junkBackupService));
            _processInspector = processInspector ?? throw new ArgumentNullException(nameof(processInspector));
            _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _filePickerService = filePickerService ?? throw new ArgumentNullException(nameof(filePickerService));
            _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
            _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
        }

        public ObservableCollection<JunkItemModel> VisibleItems { get; } = new();

        [ObservableProperty] private bool _hideLowConfidence = true;
        [ObservableProperty] private bool _canToggleHideLowConfidence = true;
        [ObservableProperty] private int _lowConfidenceCount;
        [ObservableProperty] private bool _isBusy;
        [ObservableProperty] private JunkItemModel? _focusedItem;

        public bool HasLowConfidenceItems => LowConfidenceCount > 0;

        public string HideLowConfidenceLabel => string.Format(
            UiStrings.GetString("UI.Junk.HideLowConfidenceFormat", "Hide low-confidence items ({0})"),
            LowConfidenceCount);

        public IReadOnlyList<ConfidenceLevel> SelectableConfidenceLevels { get; } = new[]
        {
            ConfidenceLevel.VeryGood,
            ConfidenceLevel.Good,
            ConfidenceLevel.Questionable,
            ConfidenceLevel.Bad
        };

        public IReadOnlyList<IJunkResult>? ConfirmedJunk { get; private set; }

        public event EventHandler<bool>? ReviewCompleted;

        public void LoadJunk(IEnumerable<IJunkResult> junkItems)
        {
            _allItems.Clear();
            foreach (var item in junkItems)
                _allItems.Add(new JunkItemModel(item));

            LowConfidenceCount = _allItems.Count(x => x.IsLowConfidence);
            OnPropertyChanged(nameof(HasLowConfidenceItems));
            OnPropertyChanged(nameof(HideLowConfidenceLabel));

            _lowConfidenceConfirmed = false;
            if (_allItems.Count > 0 && _allItems.All(x => x.IsLowConfidence))
            {
                _lowConfidenceConfirmed = true;
                HideLowConfidence = false;
                CanToggleHideLowConfidence = false;
            }
            else if (LowConfidenceCount == 0)
            {
                HideLowConfidence = true;
                CanToggleHideLowConfidence = false;
            }
            else
            {
                HideLowConfidence = !_settings.MessagesShowAllBadJunk;
                CanToggleHideLowConfidence = true;
            }

            RebuildVisibleItems();
            SelectUpToInternal(ConfidenceLevel.Good);
        }

        [RelayCommand]
        public async Task ToggleHideLowConfidenceAsync(bool hide)
        {
            if (!CanToggleHideLowConfidence)
            {
                OnPropertyChanged(nameof(HideLowConfidence));
                return;
            }

            if (!hide && !_lowConfidenceConfirmed)
            {
                var ok = await _dialogService.ConfirmLowConfidenceJunkAsync();
                if (!ok)
                {
                    HideLowConfidence = true;
                    OnPropertyChanged(nameof(HideLowConfidence));
                    return;
                }
                _lowConfidenceConfirmed = true;
            }

            HideLowConfidence = hide;
            RebuildVisibleItems();
        }

        [RelayCommand]
        public async Task SelectUpToConfidenceAsync(ConfidenceLevel level)
        {
            if (level is ConfidenceLevel.Bad or ConfidenceLevel.Questionable)
            {
                if (!await _dialogService.ConfirmLowConfidenceJunkAsync())
                    return;
            }

            SelectUpToInternal(level);
        }

        [RelayCommand]
        public async Task ShowDetailsAsync(JunkItemModel? item)
        {
            var target = item ?? FocusedItem;
            if (target == null) return;
            var details = _junkCleanupService.GetConfidenceDetails(target.Junk);
            await _dialogService.ShowJunkConfidenceDetailsAsync(details.RawConfidence, details.Positives, details.Negatives).ConfigureAwait(false);
        }

        [RelayCommand]
        public async Task OpenItemAsync(JunkItemModel? item)
        {
            var target = item ?? FocusedItem;
            if (target == null) return;
            try
            {
                target.Junk.Open();
            }
            catch (Exception ex)
            {
                await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false);
            }
        }

        [RelayCommand]
        public async Task CopySelectedToClipboardAsync(IEnumerable<JunkItemModel>? items = null)
        {
            var source = (items ?? VisibleItems.Where(x => x.IsSelected)).Select(x => x.LongDescription).ToArray();
            if (source.Length == 0) return;
            await _clipboardService.SetTextAsync(string.Join(Environment.NewLine, source)).ConfigureAwait(false);
        }

        [RelayCommand]
        public async Task ExportVisibleListAsync()
        {
            var path = await _filePickerService.PickSaveFileAsync(
                "Export Leftovers List",
                "leftovers.txt",
                new[] { new FileTypeFilter("Text File (*.txt)", ".txt") }).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(path))
                return;

            try
            {
                _exportService.ExportJunkList(VisibleItems.Select(x => x.Junk), path);
            }
            catch (Exception ex)
            {
                await _dialogService.ShowErrorAsync(Localisable.MessageBoxes_ExportFailed_Title, ex.Message).ConfigureAwait(false);
            }
        }

        [RelayCommand]
        public async Task AcceptAndRemoveAsync()
        {
            if (IsBusy) return;
            IsBusy = true;

            try
            {
                var selected = VisibleItems.Where(x => x.IsSelected).Select(x => x.Junk).ToList();
                if (selected.Count == 0)
                {
                    ConfirmedJunk = Array.Empty<IJunkResult>();
                    ReviewCompleted?.Invoke(this, false);
                    return;
                }

                var pids = _processInspector.GetRelatedProcessIds(selected);
                if (pids.Length > 0)
                {
                    var ok = await _windowService.ShowRunningProcessesWaiterAsync(pids, doNotKillSteam: false);
                    if (!ok) return;
                }

                if (selected.Any(x => x is not FileSystemJunk))
                {
                    var backupHandled = await HandleBackupAsync(selected);
                    if (!backupHandled)
                        return;
                }

                ConfirmedJunk = selected;
                ReviewCompleted?.Invoke(this, true);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        public void Cancel()
        {
            ConfirmedJunk = null;
            ReviewCompleted?.Invoke(this, false);
        }

        private async Task<bool> HandleBackupAsync(IReadOnlyList<IJunkResult> selected)
        {
            if (_settings.BackupLeftovers == YesNoAsk.No)
                return true;

            if (_settings.BackupLeftovers == YesNoAsk.Ask)
            {
                var choice = await _dialogService.ConfirmBackupLeftoversAsync().ConfigureAwait(false);
                if (choice == DialogResultChoice.No)
                    return true;
                if (choice != DialogResultChoice.Yes)
                    return false;

                return await PromptAndRunBackupLoopAsync(selected).ConfigureAwait(false);
            }

            // YesNoAsk.Yes
            if (!string.IsNullOrWhiteSpace(_settings.BackupLeftoversDirectory) &&
                Directory.Exists(_settings.BackupLeftoversDirectory))
            {
                if (await TryRunBackupAsync(_settings.BackupLeftoversDirectory, selected).ConfigureAwait(false))
                    return true;
            }

            var picked = await PromptAndRunBackupLoopAsync(selected).ConfigureAwait(false);
            if (!picked)
            {
                _settings.BackupLeftoversDirectory = string.Empty;
                _settings.BackupLeftovers = YesNoAsk.Ask;
            }
            return picked;
        }

        private async Task<bool> PromptAndRunBackupLoopAsync(IReadOnlyList<IJunkResult> selected)
        {
            while (true)
            {
                var path = await _filePickerService.PickFolderAsync(Localisable.JunkRemoveWindow_SelectBackupDirectoryTitle).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(path))
                    return false;

                if (await TryRunBackupAsync(path, selected).ConfigureAwait(false))
                {
                    _settings.BackupLeftoversDirectory = path;
                    return true;
                }
            }
        }

        private async Task<bool> TryRunBackupAsync(string backupParentPath, IReadOnlyList<IJunkResult> selected)
        {
            try
            {
                var result = await _junkBackupService.BackupItemsAsync(backupParentPath, selected).ConfigureAwait(false);
                if (result.HasFailures)
                {
                    return await _dialogService.ConfirmContinueAfterBackupFailuresAsync(result.DisplayFailedMessages).ConfigureAwait(false);
                }
                return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or FileNotFoundException)
            {
                await _dialogService.ShowErrorAsync(
                    UiStrings.GetString("UI.Junk.BackupAccessDeniedTitle", "Backup Access Denied"),
                    UiStrings.GetString("UI.Junk.BackupAccessDeniedMessage", "You do not have access to this path, choose a different path. If you use controlled folders, try turning them off or adding FU to exclusions.")).ConfigureAwait(false);
                return false;
            }
            catch (Exception ex)
            {
                await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false);
                return false;
            }
        }

        private void RebuildVisibleItems()
        {
            VisibleItems.Clear();
            foreach (var item in _allItems
                         .Where(x => !HideLowConfidence || !x.IsLowConfidence)
                         .OrderBy(x => x.ApplicationName, StringComparer.CurrentCultureIgnoreCase))
            {
                VisibleItems.Add(item);
            }
        }

        private void SelectUpToInternal(ConfidenceLevel level)
        {
            foreach (var item in VisibleItems)
                item.IsSelected = item.ConfidenceLevel >= level;
        }
    }
}
