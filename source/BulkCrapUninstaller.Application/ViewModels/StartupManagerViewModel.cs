using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UninstallTools.Startup;

namespace BulkCrapUninstaller.Application.ViewModels
{
    public partial class StartupManagerViewModel : ObservableObject
    {
        private readonly IStartupItemsService _startupService;
        private readonly IExportService _exportService;
        private readonly IDialogService _dialogService;
        private readonly IFilePickerService _filePickerService;
        private readonly IClipboardService _clipboardService;
        private readonly IProcessLauncher _processLauncher;
        private readonly ILocalizationService? _localizationService;

        private readonly object _dataLock = new();
        private List<StartupItemModel> _allModels = new();
        private IReadOnlyList<StartupItemModel> _currentFilteredSnapshot = Array.Empty<StartupItemModel>();

        public StartupManagerViewModel(
            IStartupItemsService startupService,
            IExportService exportService,
            IDialogService dialogService,
            IFilePickerService filePickerService,
            IClipboardService clipboardService,
            IProcessLauncher processLauncher,
            ILocalizationService? localizationService = null)
        {
            _startupService = startupService ?? throw new ArgumentNullException(nameof(startupService));
            _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _filePickerService = filePickerService ?? throw new ArgumentNullException(nameof(filePickerService));
            _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
            _processLauncher = processLauncher ?? throw new ArgumentNullException(nameof(processLauncher));
            _localizationService = localizationService;
        }

        public ObservableCollection<StartupItemModel> FilteredItems { get; } = new();
        public ObservableCollection<StartupItemModel> SelectedItems { get; } = new();

        /// <summary>
        /// Thread-safe immutable snapshot of the currently filtered startup items.
        /// Subscribe to <see cref="FilteredItemsChanged"/> for a single O(1) notification per load/filter.
        /// </summary>
        public IReadOnlyList<StartupItemModel> CurrentFilteredSnapshot
        {
            get { lock (_dataLock) return _currentFilteredSnapshot; }
        }

        public event EventHandler? FilteredItemsChanged;

        [ObservableProperty] private StartupFilterCategory _selectedCategory = StartupFilterCategory.All;
        [ObservableProperty] private string _searchQuery = string.Empty;
        [ObservableProperty] private bool _isLoading;
        [ObservableProperty] private bool _hasSelection;
        [ObservableProperty] private bool _canMoveToRegistry;
        [ObservableProperty] private bool _canToggleAllUsers;
        [ObservableProperty] private string _statusText = string.Empty;

        public IReadOnlyList<StartupEntryBase> AllRawEntries
        {
            get { lock (_dataLock) return _allModels.Select(m => m.Entry).ToList(); }
        }

        public IReadOnlyList<StartupFilterCategory> Categories { get; } = new[]
        {
            StartupFilterCategory.All,
            StartupFilterCategory.NormalStartup,
            StartupFilterCategory.ScheduledTasks,
            StartupFilterCategory.BrowserHelpers,
            StartupFilterCategory.Services
        };

        partial void OnSelectedCategoryChanged(StartupFilterCategory value) => ApplyFilter();
        partial void OnSearchQueryChanged(string value) => ApplyFilter();

        [RelayCommand]
        public async Task LoadItemsAsync(CancellationToken cancellationToken = default)
        {
            if (IsLoading) return;
            IsLoading = true;
            StatusText = L("UI.Startup.Loading", "Loading startup items...");
            try
            {
                // Run enumeration AND model construction completely off the UI thread,
                // then resume on the caller's SynchronizationContext (UI thread) without ConfigureAwait(false).
                var models = await Task.Run(async () =>
                {
                    var items = await _startupService.GetAllStartupItemsAsync(cancellationToken).ConfigureAwait(false);
                    var built = new List<StartupItemModel>(items.Count);
                    foreach (var entry in items)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            built.Add(new StartupItemModel(entry));
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine("Skipping unreadable startup entry: " + ex.Message);
                        }
                    }
                    return built;
                }, cancellationToken);

                lock (_dataLock)
                {
                    _allModels = models;
                }

                ApplyFilter();
            }
            catch (OperationCanceledException)
            {
                // Cancelled cleanly
            }
            catch (Exception ex)
            {
                await HandleErrorAsync(ex, "loading startup items");
            }
            finally
            {
                IsLoading = false;
            }
        }

        public void UpdateSelection(IEnumerable<StartupItemModel> selected)
        {
            SelectedItems.Clear();
            foreach (var item in selected)
                SelectedItems.Add(item);

            HasSelection = SelectedItems.Count > 0;
            CanMoveToRegistry = SelectedItems.Any(x => x.CanMoveToRegistry);
            CanToggleAllUsers = SelectedItems.Any(x => x.IsNormalStartup);
        }

        [RelayCommand]
        public Task EnableSelectedAsync() => ToggleEnabledAsync(true);

        [RelayCommand]
        public Task DisableSelectedAsync() => ToggleEnabledAsync(false);

        [RelayCommand]
        public async Task ToggleEnabledAsync(bool enable)
        {
            if (SelectedItems.Count == 0) return;

            var snapshot = SelectedItems.ToList();
            var targetDisabled = !enable;

            foreach (var item in snapshot)
            {
                try
                {
                    await Task.Run(() => item.Entry.Disabled = targetDisabled);
                    item.Refresh();
                }
                catch (Exception ex)
                {
                    item.Refresh();
                    await HandleErrorAsync(ex, enable ? "enabling startup entry" : "disabling startup entry", item.ProgramName);
                }
            }

            FilteredItemsChanged?.Invoke(this, EventArgs.Empty);
        }

        [RelayCommand]
        public async Task ToggleAllUsersAsync(bool allUsers)
        {
            if (SelectedItems.Count == 0) return;

            var snapshot = SelectedItems.ToList();
            foreach (var item in snapshot)
            {
                if (item.Entry is not UninstallTools.Startup.Normal.StartupEntry normalEntry)
                    continue;
                try
                {
                    await Task.Run(() => normalEntry.AllUsers = allUsers);
                    item.Refresh();
                }
                catch (Exception ex)
                {
                    item.Refresh();
                    await HandleErrorAsync(ex, "setting run for all users", item.ProgramName);
                }
            }

            FilteredItemsChanged?.Invoke(this, EventArgs.Empty);
        }

        [RelayCommand]
        public async Task MoveToRegistryAsync()
        {
            if (SelectedItems.Count == 0) return;
            try
            {
                var entries = SelectedItems.Select(x => x.Entry).ToList();
                await Task.Run(() => _startupService.MoveToRegistry(entries));
                await LoadItemsAsync();
            }
            catch (Exception ex)
            {
                await HandleErrorAsync(ex, "moving entry to registry");
            }
        }

        [RelayCommand]
        public async Task DeleteSelectedAsync()
        {
            if (SelectedItems.Count == 0) return;

            var confirmed = await _dialogService.ConfirmAsync(
                L("UI.Startup.DeleteTitle", "Delete Startup Items"),
                L("UI.Startup.DeleteMessage", "Are you sure you want to permanently delete the selected startup item(s)?"),
                L("UI.Startup.DeleteDetails", "This operation cannot be undone. Consider disabling or creating a backup first."),
                severity: DialogSeverity.Warning);

            if (!confirmed) return;

            var toDelete = SelectedItems.ToList();
            foreach (var item in toDelete)
            {
                try
                {
                    await Task.Run(() => item.Entry.Delete());
                }
                catch (Exception ex)
                {
                    await HandleErrorAsync(ex, "deleting startup entry", item.ProgramName);
                }
            }

            await LoadItemsAsync();
        }

        [RelayCommand]
        public async Task CreateBackupAsync()
        {
            if (SelectedItems.Count == 0) return;
            var folder = await _filePickerService.PickFolderAsync(L("UI.Startup.CreateBackup", "Create Backup..."));
            if (string.IsNullOrWhiteSpace(folder)) return;

            try
            {
                var entries = SelectedItems.Select(x => x.Entry).ToList();
                await Task.Run(() => _startupService.CreateBackup(entries, folder));
                _processLauncher.OpenFolder(folder);
            }
            catch (Exception ex)
            {
                await HandleErrorAsync(ex, "creating backup", folder);
            }
        }

        [RelayCommand]
        public async Task OpenFileLocationAsync()
        {
            if (SelectedItems.Count == 0) return;
            try
            {
                _startupService.OpenCommandFileLocations(SelectedItems.Select(x => x.Entry));
            }
            catch (Exception ex)
            {
                await HandleErrorAsync(ex, "opening file location");
            }
        }

        [RelayCommand]
        public async Task OpenLinkLocationAsync()
        {
            if (SelectedItems.Count == 0) return;
            try
            {
                _startupService.OpenStartupLocations(SelectedItems.Select(x => x.Entry));
            }
            catch (Exception ex)
            {
                await HandleErrorAsync(ex, "opening startup link location");
            }
        }

        [RelayCommand]
        public async Task RunCommandAsync()
        {
            if (SelectedItems.Count == 0) return;
            try
            {
                _startupService.RunCommands(SelectedItems.Select(x => x.Entry));
            }
            catch (Exception ex)
            {
                await HandleErrorAsync(ex, "running command");
            }
        }

        [RelayCommand]
        public async Task CopySelectedAsync()
        {
            if (SelectedItems.Count == 0) return;
            var text = string.Join(Environment.NewLine, SelectedItems.Select(x => x.Entry.ToLongString()));
            await _clipboardService.SetTextAsync(text);
        }

        [RelayCommand]
        public async Task ExportSelectedAsync()
        {
            if (SelectedItems.Count == 0) return;
            var path = await _filePickerService.PickSaveFileAsync(
                L("UI.Startup.ExportSelected", "Export Selected..."),
                "startup_items.txt",
                new[] { new FileTypeFilter("Text File (*.txt)", ".txt") });

            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                _exportService.ExportStartupList(SelectedItems.Select(x => x.Entry), path);
            }
            catch (Exception ex)
            {
                await HandleErrorAsync(ex, "exporting startup items", path);
            }
        }

        private void ApplyFilter()
        {
            List<StartupItemModel> sourceSnapshot;
            lock (_dataLock)
            {
                sourceSnapshot = _allModels.ToList();
            }

            foreach (var item in sourceSnapshot)
                item.Refresh();

            var filtered = _startupService.FilterByCategory(sourceSnapshot, SelectedCategory);
            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                filtered = filtered.Where(item =>
                    item.ProgramName.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase) ||
                    item.Command.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase) ||
                    item.FullLongName.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            lock (_dataLock)
            {
                _currentFilteredSnapshot = filtered;
            }

            FilteredItems.Clear();
            foreach (var item in filtered)
                FilteredItems.Add(item);

            StatusText = string.Format(
                CultureInfo.CurrentCulture,
                L("UI.Startup.StatusCountFormat", "{0} startup item(s) displayed"),
                filtered.Count);

            FilteredItemsChanged?.Invoke(this, EventArgs.Empty);
        }

        private string L(string key, string fallback) =>
            _localizationService?.Get(key, fallback) ?? Resources.UiStrings.GetString(key, fallback);

        private Task HandleErrorAsync(Exception ex, string context, string? extraInfo = null)
        {
            if (ex is SecurityException or UnauthorizedAccessException)
            {
                var msg = $"Access denied while {context}." + (string.IsNullOrWhiteSpace(extraInfo) ? "" : $" ({extraInfo})") +
                          $"\nError: {ex.Message}\n\n" +
                          "Possible causes: restricted permissions, WMI permissions, protected system service, or antivirus blocking.";
                return _dialogService.ShowErrorAsync(L("UI.Startup.AccessDenied", "Access Denied"), msg);
            }

            return _dialogService.ShowExceptionAsync(ex, context);
        }
    }
}
