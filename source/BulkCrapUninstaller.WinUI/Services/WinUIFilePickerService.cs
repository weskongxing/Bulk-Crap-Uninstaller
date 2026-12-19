using BulkCrapUninstaller.Application.Abstractions;
using Microsoft.Windows.Storage.Pickers;
using WinUIInterop = Microsoft.UI.Win32Interop;

namespace BulkCrapUninstaller.WinUI.Services;

/// <summary>
/// Elevated-safe file and folder pickers powered by Windows App SDK 1.8
/// Microsoft.Windows.Storage.Pickers (zero WinForms dependencies, works under requireAdministrator).
/// </summary>
public sealed class WinUIFilePickerService : IFilePickerService
{
    private readonly WindowRegistry _windowRegistry;

    public WinUIFilePickerService(WindowRegistry windowRegistry)
    {
        _windowRegistry = windowRegistry;
    }

    public async Task<string?> PickOpenFileAsync(
        string title,
        IReadOnlyList<FileTypeFilter> filters,
        string? initialDirectory = null)
    {
        var hwnd = _windowRegistry.GetActiveHwnd();
        var windowId = WinUIInterop.GetWindowIdFromWindow(hwnd);
        var picker = new FileOpenPicker(windowId)
        {
            ViewMode = PickerViewMode.List,
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary
        };

        if (filters == null || filters.Count == 0)
        {
            picker.FileTypeFilter.Add("*");
        }
        else
        {
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var filter in filters)
            {
                foreach (var ext in filter.Extensions)
                {
                    var normalized = NormalizeExtension(ext);
                    if (added.Add(normalized))
                    {
                        picker.FileTypeFilter.Add(normalized);
                    }
                }
            }

            if (picker.FileTypeFilter.Count == 0)
            {
                picker.FileTypeFilter.Add("*");
            }
        }

        var result = await picker.PickSingleFileAsync();
        return result?.Path;
    }

    public async Task<string?> PickSaveFileAsync(
        string title,
        string suggestedFileName,
        IReadOnlyList<FileTypeFilter> filters,
        string? initialDirectory = null)
    {
        var hwnd = _windowRegistry.GetActiveHwnd();
        var windowId = WinUIInterop.GetWindowIdFromWindow(hwnd);
        var picker = new FileSavePicker(windowId)
        {
            SuggestedFileName = suggestedFileName,
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary
        };

        if (filters != null && filters.Count > 0)
        {
            foreach (var filter in filters)
            {
                var exts = filter.Extensions
                    .Select(NormalizeExtension)
                    .Where(e => e != "*")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (exts.Count > 0)
                {
                    var displayName = string.IsNullOrWhiteSpace(filter.DisplayName)
                        ? string.Join(", ", exts)
                        : filter.DisplayName;
                    picker.FileTypeChoices.Add(displayName, exts);
                }
            }
        }

        if (picker.FileTypeChoices.Count == 0)
        {
            picker.FileTypeChoices.Add("All Files", new List<string> { ".txt" });
        }

        var result = await picker.PickSaveFileAsync();
        return result?.Path;
    }

    public async Task<string?> PickFolderAsync(string title, string? initialDirectory = null)
    {
        var hwnd = _windowRegistry.GetActiveHwnd();
        var windowId = WinUIInterop.GetWindowIdFromWindow(hwnd);
        var picker = new FolderPicker(windowId)
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder
        };

        var result = await picker.PickSingleFolderAsync();
        return result?.Path;
    }

    private static string NormalizeExtension(string ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return "*";
        var trimmed = ext.Trim();
        if (trimmed is "*" or "*.*") return "*";
        if (trimmed.StartsWith("*.")) trimmed = trimmed[1..];
        if (!trimmed.StartsWith('.')) trimmed = "." + trimmed;
        return trimmed;
    }
}
