using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Services;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UninstallTools;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Views.Windows;

public sealed partial class PropertiesWindow : Window
{
    private readonly IReadOnlyList<ApplicationUninstallerEntry> _entries;
    private readonly IAppPropertiesService _propertiesService;
    private readonly IClipboardService _clipboardService;
    private readonly IFilePickerService _filePickerService;
    private readonly IDialogService _dialogService;

    private ApplicationUninstallerEntry? _currentEntry;
    private PropertyCategory _currentCategory = PropertyCategory.Overview;
    private bool _isInitialized;

    public PropertiesWindow(
        IReadOnlyList<ApplicationUninstallerEntry> entries,
        IAppPropertiesService propertiesService,
        IClipboardService clipboardService,
        IFilePickerService filePickerService,
        IDialogService dialogService)
    {
        _entries = entries;
        _propertiesService = propertiesService;
        _clipboardService = clipboardService;
        _filePickerService = filePickerService;
        _dialogService = dialogService;

        InitializeComponent();
        _isInitialized = true;

        Win32Interop.ApplyAppIcon(this);
        TitleBarHelper.Configure(this, AppTitleBar, tall: false);

        var appWindow = Win32Interop.GetAppWindow(this);
        appWindow.Resize(new SizeInt32(820, 620));

        var unnamed = UiLocalizer.T("UI.Properties.UnnamedApp", "(Unnamed)");
        AppSelectorCombo.ItemsSource = _entries.Select(e => e.DisplayName ?? unnamed).ToList();
        AppCountText.Text = string.Format(
            UiLocalizer.T("UI.Properties.SelectedCountFormat", "{0} selected"),
            _entries.Count);
        if (_entries.Count > 0)
        {
            AppSelectorCombo.SelectedIndex = 0;
            _currentEntry = _entries[0];
            LoadProperties();
        }
    }

    private void AppSelectorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        var idx = AppSelectorCombo.SelectedIndex;
        if (idx >= 0 && idx < _entries.Count)
        {
            _currentEntry = _entries[idx];
            LoadProperties();
        }
    }

    private void CategorySelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_isInitialized) return;
        if (sender.SelectedItem?.Tag is string tag && Enum.TryParse<PropertyCategory>(tag, out var cat))
        {
            _currentCategory = cat;
            LoadProperties();
        }
    }

    private void LoadProperties()
    {
        if (_currentEntry == null) return;
        var items = _propertiesService.GetProperties(_currentEntry, _currentCategory);
        PropertiesListView.ItemsSource = items;
    }

    private async void CopyTab_Click(object sender, RoutedEventArgs e)
    {
        if (_currentEntry == null) return;
        var text = _propertiesService.FormatPropertiesAsText(_currentEntry, _currentCategory);
        await _clipboardService.SetTextAsync(text);
    }

    private async void ExportText_Click(object sender, RoutedEventArgs e)
    {
        if (_currentEntry == null) return;
        var safeName = string.Join("_", (_currentEntry.DisplayName ?? "properties").Split(Path.GetInvalidFileNameChars()));
        var path = await _filePickerService.PickSaveFileAsync(
            "Export Application Properties",
            $"{safeName}_properties.txt",
            new[] { new FileTypeFilter("Text File", ".txt") });
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var sections = new[]
            {
                $"=== Overview ===\n{_propertiesService.FormatPropertiesAsText(_currentEntry, PropertyCategory.Overview)}",
                $"=== File Info ===\n{_propertiesService.FormatPropertiesAsText(_currentEntry, PropertyCategory.FileInfo)}",
                $"=== Registry ===\n{_propertiesService.FormatPropertiesAsText(_currentEntry, PropertyCategory.Registry)}",
                $"=== Certificate ===\n{_propertiesService.FormatPropertiesAsText(_currentEntry, PropertyCategory.Certificate)}"
            };
            await File.WriteAllTextAsync(path, string.Join("\n\n", sections));
        }
        catch (Exception ex)
        {
            await _dialogService.ShowExceptionAsync(ex, "Export Failed");
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
