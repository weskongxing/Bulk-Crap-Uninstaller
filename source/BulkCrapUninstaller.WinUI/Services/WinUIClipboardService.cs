using BulkCrapUninstaller.Application.Abstractions;
using Windows.ApplicationModel.DataTransfer;

namespace BulkCrapUninstaller.WinUI.Services;

public sealed class WinUIClipboardService : IClipboardService
{
    private readonly WindowRegistry _windowRegistry;

    public WinUIClipboardService(WindowRegistry windowRegistry)
    {
        _windowRegistry = windowRegistry;
    }

    public Task SetTextAsync(string text)
    {
        var window = _windowRegistry.GetActiveWindow();
        if (window?.DispatcherQueue != null && !window.DispatcherQueue.HasThreadAccess)
        {
            var tcs = new TaskCompletionSource();
            window.DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    SetClipboardTextCore(text);
                    tcs.SetResult();
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            });
            return tcs.Task;
        }

        SetClipboardTextCore(text);
        return Task.CompletedTask;
    }

    public async Task<string?> GetTextAsync()
    {
        var content = Clipboard.GetContent();
        if (content.Contains(StandardDataFormats.Text))
        {
            return await content.GetTextAsync();
        }
        return null;
    }

    private static void SetClipboardTextCore(string text)
    {
        var package = new DataPackage();
        package.SetText(text ?? string.Empty);
        Clipboard.SetContent(package);
        Clipboard.Flush();
    }
}
