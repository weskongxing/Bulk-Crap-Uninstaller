using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UninstallTools;

namespace BulkCrapUninstaller.Application.ViewModels
{
    public sealed class AppPropertyTabModel
    {
        public AppPropertyTabModel(
            ApplicationUninstallerEntry entry,
            IReadOnlyList<PropertyItem> overview,
            IReadOnlyList<PropertyItem> fileInfo,
            IReadOnlyList<PropertyItem> registry,
            IReadOnlyList<PropertyItem> certificate)
        {
            Entry = entry;
            DisplayName = entry.DisplayName ?? string.Empty;
            Overview = overview;
            FileInfo = fileInfo;
            Registry = registry;
            Certificate = certificate;
        }

        public ApplicationUninstallerEntry Entry { get; }
        public string DisplayName { get; }
        public IReadOnlyList<PropertyItem> Overview { get; }
        public IReadOnlyList<PropertyItem> FileInfo { get; }
        public IReadOnlyList<PropertyItem> Registry { get; }
        public IReadOnlyList<PropertyItem> Certificate { get; }
    }

    public partial class PropertiesViewModel : ObservableObject
    {
        private readonly IAppPropertiesService _propertiesService;
        private readonly IClipboardService _clipboardService;
        private readonly IFilePickerService _filePickerService;
        private readonly IDialogService _dialogService;

        public PropertiesViewModel(
            IAppPropertiesService propertiesService,
            IClipboardService clipboardService,
            IFilePickerService filePickerService,
            IDialogService dialogService)
        {
            _propertiesService = propertiesService ?? throw new ArgumentNullException(nameof(propertiesService));
            _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
            _filePickerService = filePickerService ?? throw new ArgumentNullException(nameof(filePickerService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        }

        public ObservableCollection<AppPropertyTabModel> AppTabs { get; } = new();

        [ObservableProperty] private AppPropertyTabModel? _selectedAppTab;
        [ObservableProperty] private PropertyCategory _selectedCategory = PropertyCategory.Overview;

        public void LoadEntries(IEnumerable<ApplicationUninstallerEntry> entries)
        {
            AppTabs.Clear();
            foreach (var entry in entries)
            {
                var tab = new AppPropertyTabModel(
                    entry,
                    _propertiesService.GetProperties(entry, PropertyCategory.Overview),
                    _propertiesService.GetProperties(entry, PropertyCategory.FileInfo),
                    _propertiesService.GetProperties(entry, PropertyCategory.Registry),
                    _propertiesService.GetProperties(entry, PropertyCategory.Certificate));
                AppTabs.Add(tab);
            }

            SelectedAppTab = AppTabs.FirstOrDefault();
            SelectedCategory = PropertyCategory.Overview;
        }

        [RelayCommand]
        public async Task CopyCurrentCategoryAsync()
        {
            if (SelectedAppTab == null) return;
            var text = _propertiesService.FormatPropertiesAsText(SelectedAppTab.Entry, SelectedCategory);
            await _clipboardService.SetTextAsync(text).ConfigureAwait(false);
        }

        [RelayCommand]
        public async Task ExportCurrentCategoryAsync()
        {
            if (SelectedAppTab == null) return;
            var path = await _filePickerService.PickSaveFileAsync(
                "Export Properties",
                $"{SelectedAppTab.DisplayName}_{SelectedCategory}.txt",
                new[] { new FileTypeFilter("Text File (*.txt)", ".txt") }).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                var text = _propertiesService.FormatPropertiesAsText(SelectedAppTab.Entry, SelectedCategory);
                await File.WriteAllTextAsync(path, text).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await _dialogService.ShowExceptionAsync(ex).ConfigureAwait(false);
            }
        }
    }
}
