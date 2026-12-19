using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BulkCrapUninstaller.Application.ViewModels
{
    public partial class TargetWindowViewModel : ObservableObject
    {
        private readonly IWindowPickerService _windowPickerService;
        private readonly IFilePickerService _filePickerService;
        private readonly IWindowService _windowService;

        public TargetWindowViewModel(
            IWindowPickerService windowPickerService,
            IFilePickerService filePickerService,
            IWindowService windowService)
        {
            _windowPickerService = windowPickerService ?? throw new ArgumentNullException(nameof(windowPickerService));
            _filePickerService = filePickerService ?? throw new ArgumentNullException(nameof(filePickerService));
            _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
        }

        public ObservableCollection<string> TargetDirectories { get; } = new();

        [ObservableProperty] private bool _isPickingWindow;
        [ObservableProperty] private string _statusMessage = string.Empty;
        [ObservableProperty] private WindowPickResult? _lastPickedWindow;

        public IReadOnlyList<string>? ConfirmedDirectories { get; private set; }

        public event EventHandler<bool>? Completed;

        [RelayCommand]
        public async Task PickExternalWindowAsync()
        {
            if (IsPickingWindow) return;
            IsPickingWindow = true;
            _windowService.SetMainWindowVisible(false);

            try
            {
                var result = await _windowPickerService.PickWindowAsync().ConfigureAwait(false);
                LastPickedWindow = result;
                if (result != null && !string.IsNullOrWhiteSpace(result.DirectoryPath))
                {
                    AddPath(result.DirectoryPath);
                    StatusMessage = $"Captured: {result.ProcessName} ({result.DirectoryPath})";
                }
            }
            finally
            {
                IsPickingWindow = false;
                _windowService.SetMainWindowVisible(true);
            }
        }

        [RelayCommand]
        public async Task BrowseFolderAsync()
        {
            var folder = await _filePickerService.PickFolderAsync(Localisable.FileTargeter_SelectDirectoryWithAppsToRemove).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(folder))
                AddPath(folder);
        }

        [RelayCommand]
        public async Task BrowseFileAsync()
        {
            var file = await _filePickerService.PickOpenFileAsync(
                "Select Application File",
                new[] { new FileTypeFilter("Executable or Shortcut (*.exe;*.lnk)", ".exe", ".lnk"), new FileTypeFilter("All Files (*.*)", "*") }).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(file))
                AddPath(file);
        }

        public void AddDroppedPaths(IEnumerable<string> paths)
        {
            foreach (var p in paths)
                AddPath(p);
        }

        public void AddPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;

            var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return;

            if (!TargetDirectories.Any(d => d.Equals(dir, StringComparison.OrdinalIgnoreCase)))
                TargetDirectories.Add(dir);
        }

        [RelayCommand]
        public void RemoveDirectory(string? path)
        {
            if (path != null)
                TargetDirectories.Remove(path);
        }

        [RelayCommand]
        public void ClearDirectories()
        {
            TargetDirectories.Clear();
        }

        [RelayCommand]
        public void Confirm()
        {
            ConfirmedDirectories = TargetDirectories.ToList();
            Completed?.Invoke(this, ConfirmedDirectories.Count > 0);
        }

        [RelayCommand]
        public void Cancel()
        {
            ConfirmedDirectories = null;
            Completed?.Invoke(this, false);
        }
    }
}
