using System.Collections.ObjectModel;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Views.Windows;

/// <summary>
/// Crosshair window picker + UIPI-enabled elevated drag-and-drop file/folder targeter.
/// </summary>
public sealed partial class TargetWindow : Window
{
    private readonly IWindowPickerService _windowPickerService;
    private readonly IFilePickerService _filePickerService;
    private readonly IWindowService _windowService;
    private readonly ObservableCollection<string> _targetPaths = new();
    private readonly WindowDragDropHelper _dragDropHelper;

    public IReadOnlyList<string>? ConfirmedTargets { get; private set; }

    public TargetWindow(
        IWindowPickerService windowPickerService,
        IFilePickerService filePickerService,
        IWindowService windowService)
    {
        _windowPickerService = windowPickerService;
        _filePickerService = filePickerService;
        _windowService = windowService;
        InitializeComponent();

        Win32Interop.ApplyAppIcon(this);
        TitleBarHelper.Configure(this, AppTitleBar, tall: false);

        var appWindow = Win32Interop.GetAppWindow(this);
        appWindow.Resize(new SizeInt32(560, 520));
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
        }

        TargetsListView.ItemsSource = _targetPaths;
        _dragDropHelper = new WindowDragDropHelper(this, paths =>
        {
            DispatcherQueue.TryEnqueue(() => AddPaths(paths));
        });

        Closed += (_, _) => _dragDropHelper.Dispose();
    }

    private async void CrosshairButton_Click(object sender, RoutedEventArgs e)
    {
        CrosshairButton.IsEnabled = false;
        CrosshairStatusText.Text = UiLocalizer.T("UI.Target.PickWindowDesc", "Click the target button, then hover and click any external application window (Esc to cancel).");
        _windowService.SetMainWindowVisible(false);

        try
        {
            var result = await _windowPickerService.PickWindowAsync();
            if (result != null)
            {
                var path = !string.IsNullOrWhiteSpace(result.DirectoryPath)
                    ? result.DirectoryPath
                    : result.ExecutablePath;
                if (!string.IsNullOrWhiteSpace(path))
                {
                    AddPaths(new[] { path });
                    CrosshairStatusText.Text = $"Captured: {result.ProcessName} ({result.WindowTitle}) → {path}";
                }
                else
                {
                    CrosshairStatusText.Text = $"Captured PID {result.ProcessId}, but could not resolve executable path.";
                }
            }
            else
            {
                CrosshairStatusText.Text = UiLocalizer.T("UI.Common.Cancel", "Cancel");
            }
        }
        finally
        {
            _windowService.SetMainWindowVisible(true);
            CrosshairButton.IsEnabled = true;
            Activate();
        }
    }

    private async void BrowseFile_Click(object sender, RoutedEventArgs e)
    {
        var path = await _filePickerService.PickOpenFileAsync(
            "Select Application Executable or Shortcut",
            new[] { new FileTypeFilter("Programs & Shortcuts", ".exe", ".lnk", ".msi", "*") });
        if (!string.IsNullOrWhiteSpace(path))
        {
            AddPaths(new[] { path });
        }
    }

    private async void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = await _filePickerService.PickFolderAsync("Select Application Installation Folder");
        if (!string.IsNullOrWhiteSpace(folder))
        {
            AddPaths(new[] { folder });
        }
    }

    private void ClearTargets_Click(object sender, RoutedEventArgs e)
    {
        _targetPaths.Clear();
        FindButton.IsEnabled = false;
    }

    private void AddPaths(IEnumerable<string> paths)
    {
        foreach (var raw in paths)
        {
            var normalized = File.Exists(raw) ? Path.GetDirectoryName(raw) ?? raw : raw;
            if (!string.IsNullOrWhiteSpace(normalized) &&
                !_targetPaths.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                _targetPaths.Add(normalized);
            }
        }

        FindButton.IsEnabled = _targetPaths.Count > 0;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        ConfirmedTargets = null;
        Close();
    }

    private void Find_Click(object sender, RoutedEventArgs e)
    {
        ConfirmedTargets = _targetPaths.ToList();
        Close();
    }
}
