using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Resources;
using BulkCrapUninstaller.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UninstallTools;
using UninstallTools.Lists;

namespace BulkCrapUninstaller.Application.ViewModels
{
    public partial class FilterRuleItem : ObservableObject
    {
        public FilterRuleItem(Filter filter)
        {
            Filter = filter ?? throw new ArgumentNullException(nameof(filter));
            var firstCond = filter.ComparisonEntries.FirstOrDefault();
            _name = filter.Name ?? string.Empty;
            _exclude = filter.Exclude;
            _filterText = firstCond?.FilterText ?? string.Empty;
            _comparisonMethod = firstCond?.ComparisonMethod ?? ComparisonMethod.Any;
            _targetPropertyId = firstCond?.TargetPropertyId ?? string.Empty;
            _invertResults = firstCond?.InvertResults ?? false;
        }

        public Filter Filter { get; }

        [ObservableProperty] private string _name;
        [ObservableProperty] private bool _exclude;
        [ObservableProperty] private string _filterText;
        [ObservableProperty] private ComparisonMethod _comparisonMethod;
        [ObservableProperty] private string _targetPropertyId;
        [ObservableProperty] private bool _invertResults;

        public void SyncToFilter()
        {
            Filter.Name = Name;
            Filter.Exclude = Exclude;
            var cond = Filter.ComparisonEntries.FirstOrDefault();
            if (cond == null)
            {
                cond = new FilterCondition();
                Filter.ComparisonEntries.Add(cond);
            }
            cond.FilterText = FilterText;
            cond.ComparisonMethod = ComparisonMethod;
            cond.TargetPropertyId = string.IsNullOrWhiteSpace(TargetPropertyId) ? null : TargetPropertyId;
            cond.InvertResults = InvertResults;
        }
    }

    public partial class AdvancedFilterEditorViewModel : ObservableObject
    {
        private static readonly IReadOnlyList<FileTypeFilter> BculFileFilters = new[]
        {
            new FileTypeFilter("Fluent Uninstaller List (*.bcul)", ".bcul")
        };

        private readonly IFilePickerService _filePickerService;
        private readonly IDialogService _dialogService;

        public AdvancedFilterEditorViewModel(IFilePickerService filePickerService, IDialogService dialogService)
        {
            _filePickerService = filePickerService ?? throw new ArgumentNullException(nameof(filePickerService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        }

        [ObservableProperty] private UninstallList? _currentList;
        [ObservableProperty] private string? _currentListFilePath;
        [ObservableProperty] private bool _hasUnsavedChanges;
        [ObservableProperty] private FilterRuleItem? _selectedRule;
        [ObservableProperty] private bool _hasDefaultList = File.Exists(AppEnvironment.DefaultUninstallListPath);

        public ObservableCollection<FilterRuleItem> Rules { get; } = new();

        public bool IsActive => CurrentList != null;
        public string? CurrentListFileName => string.IsNullOrEmpty(CurrentListFilePath) ? null : Path.GetFileName(CurrentListFilePath);
        public string DisplayListTitle => CurrentListFileName ?? UiStrings.GetString("UI.AdvFilter.UnsavedList", "Unsaved list");

        public void RefreshLocalizedText() => OnPropertyChanged(nameof(DisplayListTitle));

        public event EventHandler? ActiveListChanged;
        public event EventHandler? FiltersModified;

        public void LoadUninstallList(UninstallList list, string? filePath = null)
        {
            CurrentList = list ?? throw new ArgumentNullException(nameof(list));
            CurrentListFilePath = filePath;
            HasUnsavedChanges = string.IsNullOrEmpty(filePath);
            RebuildRules();
            OnPropertyChanged(nameof(IsActive));
            OnPropertyChanged(nameof(CurrentListFileName));
            OnPropertyChanged(nameof(DisplayListTitle));
            ActiveListChanged?.Invoke(this, EventArgs.Empty);
        }

        public void LoadUninstallListFromFile(string filePath)
        {
            var list = UninstallList.ReadFromFile(filePath);
            LoadUninstallList(list, filePath);
            HasUnsavedChanges = false;
        }

        [RelayCommand]
        public async Task OpenListAsync()
        {
            var path = await _filePickerService.PickOpenFileAsync("Open Uninstall List", BculFileFilters);
            if (string.IsNullOrWhiteSpace(path))
                return;

            try
            {
                LoadUninstallListFromFile(path);
            }
            catch (Exception ex)
            {
                await _dialogService.ShowExceptionAsync(ex);
            }
        }

        [RelayCommand]
        public async Task SaveListAsync()
        {
            if (CurrentList == null)
                return;

            var path = CurrentListFilePath;
            if (string.IsNullOrWhiteSpace(path))
            {
                path = await _filePickerService.PickSaveFileAsync("Save Uninstall List", "MyList.bcul", BculFileFilters);
                if (string.IsNullOrWhiteSpace(path))
                    return;
            }

            await SaveToPathAsync(path);
        }

        [RelayCommand]
        public async Task SaveListAsAsync()
        {
            if (CurrentList == null)
                return;

            var path = await _filePickerService.PickSaveFileAsync("Save Uninstall List As", CurrentListFileName ?? "MyList.bcul", BculFileFilters);
            if (string.IsNullOrWhiteSpace(path))
                return;

            await SaveToPathAsync(path);
        }

        [RelayCommand]
        public async Task SetAsDefaultListAsync()
        {
            if (CurrentList == null)
                return;

            await SaveToPathAsync(AppEnvironment.DefaultUninstallListPath);
            HasDefaultList = File.Exists(AppEnvironment.DefaultUninstallListPath);
        }

        [RelayCommand]
        public async Task DeleteDefaultListAsync()
        {
            try
            {
                if (File.Exists(AppEnvironment.DefaultUninstallListPath))
                    File.Delete(AppEnvironment.DefaultUninstallListPath);
                HasDefaultList = false;
            }
            catch (Exception ex)
            {
                await _dialogService.ShowExceptionAsync(ex);
            }
        }

        [RelayCommand]
        public async Task CloseAdvancedFilteringAsync()
        {
            if (CurrentList == null)
                return;

            if (HasUnsavedChanges)
            {
                var choice = await _dialogService.ConfirmYesNoCancelAsync(
                    UiStrings.GetString("UI.Dialog.UnsavedFilterList.Title", "Unsaved Changes"),
                    UiStrings.GetString("UI.Dialog.UnsavedFilterList.Message", "Do you want to save changes to the current uninstall list before returning to basic filtering?"));

                if (choice == DialogResultChoice.Cancel)
                    return;
                if (choice == DialogResultChoice.Yes)
                    await SaveListAsync();
            }

            CurrentList = null;
            CurrentListFilePath = null;
            HasUnsavedChanges = false;
            Rules.Clear();
            SelectedRule = null;
            OnPropertyChanged(nameof(IsActive));
            OnPropertyChanged(nameof(CurrentListFileName));
            OnPropertyChanged(nameof(DisplayListTitle));
            ActiveListChanged?.Invoke(this, EventArgs.Empty);
        }

        [RelayCommand]
        public void AddRule(bool exclude = false)
        {
            CurrentList ??= new UninstallList();
            var defaultName = exclude
                ? UiStrings.GetString("UI.FilterName.ExcludeRule", "Exclude rule")
                : UiStrings.GetString("UI.FilterName.IncludeRule", "Include rule");
            var filter = new Filter(defaultName, exclude, new FilterCondition(string.Empty, ComparisonMethod.Contains, null));
            CurrentList.Filters.Add(filter);
            var item = new FilterRuleItem(filter);
            Rules.Add(item);
            SelectedRule = item;
            MarkDirty();
        }

        [RelayCommand]
        public void RemoveSelectedRule()
        {
            if (CurrentList == null || SelectedRule == null)
                return;

            var idx = Rules.IndexOf(SelectedRule);
            CurrentList.Filters.Remove(SelectedRule.Filter);
            Rules.Remove(SelectedRule);
            SelectedRule = Rules.Count > 0 ? Rules[Math.Min(Math.Max(idx, 0), Rules.Count - 1)] : null;
            MarkDirty();
        }

        public void ApplyRuleEdits(FilterRuleItem item)
        {
            item.SyncToFilter();
            MarkDirty();
        }

        public void AddEntriesAsFilters(IEnumerable<ApplicationUninstallerEntry> entries, bool exclude)
        {
            if (CurrentList == null)
                return;

            var list = entries.ToList();
            if (list.Count == 0)
                return;

            var existing = CurrentList.Filters
                .Where(f => list.Any(e => string.Equals(f.Name, e.DisplayName, StringComparison.Ordinal)))
                .ToList();

            foreach (var ex in existing)
                CurrentList.Filters.Remove(ex);

            foreach (var entry in list)
            {
                CurrentList.Filters.Add(new Filter(
                    entry.DisplayName,
                    exclude,
                    new FilterCondition(entry.DisplayName, ComparisonMethod.Equals, nameof(ApplicationUninstallerEntry.DisplayName))));
            }

            RebuildRules();
            MarkDirty();
        }

        private async Task SaveToPathAsync(string path)
        {
            if (CurrentList == null)
                return;

            try
            {
                foreach (var rule in Rules)
                    rule.SyncToFilter();

                CurrentList.SaveToFile(path);
                CurrentListFilePath = path;
                HasUnsavedChanges = false;
                OnPropertyChanged(nameof(CurrentListFileName));
                OnPropertyChanged(nameof(DisplayListTitle));
            }
            catch (Exception ex)
            {
                await _dialogService.ShowExceptionAsync(ex);
            }
        }

        private void RebuildRules()
        {
            Rules.Clear();
            if (CurrentList?.Filters == null)
                return;

            foreach (var filter in CurrentList.Filters)
                Rules.Add(new FilterRuleItem(filter));

            SelectedRule = Rules.FirstOrDefault();
        }

        private void MarkDirty()
        {
            HasUnsavedChanges = true;
            FiltersModified?.Invoke(this, EventArgs.Empty);
        }
    }
}
