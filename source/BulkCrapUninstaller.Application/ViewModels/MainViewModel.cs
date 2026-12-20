using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Resources;
using BulkCrapUninstaller.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Klocman.IO;
using Klocman.Native;
using Klocman.Tools;
using UninstallTools;
using UninstallTools.Lists;
using UninstallTools.Uninstaller;

namespace BulkCrapUninstaller.Application.ViewModels
{
    /// <summary>
    /// Root ViewModel for the main application workspace, coordinating discovery, filtering,
    /// 20-column presentation, grouping/sorting, treemap sync, certificate verification,
    /// uninstall workflows, registry/file tools, clipboard/exports, and settings.
    /// </summary>
    public partial class MainViewModel : ObservableObject, IDisposable
    {
        private readonly ISettingsService _settingsService;
        private readonly IAppearanceService _appearanceService;
        private readonly ILocalizationService _localizationService;
        private readonly IAppDiscoveryService _discoveryService;
        private readonly ApplicationFilterService _filterService;
        private readonly ApplicationPresentationMapper _presentationMapper;
        private readonly CertificateVerificationService _certificateService;
        private readonly IUninstallWorkflowService _uninstallWorkflow;
        private readonly IUpdateCheckService _updateCheckService;
        private readonly IExportService _exportService;
        private readonly IUsageTrackingService _usageTracking;
        private readonly IDialogService _dialogService;
        private readonly IProgressService _progressService;
        private readonly IFilePickerService _filePickerService;
        private readonly IWindowService _windowService;
        private readonly IClipboardService _clipboardService;
        private readonly IProcessLauncher _processLauncher;

        private readonly List<ApplicationListItem> _allItems = new();
        private SynchronizationContext? _uiSyncContext;
        private Action<Action>? _uiDispatcher;
        private CancellationTokenSource? _searchDebounceCts;
        private CancellationTokenSource? _refreshCts;
        private int _refreshingGuard;
        private int _pendingRefreshRequested;
        private bool _firstRefreshCompleted;
        private bool _disposed;

        public MainViewModel(
            ISettingsService settingsService,
            IAppearanceService appearanceService,
            ILocalizationService localizationService,
            IAppDiscoveryService discoveryService,
            ApplicationFilterService filterService,
            ApplicationPresentationMapper presentationMapper,
            CertificateVerificationService certificateService,
            IUninstallWorkflowService uninstallWorkflow,
            IUpdateCheckService updateCheckService,
            IExportService exportService,
            IUsageTrackingService usageTracking,
            IDialogService dialogService,
            IProgressService progressService,
            IFilePickerService filePickerService,
            IWindowService windowService,
            IClipboardService clipboardService,
            IProcessLauncher processLauncher,
            FilterSidebarViewModel filterSidebar,
            AdvancedFilterEditorViewModel advancedFilterEditor,
            TreeMapViewModel treeMap)
        {
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _appearanceService = appearanceService ?? throw new ArgumentNullException(nameof(appearanceService));
            _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
            _discoveryService = discoveryService ?? throw new ArgumentNullException(nameof(discoveryService));
            _filterService = filterService ?? throw new ArgumentNullException(nameof(filterService));
            _presentationMapper = presentationMapper ?? throw new ArgumentNullException(nameof(presentationMapper));
            _certificateService = certificateService ?? throw new ArgumentNullException(nameof(certificateService));
            _uninstallWorkflow = uninstallWorkflow ?? throw new ArgumentNullException(nameof(uninstallWorkflow));
            _updateCheckService = updateCheckService ?? throw new ArgumentNullException(nameof(updateCheckService));
            _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
            _usageTracking = usageTracking ?? throw new ArgumentNullException(nameof(usageTracking));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _progressService = progressService ?? throw new ArgumentNullException(nameof(progressService));
            _filePickerService = filePickerService ?? throw new ArgumentNullException(nameof(filePickerService));
            _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
            _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
            _processLauncher = processLauncher ?? throw new ArgumentNullException(nameof(processLauncher));

            FilterSidebar = filterSidebar ?? throw new ArgumentNullException(nameof(filterSidebar));
            AdvancedFilterEditor = advancedFilterEditor ?? throw new ArgumentNullException(nameof(advancedFilterEditor));
            TreeMap = treeMap ?? throw new ArgumentNullException(nameof(treeMap));

            _certificateService.UninstallerFileLock = _uninstallWorkflow.PublicUninstallLock;
            _certificateService.IsUninstallRunningCheck = () => _uninstallWorkflow.IsUninstallRunning;
            _certificateService.BatchUpdated += OnCertificateBatchUpdated;
            _certificateService.ProgressChanged += OnCertificateProgressChanged;

            _uninstallWorkflow.ApplicationLockChanged += (_, locked) => RunOnUiThread(() => IsApplicationLocked = locked || IsRefreshing);
            _uninstallWorkflow.EntriesUninstalled += (_, removed) => RunOnUiThread(() => RemoveUninstalledEntriesImmediately(removed));
            _uninstallWorkflow.ListRefreshRequested += (_, _) => RequestCoalescedRefresh();

            FilterSidebar.SwitchToAdvancedFilteringRequested += (_, _) => SwitchToAdvancedFiltering();
            AdvancedFilterEditor.ActiveListChanged += OnAdvancedFilterListChanged;
            AdvancedFilterEditor.FiltersModified += (_, _) => ApplyFilteringAndSorting();
            TreeMap.SelectionRequested += OnTreeMapSelectionRequested;

            Settings.PropertyChanged += OnSettingsPropertyChanged;
            _localizationService.CultureChanged += OnCultureChanged;
            _uiSyncContext = SynchronizationContext.Current;
            RefreshTitleBarText();
        }

        public AppSettings Settings => _settingsService.Settings;
        public FilterSidebarViewModel FilterSidebar { get; }
        public AdvancedFilterEditorViewModel AdvancedFilterEditor { get; }
        public TreeMapViewModel TreeMap { get; }

        public BulkObservableCollection<ApplicationListItem> FilteredApplications { get; } = new();
        public BulkObservableCollection<ApplicationGroup> GroupedApplications { get; } = new();
        public ObservableCollection<ApplicationListItem> SelectedApplications { get; } = new();
        public IReadOnlyList<ApplicationListItem> CurrentFilteredSnapshot { get; private set; } = Array.Empty<ApplicationListItem>();

        [ObservableProperty] private string _titleBarText = AppEnvironment.ProductName;
        [ObservableProperty] private bool _isRefreshing;
        [ObservableProperty] private bool _isApplicationLocked;
        [ObservableProperty] private string _statusText = Localisable.MainWindow_Statusbar_StatusReady;
        [ObservableProperty] private string _selectedSizeText = string.Empty;
        [ObservableProperty] private string _totalSummaryText = string.Empty;
        [ObservableProperty] private int _totalApplicationCount;
        [ObservableProperty] private int _filteredApplicationCount;
        [ObservableProperty] private int _selectedApplicationCount;
        [ObservableProperty] private int _certVerificationRemaining;
        [ObservableProperty] private bool _isVerifyingCertificates;
        [ObservableProperty] private bool _isAdvancedFilteringActive;
        [ObservableProperty] private bool _isDebugMode;
        [ObservableProperty] private bool _isInstalled;

        // Search bar state
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private ComparisonMethod _searchComparisonMethod = ComparisonMethod.Any;
        [ObservableProperty] private string? _searchTargetPropertyId;
        [ObservableProperty] private bool _searchInvertResults;

        // Sorting
        [ObservableProperty] private ApplicationColumnId _sortColumn = ApplicationColumnId.DisplayName;
        [ObservableProperty] private ListSortDirectionMode _sortDirection = ListSortDirectionMode.Ascending;

        // Selection capability flags
        [ObservableProperty] private bool _hasSelection;
        [ObservableProperty] private bool _hasSingleSelection;
        [ObservableProperty] private bool _canModifySelected;
        [ObservableProperty] private bool _canMsiUninstallSelected;
        [ObservableProperty] private bool _canDisableAutostartSelected;
        [ObservableProperty] private bool _canExportStoreAppsPowerShell;
        [ObservableProperty] private bool _canOpenInRegedit;
        [ObservableProperty] private bool _isDismAvailable = DismTools.DismIsAvailable;
        [ObservableProperty] private bool _canInstallNet35 = DismTools.DismIsAvailable && !WindowsTools.CheckNetFramework35Installed();
        [ObservableProperty] private bool _isSysRestoreAvailable = SysRestore.SysRestoreAvailable();

        public IReadOnlyList<ApplicationUninstallerEntry> AllEntries => _allItems.Select(x => x.Entry).ToList();
        public IReadOnlyList<ApplicationUninstallerEntry> FilteredEntries => FilteredApplications.Select(x => x.Entry).ToList();
        public IReadOnlyList<ApplicationUninstallerEntry> SelectedEntries => SelectedApplications.Select(x => x.Entry).ToList();

        public event EventHandler? FocusSearchBoxRequested;
        public event EventHandler<IReadOnlyList<ApplicationListItem>>? SelectionSynchronizedFromTreeMap;
        public event EventHandler? ApplicationItemsUpdated;
        public event EventHandler? ApplicationsRefreshed;
        public event EventHandler<IReadOnlyList<ApplicationListItem>>? CertificateItemsUpdated;

        /// <summary>
        /// Registers a UI-thread dispatcher (e.g. WinUI DispatcherQueue.TryEnqueue) so background
        /// certificate verification and search debounce callbacks never touch bound items off-thread.
        /// </summary>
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

        private Task RunOnUiThreadAsync(Action action)
        {
            if (_disposed) return Task.CompletedTask;
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            RunOnUiThread(() =>
            {
                try
                {
                    action();
                    tcs.TrySetResult();
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            });
            return tcs.Task;
        }

        private Task<T> RunOnUiThreadAsync<T>(Func<T> func)
        {
            if (_disposed) return Task.FromResult(default(T)!);
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            RunOnUiThread(() =>
            {
                try
                {
                    tcs.TrySetResult(func());
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            });
            return tcs.Task;
        }

        public async Task InitializeAsync(string[]? commandLineArgs = null)
        {
            _uiSyncContext ??= SynchronizationContext.Current;
            IsDebugMode = AppEnvironment.IsDebugEnabled(Settings.Debug);
            IsInstalled = AppEnvironment.IsInstalled;
            if (IsDebugMode)
                Settings.AdvancedSimulate = true;

            _appearanceService.ApplyAll(
                Settings.AppThemeMode,
                Settings.AccentColorMode,
                Settings.CustomAccentColorHex,
                Settings.WindowBackdropMaterial);

            _certificateService.LoadCacheIfEnabled();

            RefreshTitleBarText();
            await RefreshApplicationsAsync();

            // Handle startup .bcul argument or default list
            var startupBcul = StartupArgumentTools.GetStartupUninstallListPath(commandLineArgs);
            if (!string.IsNullOrEmpty(startupBcul))
            {
                try { await RunOnUiThreadAsync(() => AdvancedFilterEditor.LoadUninstallListFromFile(startupBcul)); }
                catch (Exception ex) { await _dialogService.ShowExceptionAsync(ex); }
            }
            else if (!AdvancedFilterEditor.IsActive && Settings.MiscAutoLoadDefaultList && File.Exists(AppEnvironment.DefaultUninstallListPath))
            {
                try { await RunOnUiThreadAsync(() => AdvancedFilterEditor.LoadUninstallListFromFile(AppEnvironment.DefaultUninstallListPath)); }
                catch (Exception ex) { await _dialogService.ShowExceptionAsync(ex); }
            }

            if (Settings.MiscFirstRun)
            {
                await _windowService.ShowFirstStartWizardAsync(canCancel: false);
            }

            if (_settingsService.IsAfterUpgrade || Settings.MiscFirstRun)
            {
                await _windowService.ShowNewsDialogAsync();
            }

            if (Settings.MiscCheckForUpdates && _processLauncher.IsNetworkAvailable())
            {
                _ = CheckForUpdatesInBackgroundAsync();
            }
        }

        private void RequestCoalescedRefresh()
        {
            if (_disposed) return;

            if (Volatile.Read(ref _refreshingGuard) != 0)
            {
                // A refresh is already in flight; coalesce so an authoritative post-uninstall rescan
                // runs immediately after the current pass finishes instead of being silently dropped.
                Interlocked.Exchange(ref _pendingRefreshRequested, 1);
                return;
            }

            RunOnUiThread(() => _ = RefreshApplicationsAsync());
        }

        private void RemoveUninstalledEntriesImmediately(IReadOnlyList<ApplicationUninstallerEntry> removedEntries)
        {
            if (_disposed || removedEntries == null || removedEntries.Count == 0 || _allItems.Count == 0)
                return;

            var removedSet = new HashSet<ApplicationUninstallerEntry>(removedEntries);
            var removedRegPaths = new HashSet<string>(
                removedEntries.Where(e => !string.IsNullOrWhiteSpace(e.RegistryPath)).Select(e => e.RegistryPath!),
                StringComparer.OrdinalIgnoreCase);

            var removedCount = _allItems.RemoveAll(item =>
                removedSet.Contains(item.Entry) ||
                (!string.IsNullOrWhiteSpace(item.Entry.RegistryPath) && removedRegPaths.Contains(item.Entry.RegistryPath!)));

            if (removedCount <= 0)
                return;

            for (var i = SelectedApplications.Count - 1; i >= 0; i--)
            {
                var entry = SelectedApplications[i].Entry;
                if (removedSet.Contains(entry) ||
                    (!string.IsNullOrWhiteSpace(entry.RegistryPath) && removedRegPaths.Contains(entry.RegistryPath!)))
                {
                    SelectedApplications.RemoveAt(i);
                }
            }

            TotalApplicationCount = _allItems.Count;
            ApplyFilteringAndSorting();
            UpdateStatusAndSelectionFlags();
            ApplicationsRefreshed?.Invoke(this, EventArgs.Empty);
        }

        [RelayCommand]
        public void CancelRefresh()
        {
            try { _refreshCts?.Cancel(); } catch (ObjectDisposedException) { }
        }

        [RelayCommand]
        public async Task RefreshApplicationsAsync()
        {
            if (_disposed) return;
            if (Interlocked.CompareExchange(ref _refreshingGuard, 1, 0) != 0)
                return;

            var rerunAfterFinish = false;
            try
            {
                _certificateService.Stop();
                _refreshCts?.Cancel();
                _refreshCts?.Dispose();
                _refreshCts = new CancellationTokenSource();
                var refreshToken = _refreshCts.Token;

                await RunOnUiThreadAsync(() =>
                {
                    IsRefreshing = true;
                    IsApplicationLocked = true;
                    StatusText = Localisable.LoadingDialogTitlePopulatingList;
                }).ConfigureAwait(false);

                IReadOnlyList<ApplicationUninstallerEntry>? discoveredEntries = null;
                var cancelled = false;

                var error = await _progressService.RunWithProgressAsync(
                    Localisable.LoadingDialogTitlePopulatingList,
                    async reporter =>
                    {
                        var progress = new Progress<AppDiscoveryProgress>(p =>
                        {
                            if (p.TotalCount > 0)
                                reporter.SetPrimaryProgress(p.CurrentCount, p.TotalCount, p.Message);
                            else
                                reporter.SetPrimaryIndeterminate(p.Message);

                            if (p.InnerTotalCount > 0)
                            {
                                reporter.SetSecondaryVisible(true);
                                reporter.SetSecondaryProgress(p.InnerCurrentCount, p.InnerTotalCount, p.InnerMessage);
                            }
                        });

                        using var linked = CancellationTokenSource.CreateLinkedTokenSource(refreshToken, reporter.CancellationToken);
                        try
                        {
                            var found = await _discoveryService.DiscoverApplicationsAsync(progress, linked.Token).ConfigureAwait(false);
                            if (linked.IsCancellationRequested)
                            {
                                cancelled = true;
                                return;
                            }
                            discoveredEntries = found;
                        }
                        catch (OperationCanceledException)
                        {
                            cancelled = true;
                            throw;
                        }
                    }).ConfigureAwait(false);

                if (error is OperationCanceledException || refreshToken.IsCancellationRequested)
                    cancelled = true;

                if (cancelled)
                {
                    // Preserve pre-refresh list, colors, selection, and summary cleanly without clearing!
                    await RunOnUiThreadAsync(() =>
                    {
                        if (Settings.AdvancedTestCertificates && FilteredApplications.Count > 0)
                        {
                            var unverified = FilteredEntries.Where(e => e.IsCertificateValid(true) == null).ToList();
                            if (unverified.Count > 0)
                                _certificateService.EnqueueRange(unverified);
                        }
                    }).ConfigureAwait(false);
                    return;
                }

                if (error != null)
                {
                    await _dialogService.ShowExceptionAsync(error).ConfigureAwait(false);
                    if (discoveredEntries == null)
                        return;
                }

                var entries = discoveredEntries ?? Array.Empty<ApplicationUninstallerEntry>();

                // Pre-hydrate cached certificates before creating list items so initial HighlightKind
                // is immediately accurate (prevents post-uninstall colorless rows before async cert pass).
                _certificateService.PrePopulateFromCache(entries);

                var builtItems = new List<ApplicationListItem>(entries.Count);
                foreach (var entry in entries)
                {
                    builtItems.Add(new ApplicationListItem(entry, _presentationMapper));
                }

                await RunOnUiThreadAsync(() =>
                {
                    _allItems.Clear();
                    _allItems.AddRange(builtItems);

                    TotalApplicationCount = _allItems.Count;
                    FilterSidebar.UpdateAvailableCategories(entries);

                    if (!_firstRefreshCompleted)
                    {
                        _firstRefreshCompleted = true;
                        SortColumn = Enum.IsDefined(typeof(ApplicationColumnId), Settings.UninstallerListSortColumn)
                            ? (ApplicationColumnId)Settings.UninstallerListSortColumn
                            : ApplicationColumnId.DisplayName;
                        SortDirection = Settings.UninstallerListSortDirection == ListSortDirectionMode.None
                            ? ListSortDirectionMode.Ascending
                            : Settings.UninstallerListSortDirection;
                    }

                    ApplyFilteringAndSorting();
                    ApplicationsRefreshed?.Invoke(this, EventArgs.Empty);
                }).ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    await RunOnUiThreadAsync(() =>
                    {
                        IsRefreshing = false;
                        IsApplicationLocked = _uninstallWorkflow.IsUninstallRunning;
                        UpdateStatusAndSelectionFlags();
                    }).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Exchange(ref _refreshingGuard, 0);
                    rerunAfterFinish = Interlocked.Exchange(ref _pendingRefreshRequested, 0) != 0 && !_disposed;
                }
            }

            if (rerunAfterFinish)
            {
                RunOnUiThread(() => _ = RefreshApplicationsAsync());
            }
        }

        partial void OnSearchTextChanged(string value) => ScheduleSearchRefresh();
        partial void OnSearchComparisonMethodChanged(ComparisonMethod value) => ScheduleSearchRefresh();
        partial void OnSearchTargetPropertyIdChanged(string? value) => ScheduleSearchRefresh();
        partial void OnSearchInvertResultsChanged(bool value) => ScheduleSearchRefresh();

        private void ScheduleSearchRefresh()
        {
            _filterService.SetSearch(SearchText, SearchComparisonMethod, SearchTargetPropertyId, SearchInvertResults);
            _searchDebounceCts?.Cancel();
            _searchDebounceCts?.Dispose();
            _searchDebounceCts = new CancellationTokenSource();
            var ct = _searchDebounceCts.Token;

            if (string.IsNullOrEmpty(SearchText))
            {
                RunOnUiThread(ApplyFilteringAndSorting);
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(160, ct).ConfigureAwait(false);
                    if (!ct.IsCancellationRequested && !_disposed)
                        RunOnUiThread(ApplyFilteringAndSorting);
                }
                catch (OperationCanceledException)
                {
                }
            }, ct);
        }

        public void ApplyFilteringAndSorting()
        {
            if (_disposed) return;

            _filterService.SetSearch(SearchText, SearchComparisonMethod, SearchTargetPropertyId, SearchInvertResults);
            _filterService.FilteringOverride = AdvancedFilterEditor.CurrentList;

            var matched = _allItems.Where(item => _filterService.Matches(item.Entry));

            IOrderedEnumerable<ApplicationListItem> ordered = SortDirection == ListSortDirectionMode.Descending
                ? matched.OrderByDescending(i => i.GetSortKey(SortColumn))
                         .ThenBy(i => i.Publisher, StringComparer.CurrentCultureIgnoreCase)
                : matched.OrderBy(i => i.GetSortKey(SortColumn))
                         .ThenBy(i => i.Publisher, StringComparer.CurrentCultureIgnoreCase);

            var finalList = ordered.ToList();
            CurrentFilteredSnapshot = finalList;
            FilteredApplications.ReplaceRange(finalList);

            FilteredApplicationCount = finalList.Count;

            if (Settings.UninstallerListUseGroups)
            {
                var groups = finalList
                    .GroupBy(i => i.GetGroupKey(SortColumn))
                    .Select(g => new ApplicationGroup(g.Key, g.ToList()))
                    .ToList();
                GroupedApplications.ReplaceRange(groups);
            }
            else if (GroupedApplications.Count > 0)
            {
                GroupedApplications.Clear();
            }

            var filteredTotalSize = FileSize.SumFileSizes(finalList.Select(x => x.Entry.EstimatedSize));
            TotalSummaryText = string.Format(CultureInfo.CurrentCulture, Localisable.MainWindow_Statusbar_Total, finalList.Count, filteredTotalSize);

            TreeMap.Populate(finalList.Select(x => x.Entry));

            if (Settings.AdvancedTestCertificates && finalList.Count > 0)
                _certificateService.EnqueueRange(finalList.Select(x => x.Entry));

            ApplicationItemsUpdated?.Invoke(this, EventArgs.Empty);
        }

        [RelayCommand]
        public void SortByColumn(ApplicationColumnId column)
        {
            if (SortColumn == column)
            {
                SortDirection = SortDirection == ListSortDirectionMode.Ascending
                    ? ListSortDirectionMode.Descending
                    : ListSortDirectionMode.Ascending;
            }
            else
            {
                SortColumn = column;
                SortDirection = ListSortDirectionMode.Ascending;
            }

            Settings.UninstallerListSortColumn = (int)SortColumn;
            Settings.UninstallerListSortDirection = SortDirection;
            ApplyFilteringAndSorting();
        }

        public void UpdateSelection(IEnumerable<ApplicationListItem> selectedItems)
        {
            SelectedApplications.Clear();
            foreach (var item in selectedItems)
                SelectedApplications.Add(item);

            TreeMap.SetSelectedEntries(SelectedApplications.Select(x => x.Entry));
            UpdateStatusAndSelectionFlags();
        }

        [RelayCommand]
        public void SelectAll()
        {
            if (Settings.UninstallerListUseCheckboxes)
            {
                foreach (var item in FilteredApplications) item.IsChecked = true;
            }
            UpdateSelection(FilteredApplications.ToList());
        }

        [RelayCommand]
        public void SelectNone()
        {
            if (Settings.UninstallerListUseCheckboxes)
            {
                foreach (var item in FilteredApplications) item.IsChecked = false;
            }
            UpdateSelection(Array.Empty<ApplicationListItem>());
        }

        [RelayCommand]
        public void InvertSelection()
        {
            var currentSet = new HashSet<ApplicationListItem>(SelectedApplications);
            var inverted = FilteredApplications.Where(i => !currentSet.Contains(i)).ToList();
            if (Settings.UninstallerListUseCheckboxes)
            {
                foreach (var item in FilteredApplications)
                    item.IsChecked = !currentSet.Contains(item);
            }
            UpdateSelection(inverted);
        }

        [RelayCommand]
        public void ApplyFilterPreset(FilterPreset preset)
        {
            if (AdvancedFilterEditor.IsActive)
                _ = AdvancedFilterEditor.CloseAdvancedFilteringAsync();

            _filterService.ApplyPreset(preset);
            SearchText = _filterService.SearchCondition.FilterText ?? string.Empty;
            SearchComparisonMethod = _filterService.SearchCondition.ComparisonMethod;
            SearchTargetPropertyId = _filterService.SearchCondition.TargetPropertyId;
            SearchInvertResults = _filterService.SearchCondition.InvertResults;
            ApplyFilteringAndSorting();
        }

        [RelayCommand]
        public void SwitchToAdvancedFiltering()
        {
            var equivalent = _filterService.GenerateEquivalentFilter();
            AdvancedFilterEditor.LoadUninstallList(new UninstallList(equivalent));
        }

        [RelayCommand]
        public void AddSelectedToAdvancedFilter(bool exclude)
        {
            if (!AdvancedFilterEditor.IsActive) return;
            AdvancedFilterEditor.AddEntriesAsFilters(SelectedEntries, exclude);
        }

        [RelayCommand]
        public void FocusSearch() => FocusSearchBoxRequested?.Invoke(this, EventArgs.Empty);

        // --- Core Uninstall Operations ---
        [RelayCommand]
        public Task UninstallSelectedAsync() =>
            _uninstallWorkflow.RunBulkUninstallAsync(SelectedEntries, AllEntries, quiet: false);

        [RelayCommand]
        public Task QuietUninstallSelectedAsync() =>
            _uninstallWorkflow.RunBulkUninstallAsync(SelectedEntries, AllEntries, quiet: true);

        [RelayCommand]
        public Task ManualUninstallSelectedAsync() =>
            _uninstallWorkflow.RunManualUninstallAsync(SelectedEntries, AllEntries);

        [RelayCommand]
        public Task ModifySelectedAsync() =>
            _uninstallWorkflow.RunModifyAsync(SelectedEntries);

        [RelayCommand]
        public Task MsiInstallModifyAsync() =>
            _uninstallWorkflow.RunMsiUninstallAsync(MsiUninstallModes.InstallModify, SelectedEntries);

        [RelayCommand]
        public Task MsiUninstallAsync() =>
            _uninstallWorkflow.RunMsiUninstallAsync(MsiUninstallModes.Uninstall, SelectedEntries);

        [RelayCommand]
        public Task MsiQuietUninstallAsync() =>
            _uninstallWorkflow.RunMsiUninstallAsync(MsiUninstallModes.QuietUninstall, SelectedEntries);

        public Task HandleItemDoubleClickAsync(ApplicationListItem? item)
        {
            if (item == null) return Task.CompletedTask;
            if (!SelectedApplications.Contains(item))
                UpdateSelection(new[] { item });

            return Settings.UninstallerListDoubleClickAction switch
            {
                UninstallerListDoubleClickAction.OpenProperties => OpenPropertiesAsync(),
                UninstallerListDoubleClickAction.Uninstall => UninstallSelectedAsync(),
                _ => Task.CompletedTask
            };
        }

        // --- Entry Management & Registry ---
        [RelayCommand]
        public async Task RenameSelectedAsync()
        {
            var selected = SelectedEntries;
            if (selected.Count != 1)
            {
                await _dialogService.ShowInfoAsync(
                    Localisable.MessageBoxes_CanSelectOnlyOneItemInfo_Title,
                    Localisable.MessageBoxes_CanSelectOnlyOneItemInfo_Message).ConfigureAwait(false);
                return;
            }

            var entry = selected[0];
            if (!Settings.AdvancedDisableProtection && entry.IsProtected)
            {
                await _dialogService.ShowErrorAsync(
                    Localisable.MessageBoxes_Title_Modify_protected_items,
                    string.Format(Localisable.MessageBoxes_ProtectedItemError_Message, entry.DisplayName)).ConfigureAwait(false);
                return;
            }

            if (!entry.IsRegistered)
            {
                await _dialogService.ShowErrorAsync(
                    Localisable.MessageBoxes_CantRenameUninstallerKind_Title,
                    string.Format(Localisable.MessageBoxes_CantRenameUninstallerKind_Details, entry.DisplayName, entry.UninstallerKind)).ConfigureAwait(false);
                return;
            }

            var newName = await _dialogService.PromptTextAsync(
                Localisable.MainWindow_Rename_Title,
                string.Format(CultureInfo.InvariantCulture, Localisable.MainWindow_Rename_Description, entry.DisplayName),
                entry.DisplayName).ConfigureAwait(false);

            if (newName == null) return;

            try
            {
                if (entry.Rename(newName))
                    await RefreshApplicationsAsync().ConfigureAwait(false);
                else
                    await _dialogService.ShowErrorAsync(Localisable.MessageBoxes_Title_Rename_uninstaller, Localisable.MessageBoxes_InvalidNewEntryName_Message).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false);
            }
        }

        [RelayCommand]
        public async Task EditCustomNoteAsync()
        {
            var selected = SelectedApplications.ToList();
            if (selected.Count == 0) return;

            var title = selected.Count == 1 ? selected[0].DisplayName : $"{selected.Count} items";
            var existingNote = selected.Count == 1
                ? selected[0].CustomNote
                : (selected.All(x => x.CustomNote == selected[0].CustomNote) ? selected[0].CustomNote : string.Empty);

            var updated = await _windowService.ShowCustomNoteDialogAsync(title, existingNote).ConfigureAwait(false);
            if (updated == null) return;

            await RunOnUiThreadAsync(() =>
            {
                foreach (var item in selected)
                {
                    item.Entry.CustomNote = updated;
                    item.RefreshPresentation();
                }
            }).ConfigureAwait(false);
        }

        [RelayCommand]
        public async Task DisableAutostartSelectedAsync()
        {
            var selected = SelectedApplications.ToList();
            foreach (var item in selected)
            {
                if (item.Entry.StartupEntries == null) continue;
                foreach (var se in item.Entry.StartupEntries)
                {
                    try { se.Disabled = true; }
                    catch (Exception ex) { await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false); }
                }
                await RunOnUiThreadAsync(() => item.RefreshPresentation()).ConfigureAwait(false);
            }
            await RunOnUiThreadAsync(UpdateStatusAndSelectionFlags).ConfigureAwait(false);
        }

        [RelayCommand]
        public async Task DeleteRegistryEntriesAsync()
        {
            var items = SelectedEntries.ToList();
            if (items.Count == 0) return;

            if (!Settings.AdvancedDisableProtection)
            {
                var protectedItems = items.Where(x => x.IsProtected).ToList();
                if (protectedItems.Count > 0)
                {
                    var choice = await _dialogService.ShowProtectedItemsWarningAsync(
                        protectedItems.Select(x => x.DisplayName).ToList()).ConfigureAwait(false);
                    if (choice == DialogResultChoice.Cancel) return;
                    items = items.Where(x => !x.IsProtected).ToList();
                }
            }

            if (items.Count == 0) return;
            if (!await _dialogService.ConfirmDeleteRegistryKeysAsync(items.Select(x => x.DisplayName).ToList()).ConfigureAwait(false))
                return;

            foreach (var item in items)
            {
                try
                {
                    if (item.IsRegistered)
                        RegistryTools.RemoveRegistryKey(item.RegistryPath);
                }
                catch (Exception ex)
                {
                    await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false);
                }
            }

            await RefreshApplicationsAsync().ConfigureAwait(false);
        }

        [RelayCommand]
        public async Task BackupRegistrySelectedAsync()
        {
            var selected = SelectedEntries;
            if (selected.Count == 0) return;

            var path = await _filePickerService.PickSaveFileAsync(
                "Backup Registry Entries",
                "bcu_registry_backup.reg",
                new[] { new FileTypeFilter("Registry File (*.reg)", ".reg") }).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                _exportService.ExportRegistryBackup(selected, path);
            }
            catch (Exception ex)
            {
                await _dialogService.ShowErrorAsync(Localisable.MessageBoxes_ExportFailed_Title, ex.Message).ConfigureAwait(false);
            }
        }

        [RelayCommand]
        public async Task OpenInRegeditAsync()
        {
            var target = SelectedEntries.FirstOrDefault(x => x.RegKeyStillExists());
            if (target == null) return;
            if (!_processLauncher.OpenRegeditAt(target.RegistryPath))
                await _dialogService.ShowErrorAsync(
                    UiStrings.GetString("UI.Dialog.RegeditFailed.Title", "Registry Editor"),
                    UiStrings.GetString("UI.Dialog.RegeditFailed.Message", "Failed to open key in Registry Editor.")).ConfigureAwait(false);
        }

        [RelayCommand]
        public void TakeOwnership(string? directoryPath)
        {
            if (!string.IsNullOrWhiteSpace(directoryPath))
                _processLauncher.TakeOwnershipOfDirectory(directoryPath);
        }

        public IReadOnlyList<string> GetSelectedOwnershipDirectories()
        {
            return SelectedEntries
                .SelectMany(x => new[] { x.InstallLocation, x.UninstallerLocation })
                .Where(d => !string.IsNullOrEmpty(d))
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public IReadOnlyList<string> GetSelectedExecutables()
        {
            if (SelectedEntries.Count != 1)
                return Array.Empty<string>();
            return SelectedEntries[0].GetSortedExecutables().ToList();
        }

        [RelayCommand]
        public void RunExecutable(string? executablePath)
        {
            if (!string.IsNullOrWhiteSpace(executablePath))
                _processLauncher.StartProcess(executablePath, useShellExecute: true);
        }

        // --- Folders, Web & Online Search ---
        [RelayCommand]
        public Task OpenInstallLocationsAsync() =>
            OpenDirectoriesAsync(SelectedEntries.Select(x => x.InstallLocation));

        [RelayCommand]
        public Task OpenInstallSourcesAsync() =>
            OpenDirectoriesAsync(SelectedEntries.Select(x => x.InstallSource));

        [RelayCommand]
        public async Task OpenUninstallerLocationsAsync()
        {
            var targets = SelectedEntries.Where(x => !string.IsNullOrEmpty(x.UninstallerFullFilename)).ToList();
            if (targets.Count == 0) return;

            if (targets.Count > 1 &&
                !await _dialogService.ConfirmOpenMultipleItemsAsync(
                    UiStrings.GetString("UI.Dialog.OpenLocations.Title", "Open Locations"),
                    string.Format(UiStrings.GetString("UI.Dialog.OpenLocations.MessageFormat", "Open {0} location(s)?"), targets.Count),
                    targets.Count).ConfigureAwait(false))
                return;

            foreach (var entry in targets)
            {
                if (File.Exists(entry.UninstallerFullFilename))
                    _processLauncher.OpenExplorerFocusedOn(entry.UninstallerFullFilename);
                else if (!string.IsNullOrEmpty(entry.UninstallerLocation))
                    _processLauncher.OpenFolder(entry.UninstallerLocation);
            }
        }

        [RelayCommand]
        public async Task OpenAboutUrlsAsync()
        {
            var urls = SelectedEntries.Select(x => x.GetAboutUri()?.AbsoluteUri).Where(u => !string.IsNullOrEmpty(u)).Cast<string>().ToList();
            await OpenUrlsAsync(urls).ConfigureAwait(false);
        }

        [RelayCommand]
        public async Task SearchOnlineAsync(OnlineSearchEngine engine)
        {
            var urls = OnlineSearchTools.BuildSearchUrls(SelectedEntries, engine);
            await OpenUrlsAsync(urls).ConfigureAwait(false);
        }

        // --- Clipboard ---
        [RelayCommand] public Task CopyFullInfoAsync() => CopyTextAsync(_exportService.FormatFullInformation(SelectedEntries));
        [RelayCommand] public Task CopyNamesAsync() => CopyTextAsync(_exportService.FormatNames(SelectedEntries));
        [RelayCommand] public Task CopyGuidsAsync() => CopyTextAsync(_exportService.FormatGuids(SelectedEntries));
        [RelayCommand] public Task CopyRegistryPathsAsync() => CopyTextAsync(_exportService.FormatRegistryPaths(SelectedEntries));
        [RelayCommand] public Task CopyUninstallStringsAsync() => CopyTextAsync(_exportService.FormatUninstallStrings(SelectedEntries));

        [RelayCommand]
        public Task OpenAdvancedClipboardCopyAsync() =>
            SelectedEntries.Count > 0 ? _windowService.ShowAdvancedClipboardCopyAsync(SelectedEntries) : Task.CompletedTask;

        // --- Exports ---
        [RelayCommand]
        public async Task ExportSelectedXmlAsync()
        {
            if (SelectedEntries.Count == 0) return;
            var path = await _filePickerService.PickSaveFileAsync(
                "Export Applications",
                "applications.xml",
                new[] { new FileTypeFilter("XML File (*.xml)", ".xml"), new FileTypeFilter("JSON File (*.json)", ".json") }).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    _exportService.ExportJson(SelectedEntries, path);
                else
                    _exportService.ExportXml(SelectedEntries, path);
            }
            catch (Exception ex)
            {
                await _dialogService.ShowErrorAsync(Localisable.MessageBoxes_ExportFailed_Title, ex.Message).ConfigureAwait(false);
            }
        }

        [RelayCommand]
        public async Task ExportBatchScriptAsync()
        {
            if (SelectedEntries.Count == 0) return;
            var path = await _filePickerService.PickSaveFileAsync(
                "Export Batch Uninstall Script",
                "uninstall.bat",
                new[] { new FileTypeFilter("Batch Script (*.bat)", ".bat") },
                WindowsTools.GetEnvironmentPath(CSIDL.CSIDL_DESKTOPDIRECTORY)).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(path)) return;
            try { _exportService.ExportBatchUninstallScript(SelectedEntries, path); }
            catch (Exception ex) { await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false); }
        }

        [RelayCommand]
        public async Task ExportStoreAppsPowerShellAsync()
        {
            if (!CanExportStoreAppsPowerShell) return;
            var path = await _filePickerService.PickSaveFileAsync(
                "Export Store Apps PowerShell Remove Script",
                "remove_store_apps.ps1",
                new[] { new FileTypeFilter("PowerShell Script (*.ps1)", ".ps1") },
                WindowsTools.GetEnvironmentPath(CSIDL.CSIDL_DESKTOPDIRECTORY)).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(path)) return;
            try { _exportService.ExportStoreAppPowerShellScript(SelectedEntries, path); }
            catch (Exception ex) { await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false); }
        }

        // --- Secondary Windows & System Tools ---
        [RelayCommand]
        public Task OpenPropertiesAsync() =>
            SelectedEntries.Count > 0 ? _windowService.ShowPropertiesAsync(SelectedEntries) : Task.CompletedTask;

        [RelayCommand]
        public async Task OpenStartupManagerAsync()
        {
            var results = await _windowService.ShowStartupManagerAsync().ConfigureAwait(false);
            if (results != null)
            {
                await RunOnUiThreadAsync(() => StatusText = Localisable.MainWindow_Statusbar_RefreshingStartup).ConfigureAwait(false);
                var entriesSnapshot = await RunOnUiThreadAsync(() => AllEntries).ConfigureAwait(false);
                await Task.Run(() => _discoveryService.ReassignStartupEntries(entriesSnapshot, results)).ConfigureAwait(false);
                await RunOnUiThreadAsync(() =>
                {
                    foreach (var item in _allItems)
                        item.RefreshPresentation();
                    UpdateStatusAndSelectionFlags();
                }).ConfigureAwait(false);
            }
        }

        [RelayCommand]
        public Task CleanUpProgramFilesAsync() =>
            _uninstallWorkflow.RunProgramFilesCleanupAsync(AllEntries);

        [RelayCommand]
        public async Task OpenTargetWindowAsync()
        {
            var dirs = await _windowService.ShowTargetWindowAsync().ConfigureAwait(false);
            if (dirs == null || dirs.Count == 0) return;

            var apps = await _uninstallWorkflow.ResolveAppsFromDirectoriesAsync(
                AllEntries,
                dirs.Select(d => new DirectoryInfo(d))).ConfigureAwait(false);

            if (apps.Count == 0)
            {
                await _dialogService.ShowWarningAsync(
                    Localisable.MessageBoxes_UninstallFromDirectory_Title,
                    Localisable.MessageBoxes_UninstallFromDirectoryNothingFound_Message).ConfigureAwait(false);
                return;
            }

            await _uninstallWorkflow.RunBulkUninstallAsync(apps, AllEntries, quiet: true).ConfigureAwait(false);
        }

        [RelayCommand]
        public Task UninstallFromDirectoryAsync() =>
            _uninstallWorkflow.RunUninstallFromDirectoryAsync(AllEntries);

        [RelayCommand]
        public void OpenTroubleshooter()
        {
            var path = AppEnvironment.GetBundledFilePath(AppLinks.TroubleshooterDiagcabFilename);
            if (!string.IsNullOrEmpty(path))
            {
                if (!_processLauncher.StartProcess(path, useShellExecute: true))
                    _processLauncher.StartProcess("msdt.exe", $"/cab \"{path}\"", useShellExecute: true);
            }
        }

        [RelayCommand]
        public void StartDiskCleanup() => _processLauncher.StartProcess("cleanmgr.exe", useShellExecute: true);

        [RelayCommand]
        public void InstallNet35() =>
            _processLauncher.StartProcess(DismTools.DismFullPath, "/Online /Enable-Feature /FeatureName:NetFx3 /All", useShellExecute: true);

        [RelayCommand]
        public async Task CreateSystemRestorePointAsync()
        {
            await RunOnUiThreadAsync(() => IsApplicationLocked = true).ConfigureAwait(false);
            try
            {
                await _uninstallWorkflow.BeginSystemRestoreAsync(0, askUser: false).ConfigureAwait(false);
                _uninstallWorkflow.EndSystemRestore();
            }
            catch (Exception ex)
            {
                await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false);
            }
            finally
            {
                await RunOnUiThreadAsync(() => IsApplicationLocked = false).ConfigureAwait(false);
            }
        }

        [RelayCommand]
        public void OpenProgramsAndFeatures()
        {
            if (!_processLauncher.OpenControlPanelApplet("Microsoft." + ControlPanelCanonicalNames.ProgramsAndFeatures))
                _processLauncher.StartProcess("appwiz.cpl", useShellExecute: true);
        }

        [RelayCommand]
        public void OpenSystemRestoreUi()
        {
            if (_processLauncher.StartProcess("rstrui.exe", useShellExecute: true))
                return;
            if (_processLauncher.StartProcess("SystemPropertiesProtection.exe", useShellExecute: true))
                return;
            _processLauncher.OpenControlPanelApplet("Microsoft." + ControlPanelCanonicalNames.Recovery);
        }

        [RelayCommand]
        public Task OpenSettingsAsync() => _windowService.ShowSettingsAsync(0);

        [RelayCommand]
        public void OpenHelp()
        {
            var path = AppEnvironment.GetBundledFilePath(AppLinks.PreferredHelpFilename)
                       ?? AppEnvironment.GetBundledFilePath(AppLinks.HelpFilename);
            if (!string.IsNullOrEmpty(path))
                _processLauncher.StartProcess(path, useShellExecute: true);
            else
                _processLauncher.OpenUrl(AppLinks.HomepageUrl);
        }

        [RelayCommand]
        public Task RunFirstStartWizardAsync() => _windowService.ShowFirstStartWizardAsync(canCancel: true);

        [RelayCommand]
        public async Task CheckForUpdatesAsync()
        {
            if (!_processLauncher.IsNetworkAvailable())
            {
                await _dialogService.ShowWarningAsync(
                    Localisable.MessageBoxes_NoNetworkConnected_Open_online_content,
                    Localisable.MessageBoxes_NoNetworkConnected_Message).ConfigureAwait(false);
                return;
            }

            await RunOnUiThreadAsync(() => IsApplicationLocked = true).ConfigureAwait(false);
            try
            {
                UpdateCheckResult? result = null;
                await _progressService.RunWithProgressAsync(
                    Localisable.LoadingDialogTitleSearchingForUpdates,
                    async _ =>
                    {
                        result = await _updateCheckService.CheckForUpdatesAsync().ConfigureAwait(false);
                    },
                    canCancel: false).ConfigureAwait(false);

                if (result == null || !result.Succeeded)
                {
                    await _dialogService.ShowErrorAsync(
                        Localisable.MessageBoxes_Title_Search_for_updates,
                        result?.ErrorMessage ?? "Unknown error").ConfigureAwait(false);
                }
                else if (result.IsUpdateAvailable && result.LatestVersion != null)
                {
                    if (await _dialogService.ConfirmUpdateDownloadAsync(result.LatestVersion).ConfigureAwait(false))
                        _processLauncher.OpenUrl(result.ReleaseUrl ?? AppLinks.GithubLatestReleaseUrl);
                }
                else
                {
                    await _dialogService.ShowInfoAsync(
                        Localisable.MessageBoxes_Title_Search_for_updates,
                        Localisable.MessageBoxes_UpdateUptodate_Message).ConfigureAwait(false);
                }
            }
            finally
            {
                await RunOnUiThreadAsync(() => IsApplicationLocked = false).ConfigureAwait(false);
            }
        }

        [RelayCommand] public Task OpenFeedbackAsync() => _windowService.ShowFeedbackDialogAsync(isNag: false);
        [RelayCommand] public Task OpenAboutAsync() => _windowService.ShowAboutDialogAsync();
        [RelayCommand] public Task OpenDebugWindowAsync() => _windowService.ShowDebugWindowAsync();
        [RelayCommand] public Task SelfUninstallAsync() => _uninstallWorkflow.AskToSelfUninstallAsync();

        [RelayCommand]
        public async Task ResetSettingsAsync()
        {
            var confirmed = await _dialogService.ConfirmAsync(
                UiStrings.GetString("UI.Dialog.ResetSettings.Title", "Reset Settings"),
                UiStrings.GetString("UI.Dialog.ResetSettings.Message", "Reset all settings to their default values?"),
                severity: DialogSeverity.Warning).ConfigureAwait(false);
            if (!confirmed) return;

            await RunOnUiThreadAsync(() =>
            {
                _settingsService.Reset();
                _appearanceService.ApplyAll(
                    Settings.AppThemeMode,
                    Settings.AccentColorMode,
                    Settings.CustomAccentColorHex,
                    Settings.WindowBackdropMaterial);
                ApplyFilteringAndSorting();
            }).ConfigureAwait(false);
        }

        [RelayCommand]
        public void ExitApplication() => _windowService.CloseMainWindow();

        public async Task OnClosedAsync()
        {
            try
            {
                _settingsService.Save();
                _uninstallWorkflow.CancelSystemRestore();
                _certificateService.SaveOrClearCache();

                if (!Settings.CacheAppInfo && File.Exists(UninstallToolsGlobalConfig.AppInfoCachePath))
                    File.Delete(UninstallToolsGlobalConfig.AppInfoCachePath);

                await _usageTracking.FlushAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Console.WriteLine("Cleanup on close error: " + ex);
            }
        }

        private async Task CheckForUpdatesInBackgroundAsync()
        {
            var result = await _updateCheckService.CheckForUpdatesAsync().ConfigureAwait(false);
            if (result.Succeeded && result.IsUpdateAvailable && result.LatestVersion != null)
            {
                if (await _dialogService.ConfirmUpdateDownloadAsync(result.LatestVersion).ConfigureAwait(false))
                    _processLauncher.OpenUrl(result.ReleaseUrl ?? AppLinks.GithubLatestReleaseUrl);
            }
        }

        private async Task OpenDirectoriesAsync(IEnumerable<string?> directories)
        {
            var dirs = directories.Where(d => !string.IsNullOrEmpty(d)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (dirs.Count == 0) return;

            if (dirs.Count == 1 ||
                await _dialogService.ConfirmOpenMultipleItemsAsync(
                    UiStrings.GetString("UI.Dialog.OpenFolders.Title", "Open Folders"),
                    string.Format(UiStrings.GetString("UI.Dialog.OpenFolders.MessageFormat", "Open {0} folder(s)?"), dirs.Count),
                    dirs.Count).ConfigureAwait(false))
            {
                foreach (var dir in dirs)
                    _processLauncher.OpenFolder(dir);
            }
        }

        private async Task OpenUrlsAsync(IReadOnlyList<string> urls)
        {
            if (urls.Count == 0) return;

            if (!_processLauncher.IsNetworkAvailable())
            {
                await _dialogService.ShowWarningAsync(
                    Localisable.MessageBoxes_NoNetworkConnected_Open_online_content,
                    Localisable.MessageBoxes_NoNetworkConnected_Message).ConfigureAwait(false);
                return;
            }

            if (urls.Count == 1 ||
                await _dialogService.ConfirmOpenMultipleItemsAsync(
                    UiStrings.GetString("UI.Dialog.OpenUrls.Title", "Open Web Pages"),
                    string.Format(UiStrings.GetString("UI.Dialog.OpenUrls.MessageFormat", "Open {0} web page(s) in your browser?"), urls.Count),
                    urls.Count).ConfigureAwait(false))
            {
                foreach (var url in urls)
                    _processLauncher.OpenUrl(url);
            }
        }

        private async Task CopyTextAsync(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                await _dialogService.ShowInfoAsync(
                    Localisable.MessageBoxes_Title_Copy_to_clipboard,
                    Localisable.MessageBoxes_NothingToCopy_Message).ConfigureAwait(false);
                return;
            }

            await _clipboardService.SetTextAsync(text).ConfigureAwait(false);
        }

        private void OnAdvancedFilterListChanged(object? sender, EventArgs e)
        {
            IsAdvancedFilteringActive = AdvancedFilterEditor.IsActive;
            RefreshTitleBarText();
            ApplyFilteringAndSorting();
        }

        private void OnTreeMapSelectionRequested(object? sender, IReadOnlyList<ApplicationUninstallerEntry> entries)
        {
            var set = new HashSet<ApplicationUninstallerEntry>(entries);
            var matched = FilteredApplications.Where(i => set.Contains(i.Entry)).ToList();
            UpdateSelection(matched);
            SelectionSynchronizedFromTreeMap?.Invoke(this, matched);
        }

        private void OnCertificateBatchUpdated(object? sender, CertificateVerificationBatchEventArgs e)
        {
            RunOnUiThread(() =>
            {
                var updatedSet = new HashSet<ApplicationUninstallerEntry>(e.UpdatedEntries);
                var updatedItems = new List<ApplicationListItem>(e.UpdatedEntries.Count);
                foreach (var item in _allItems)
                {
                    if (updatedSet.Contains(item.Entry))
                    {
                        item.RefreshPresentation();
                        updatedItems.Add(item);
                    }
                }

                if (updatedItems.Count > 0)
                    CertificateItemsUpdated?.Invoke(this, updatedItems);

                if (e.RemainingCount == 0)
                    TreeMap.Populate(FilteredEntries);
            });
        }

        private void OnCertificateProgressChanged(object? sender, int remaining)
        {
            RunOnUiThread(() =>
            {
                CertVerificationRemaining = remaining;
                IsVerifyingCertificates = remaining > 0;
                if (remaining > 0)
                {
                    try
                    {
                        StatusText = string.Format(CultureInfo.CurrentCulture, Localisable.MainWindow_Statusbar_ProcessingUninstallers, remaining);
                    }
                    catch (FormatException)
                    {
                        StatusText = $"Verifying certificates ({remaining})...";
                    }
                }
                else if (SelectedApplicationCount == 0)
                {
                    StatusText = Localisable.MainWindow_Statusbar_StatusReady;
                }
            });
        }

        private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(AppSettings.FilterHideMicrosoft):
                case nameof(AppSettings.FilterShowStoreApps):
                case nameof(AppSettings.FilterShowWinFeatures):
                case nameof(AppSettings.AdvancedDisplayOrphans):
                case nameof(AppSettings.FilterShowProtected):
                case nameof(AppSettings.FilterShowSystemComponents):
                case nameof(AppSettings.FilterShowUpdates):
                case nameof(AppSettings.FilterShowTweaks):
                case nameof(AppSettings.UninstallerListUseGroups):
                    ApplyFilteringAndSorting();
                    break;

                case nameof(AppSettings.AdvancedHighlightSpecial):
                case nameof(AppSettings.AdvancedTestInvalid):
                case nameof(AppSettings.MiscColorblind):
                    foreach (var item in _allItems)
                        item.RefreshPresentation();
                    TreeMap.Populate(FilteredEntries);
                    break;

                case nameof(AppSettings.AdvancedTestCertificates):
                    if (Settings.AdvancedTestCertificates)
                        _certificateService.EnqueueRange(FilteredEntries);
                    else
                        _certificateService.Stop();
                    foreach (var item in _allItems)
                        item.RefreshPresentation();
                    break;
            }
        }

        private void UpdateStatusAndSelectionFlags()
        {
            SelectedApplicationCount = SelectedApplications.Count;
            HasSelection = SelectedApplicationCount > 0;
            HasSingleSelection = SelectedApplicationCount == 1;

            CanModifySelected = HasSingleSelection && !string.IsNullOrEmpty(SelectedApplications[0].Entry.ModifyPath);
            CanMsiUninstallSelected = HasSingleSelection && !SelectedApplications[0].Entry.BundleProviderKey.Equals(Guid.Empty);
            CanOpenInRegedit = HasSingleSelection && SelectedApplications[0].Entry.RegKeyStillExists();
            CanDisableAutostartSelected = SelectedApplications.Any(u => u.Entry.StartupEntries != null && u.Entry.StartupEntries.Any(se => !se.Disabled));
            CanExportStoreAppsPowerShell = SelectedApplications.Any(x => x.Entry.UninstallerKind == UninstallerType.StoreApp);

            SelectedSizeText = FileSize.SumFileSizes(SelectedApplications.Select(x => x.Entry.EstimatedSize)).ToString();
            StatusText = SelectedApplicationCount > 0
                ? string.Format(CultureInfo.CurrentCulture, Localisable.MainWindow_Statusbar_StatusSelection, SelectedApplicationCount)
                : Localisable.MainWindow_Statusbar_StatusReady;
        }

        private void RefreshTitleBarText()
        {
            TitleBarText = AppEnvironment.BuildTitleBarText(
                AppEnvironment.ProductName,
                Settings.Debug,
                AdvancedFilterEditor.CurrentListFileName,
                AdvancedFilterEditor.HasUnsavedChanges);
        }

        private void OnCultureChanged(object? sender, CultureInfo culture)
        {
            RunOnUiThread(() =>
            {
                foreach (var item in _allItems)
                    item.RefreshPresentation();

                AdvancedFilterEditor.RefreshLocalizedText();
                RefreshTitleBarText();
                var filteredTotalSize = FileSize.SumFileSizes(FilteredApplications.Select(x => x.Entry.EstimatedSize));
                TotalSummaryText = string.Format(CultureInfo.CurrentCulture, Localisable.MainWindow_Statusbar_Total, FilteredApplications.Count, filteredTotalSize);
                UpdateStatusAndSelectionFlags();
                ApplicationItemsUpdated?.Invoke(this, EventArgs.Empty);
            });
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _searchDebounceCts?.Cancel();
            _searchDebounceCts?.Dispose();
            _refreshCts?.Cancel();
            _refreshCts?.Dispose();
            Settings.PropertyChanged -= OnSettingsPropertyChanged;
            _localizationService.CultureChanged -= OnCultureChanged;
            _certificateService.Dispose();
        }
    }
}
