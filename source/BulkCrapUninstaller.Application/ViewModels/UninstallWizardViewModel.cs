using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Klocman;
using Klocman.Extensions;
using Klocman.IO;
using Klocman.Localising;
using UninstallTools;
using UninstallTools.Factory;
using UninstallTools.Uninstaller;

namespace BulkCrapUninstaller.Application.ViewModels
{
    /// <summary>
    /// 5-step Uninstall Wizard state machine (all 5 steps cleanly navigable 1/5 -> 2/5 -> 3/5 -> 4/5 -> 5/5):
    /// Step 0 (1/5): Related apps (shows clear empty state if none)
    /// Step 1 (2/5): Confirmation &amp; intelligent sorting
    /// Step 2 (3/5): Running processes check (scanned asynchronously off UI thread and cached per app-set; shows clear empty state if none)
    /// Step 3 (4/5): Uninstall settings &amp; concurrency
    /// Step 4 (5/5): Final review summary &amp; Begin Uninstallation
    /// </summary>
    public partial class UninstallWizardViewModel : ObservableObject
    {
        public const int TotalSteps = 5;

        private readonly AppSettings _settings;
        private readonly IProcessInspectorService _processInspector;
        private readonly ILocalizationService? _localizationService;
        private readonly ConcurrentDictionary<string, IReadOnlyList<RunningProcessItem>> _processCache = new(StringComparer.OrdinalIgnoreCase);

        private IReadOnlyList<ApplicationUninstallerEntry> _initialSelected = Array.Empty<ApplicationUninstallerEntry>();
        private string? _lastTaskEntriesSignature;
        private bool? _cachedSysRestoreAvailable;

        public UninstallWizardViewModel(
            AppSettings settings,
            IProcessInspectorService processInspector,
            ILocalizationService? localizationService = null)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _processInspector = processInspector ?? throw new ArgumentNullException(nameof(processInspector));
            _localizationService = localizationService;
        }

        public AppSettings Settings => _settings;

        [ObservableProperty] private int _currentStep;
        [ObservableProperty] private bool _isQuiet;
        [ObservableProperty] private bool _hasRelatedApps;
        [ObservableProperty] private bool _hasRunningProcesses;
        [ObservableProperty] private bool _hasConfirmedItems;
        [ObservableProperty] private bool _canGoBack;
        [ObservableProperty] private bool _canGoNext = true;
        [ObservableProperty] private bool _canBeginUninstall;
        [ObservableProperty] private bool _canProceed = true;
        [ObservableProperty] private bool _isFinalStep;
        [ObservableProperty] private bool _isBusy;
        [ObservableProperty] private string _busyMessage = string.Empty;
        [ObservableProperty] private string _stepProgressText = "1 / 5";
        [ObservableProperty] private string _stepBadgeText = string.Empty;
        [ObservableProperty] private string _stepTitle = string.Empty;
        [ObservableProperty] private string _stepSubtitle = string.Empty;
        [ObservableProperty] private string _nextOrBeginButtonText = string.Empty;
        [ObservableProperty] private string _noRelatedAppsMessage = string.Empty;
        [ObservableProperty] private string _noRunningProcessesMessage = string.Empty;

        // Step 4 summary fields
        [ObservableProperty] private string _summaryAppNames = string.Empty;
        [ObservableProperty] private string _summaryTotalSize = string.Empty;
        [ObservableProperty] private string _summaryConcurrentEnabled = string.Empty;
        [ObservableProperty] private string _summaryFilesStillUsed = string.Empty;
        [ObservableProperty] private string _summaryRestorePoint = string.Empty;
        [ObservableProperty] private string _summaryWillBeSilent = string.Empty;
        [ObservableProperty] private string _summaryOther = "-";

        public ObservableCollection<RelatedAppItem> RelatedApps { get; } = new();
        public ObservableCollection<BulkUninstallItemModel> TaskEntries { get; } = new();
        public ObservableCollection<RunningProcessItem> RunningProcesses { get; } = new();

        public IReadOnlyList<BulkUninstallEntry>? ConfirmedResults { get; private set; }
        public IReadOnlyList<BulkUninstallEntry>? ResultEntries => ConfirmedResults;
        public bool IsCompleted { get; private set; }

        public event EventHandler<bool>? WizardFinished;

        public void Initialize(
            IReadOnlyList<ApplicationUninstallerEntry> selectedUninstallers,
            IReadOnlyList<ApplicationUninstallerEntry> allUninstallers,
            bool quiet)
        {
            _initialSelected = selectedUninstallers.ToList();
            IsQuiet = quiet;
            IsCompleted = false;
            ConfirmedResults = null;
            _processCache.Clear();
            _lastTaskEntriesSignature = null;
            _cachedSysRestoreAvailable = null;

            var relatedList = ComputeRelatedApps(_initialSelected, allUninstallers);
            RelatedApps.Clear();
            foreach (var rel in relatedList)
                RelatedApps.Add(rel);

            HasRelatedApps = RelatedApps.Count > 0;
            BuildTaskEntriesIfNeeded(force: true);

            // Pre-warm SysRestore availability off-thread so Step 5 is instant
            _ = Task.Run(() =>
            {
                try { _cachedSysRestoreAvailable = SysRestore.SysRestoreAvailable(); }
                catch { _cachedSysRestoreAvailable = false; }
            });

            // Always start cleanly at Step 0 (1 / 5) — never silently skip steps
            GoToStepSync(0);
        }

        public async Task InitializeAsync(
            IReadOnlyList<ApplicationUninstallerEntry> selectedUninstallers,
            IReadOnlyList<ApplicationUninstallerEntry> allUninstallers,
            bool quiet,
            CancellationToken cancellationToken = default)
        {
            _initialSelected = selectedUninstallers.ToList();
            IsQuiet = quiet;
            IsCompleted = false;
            ConfirmedResults = null;
            _processCache.Clear();
            _lastTaskEntriesSignature = null;
            _cachedSysRestoreAvailable = null;

            IsBusy = true;
            BusyMessage = L("UI.Common.PleaseWait", "Please wait...");
            UpdateNavigationState();
            try
            {
                var (relatedList, sysRestoreAvail) = await Task.Run(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var rel = ComputeRelatedApps(_initialSelected, allUninstallers);
                    var sr = false;
                    try { sr = SysRestore.SysRestoreAvailable(); } catch { }
                    return (rel, sr);
                }, cancellationToken);

                _cachedSysRestoreAvailable = sysRestoreAvail;
                RelatedApps.Clear();
                foreach (var rel in relatedList)
                    RelatedApps.Add(rel);

                HasRelatedApps = RelatedApps.Count > 0;
                BuildTaskEntriesIfNeeded(force: true);
            }
            finally
            {
                IsBusy = false;
                BusyMessage = string.Empty;
            }

            // Always start cleanly at Step 0 (1 / 5) — never silently skip steps
            await GoToStepAsync(0, cancellationToken);
        }

        public void GoNext()
        {
            if (CurrentStep + 1 < TotalSteps)
                GoToStepSync(CurrentStep + 1);
        }

        public void GoPrevious()
        {
            if (CurrentStep > 0)
                GoToStepSync(CurrentStep - 1);
        }

        [RelayCommand]
        public async Task GoNextAsync(CancellationToken cancellationToken = default)
        {
            if (IsBusy) return;
            if (CurrentStep + 1 < TotalSteps)
                await GoToStepAsync(CurrentStep + 1, cancellationToken);
        }

        [RelayCommand]
        public async Task GoPreviousAsync(CancellationToken cancellationToken = default)
        {
            if (IsBusy) return;
            if (CurrentStep > 0)
                await GoToStepAsync(CurrentStep - 1, cancellationToken);
        }

        public void RefreshRunningProcesses()
        {
            var selected = GetSelectedTaskEntries().Select(x => x.UninstallerEntry).ToList();
            var key = BuildCacheKey(selected);
            var pids = _processInspector.GetRelatedProcessIds(selected, !IsQuiet);
            var procs = _processInspector.GetRunningProcesses(pids);
            _processCache[key] = procs;
            ReplaceRunningProcesses(procs);
        }

        [RelayCommand]
        public async Task RefreshRunningProcessesAsync(CancellationToken cancellationToken = default)
        {
            if (IsBusy) return;
            var selected = GetSelectedTaskEntries().Select(x => x.UninstallerEntry).ToList();
            var key = BuildCacheKey(selected);

            IsBusy = true;
            BusyMessage = L("UI.Wizard.ScanningProcesses", "Checking for running processes...");
            UpdateNavigationState();
            try
            {
                var procs = await Task.Run(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var pids = _processInspector.GetRelatedProcessIds(selected, !IsQuiet);
                    return _processInspector.GetRunningProcesses(pids);
                }, cancellationToken);

                _processCache[key] = procs;
                ReplaceRunningProcesses(procs);
            }
            finally
            {
                IsBusy = false;
                BusyMessage = string.Empty;
                UpdateNavigationState();
            }
        }

        [RelayCommand]
        public void CloseProcess(RunningProcessItem? process)
        {
            if (process == null) return;
            _processInspector.TryCloseGracefully(process.ProcessId);
            _ = RefreshRunningProcessesAsync();
        }

        [RelayCommand]
        public void KillProcess(RunningProcessItem? process)
        {
            if (process == null) return;
            _processInspector.TryKill(process.ProcessId);
            _ = RefreshRunningProcessesAsync();
        }

        [RelayCommand]
        public void BeginUninstall()
        {
            ConfirmedResults = GetSelectedTaskEntries();
            IsCompleted = ConfirmedResults.Count > 0;
            WizardFinished?.Invoke(this, IsCompleted);
        }

        [RelayCommand]
        public void Cancel()
        {
            ConfirmedResults = null;
            IsCompleted = false;
            WizardFinished?.Invoke(this, false);
        }

        public void NotifyTaskSelectionChanged()
        {
            UpdateNavigationState();
            if (CurrentStep == 4)
                BuildFinalSummary();
        }

        public void RefreshLocalizedText()
        {
            UpdateNavigationState();
            if (CurrentStep == 4)
                BuildFinalSummary();
        }

        public IReadOnlyList<BulkUninstallEntry> GetSelectedTaskEntries()
        {
            return TaskEntries.Where(x => x.IsSelected).Select(x => x.Entry).ToList();
        }

        private async Task GoToStepAsync(int targetStep, CancellationToken cancellationToken = default)
        {
            var clamped = Math.Clamp(targetStep, 0, TotalSteps - 1);

            // Prevent leaving Step 1 with zero items selected
            if (CurrentStep == 1 && clamped > 1 && GetSelectedTaskEntries().Count == 0)
            {
                UpdateNavigationState();
                return;
            }

            CurrentStep = clamped;

            switch (CurrentStep)
            {
                case 0:
                    break;

                case 1:
                    BuildTaskEntriesIfNeeded(force: false);
                    PreWarmProcessScanInBackground();
                    break;

                case 2:
                    BuildTaskEntriesIfNeeded(force: false);
                    var selectedApps = GetSelectedTaskEntries().Select(x => x.UninstallerEntry).ToList();
                    var cacheKey = BuildCacheKey(selectedApps);

                    if (_processCache.TryGetValue(cacheKey, out var cached))
                    {
                        ReplaceRunningProcesses(cached);
                    }
                    else
                    {
                        IsBusy = true;
                        BusyMessage = L("UI.Wizard.ScanningProcesses", "Checking for running processes...");
                        UpdateNavigationState();
                        try
                        {
                            var procs = await Task.Run(() =>
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                var pids = _processInspector.GetRelatedProcessIds(selectedApps, !IsQuiet);
                                return _processInspector.GetRunningProcesses(pids);
                            }, cancellationToken);

                            _processCache[cacheKey] = procs;
                            ReplaceRunningProcesses(procs);
                        }
                        finally
                        {
                            IsBusy = false;
                            BusyMessage = string.Empty;
                        }
                    }
                    break;

                case 3:
                    break;

                case 4:
                    if (!_cachedSysRestoreAvailable.HasValue)
                    {
                        _cachedSysRestoreAvailable = await Task.Run(() =>
                        {
                            try { return SysRestore.SysRestoreAvailable(); }
                            catch { return false; }
                        }, cancellationToken);
                    }
                    BuildFinalSummary();
                    break;
            }

            UpdateNavigationState();
        }

        private void GoToStepSync(int targetStep)
        {
            var clamped = Math.Clamp(targetStep, 0, TotalSteps - 1);

            if (CurrentStep == 1 && clamped > 1 && GetSelectedTaskEntries().Count == 0)
            {
                UpdateNavigationState();
                return;
            }

            CurrentStep = clamped;

            switch (CurrentStep)
            {
                case 0:
                    break;

                case 1:
                    BuildTaskEntriesIfNeeded(force: false);
                    break;

                case 2:
                    BuildTaskEntriesIfNeeded(force: false);
                    var selectedApps = GetSelectedTaskEntries().Select(x => x.UninstallerEntry).ToList();
                    var cacheKey = BuildCacheKey(selectedApps);
                    if (_processCache.TryGetValue(cacheKey, out var cached))
                    {
                        ReplaceRunningProcesses(cached);
                    }
                    else
                    {
                        RefreshRunningProcesses();
                    }
                    break;

                case 3:
                    break;

                case 4:
                    BuildFinalSummary();
                    break;
            }

            UpdateNavigationState();
        }

        private void PreWarmProcessScanInBackground()
        {
            var selectedApps = GetSelectedTaskEntries().Select(x => x.UninstallerEntry).ToList();
            if (selectedApps.Count == 0) return;

            var key = BuildCacheKey(selectedApps);
            if (_processCache.ContainsKey(key)) return;

            var doNotKillSteam = !IsQuiet;
            _ = Task.Run(() =>
            {
                try
                {
                    var pids = _processInspector.GetRelatedProcessIds(selectedApps, doNotKillSteam);
                    var procs = _processInspector.GetRunningProcesses(pids);
                    _processCache[key] = procs;
                }
                catch
                {
                    // Non-critical pre-warm
                }
            });
        }

        private static List<RelatedAppItem> ComputeRelatedApps(
            IReadOnlyList<ApplicationUninstallerEntry> selected,
            IReadOnlyList<ApplicationUninstallerEntry> allUninstallers)
        {
            var result = new List<RelatedAppItem>();
            var otherUninstallers = allUninstallers
                .Except(selected)
                .Where(x => !x.SystemComponent && !x.IsProtected)
                .ToList();

            foreach (var candidate in otherUninstallers)
            {
                var related = selected
                    .Where(sel => ApplicationEntryTools.AreEntriesRelated(candidate, sel, -3))
                    .ToList();
                if (related.Count > 0)
                    result.Add(new RelatedAppItem(candidate, related));
            }
            return result;
        }

        private void BuildTaskEntriesIfNeeded(bool force)
        {
            var additionals = RelatedApps.Where(r => r.IsSelected).Select(r => r.Entry).ToList();
            var combined = _initialSelected.Concat(additionals).Distinct().ToList();
            var signature = string.Join("|", combined.Select(e => $"{e.DisplayName};{e.RegistryKeyName};{e.InstallLocation}"));

            if (!force && string.Equals(signature, _lastTaskEntriesSignature, StringComparison.Ordinal) && TaskEntries.Count > 0)
                return;

            _lastTaskEntriesSignature = signature;

            var rawTasks = new List<BulkUninstallEntry>(combined.Count);
            foreach (var target in combined)
            {
                var status = UninstallStatus.Waiting;
                if (!target.IsValid)
                    status = UninstallStatus.Invalid;
                else if (!_settings.AdvancedDisableProtection && target.IsProtected)
                    status = UninstallStatus.Protected;

                var silentPossible = IsQuiet && target.QuietUninstallPossible;
                rawTasks.Add(new BulkUninstallEntry(target, silentPossible, status));
            }

            var sorted = _settings.AdvancedIntelligentUninstallerSorting
                ? UninstallWorkflowService.SortIntelligently(rawTasks).ToList()
                : rawTasks.OrderBy(x => x.UninstallerEntry.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();

            foreach (var existing in TaskEntries)
                existing.PropertyChanged -= OnTaskItemPropertyChanged;

            TaskEntries.Clear();
            foreach (var entry in sorted)
            {
                var model = new BulkUninstallItemModel(entry);
                model.PropertyChanged += OnTaskItemPropertyChanged;
                TaskEntries.Add(model);
            }
        }

        private void OnTaskItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(BulkUninstallItemModel.IsSelected))
                NotifyTaskSelectionChanged();
        }

        private void BuildFinalSummary()
        {
            var selected = GetSelectedTaskEntries();
            var sysRestoreAvailable = _cachedSysRestoreAvailable ??= SafeCheckSysRestoreAvailable();

            SummaryAppNames = string.Join(", ",
                selected.Select(x => x.UninstallerEntry.DisplayName).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase));
            SummaryTotalSize = FileSize.SumFileSizes(selected.Select(x => x.UninstallerEntry.EstimatedSize)).ToString();
            SummaryConcurrentEnabled = _settings.UninstallConcurrency.ToYesNo();
            SummaryFilesStillUsed = (RunningProcesses.Count > 0).ToYesNo();
            SummaryRestorePoint = (sysRestoreAvailable ? _settings.MessagesRestorePoints : YesNoAsk.No).GetLocalisedName();
            SummaryWillBeSilent = IsQuiet.ToYesNo();
            SummaryOther = _settings.AdvancedSimulate ? L("UI.Wizard.Simulating", "Simulating") : "-";
        }

        private void ReplaceRunningProcesses(IReadOnlyList<RunningProcessItem> items)
        {
            RunningProcesses.Clear();
            foreach (var proc in items)
                RunningProcesses.Add(proc);
            HasRunningProcesses = RunningProcesses.Count > 0;
        }

        private static string BuildCacheKey(IReadOnlyList<ApplicationUninstallerEntry> entries)
        {
            return string.Join("|",
                entries.Select(e => $"{e.InstallLocation ?? string.Empty};{e.UninstallerLocation ?? string.Empty}")
                       .OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
        }

        private static bool SafeCheckSysRestoreAvailable()
        {
            try { return SysRestore.SysRestoreAvailable(); }
            catch { return false; }
        }

        private void UpdateNavigationState()
        {
            HasConfirmedItems = GetSelectedTaskEntries().Count > 0;
            HasRunningProcesses = RunningProcesses.Count > 0;

            StepProgressText = $"{CurrentStep + 1} / {TotalSteps}";
            StepBadgeText = string.Format(
                CultureInfo.CurrentCulture,
                L("UI.Wizard.StepBadgeFormat", "Step {0} / {1}"),
                CurrentStep + 1,
                TotalSteps);

            NoRelatedAppsMessage = L("UI.Wizard.NoRelatedApps", "No additional related applications were detected. You can proceed directly to the next step.");
            NoRunningProcessesMessage = L("UI.Wizard.NoRunningProcesses", "No running processes are locking the selected applications. It is safe to proceed.");

            (StepTitle, StepSubtitle) = CurrentStep switch
            {
                0 => (L("UI.Wizard.Step0Title", "Related Applications"),
                      L("UI.Wizard.Step0Subtitle", "Optionally include related applications detected alongside your selection.")),
                1 => (L("UI.Wizard.Step1Title", "Confirm Applications"),
                      L("UI.Wizard.Step1Subtitle", "Verify items to uninstall and review intelligent execution order.")),
                2 => (L("UI.Wizard.Step2Title", "Running Processes"),
                      L("UI.Wizard.Step2Subtitle", "Close applications locking files before uninstalling.")),
                3 => (L("UI.Wizard.Step3Title", "Uninstallation Settings"),
                      L("UI.Wizard.Step3Subtitle", "Tune concurrency, quiet retry, automation, and simulation options.")),
                _ => (L("UI.Wizard.Step4Title", "Final Review"),
                      L("UI.Wizard.Step4Subtitle", "Double-check all details before starting uninstallation."))
            };

            IsFinalStep = CurrentStep == TotalSteps - 1;
            CanGoBack = !IsBusy && CurrentStep > 0;
            CanGoNext = !IsBusy && CurrentStep + 1 < TotalSteps && (CurrentStep != 1 || HasConfirmedItems);
            CanBeginUninstall = !IsBusy && IsFinalStep && HasConfirmedItems;
            CanProceed = !IsBusy && (IsFinalStep ? CanBeginUninstall : CanGoNext);

            NextOrBeginButtonText = IsFinalStep
                ? L("UI.Wizard.BeginUninstall", "Begin Uninstallation")
                : L("UI.Common.Next", "Next");
        }

        private string L(string key, string fallback) =>
            _localizationService?.Get(key, fallback) ?? Resources.UiStrings.GetString(key, fallback);
    }
}
