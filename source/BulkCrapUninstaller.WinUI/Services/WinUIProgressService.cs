using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.WinUI.Views.Dialogs;
using Microsoft.UI.Xaml.Controls;

namespace BulkCrapUninstaller.WinUI.Services;

/// <summary>
/// Dual-progress-bar cancellable Fluent progress dialog service (replaces legacy KlocTools LoadingDialog).
/// </summary>
public sealed class WinUIProgressService : IProgressService
{
    private readonly WindowRegistry _windowRegistry;

    public WinUIProgressService(WindowRegistry windowRegistry)
    {
        _windowRegistry = windowRegistry;
    }

    public async Task<Exception?> RunWithProgressAsync(string title, Func<IProgressReporter, Task> work, bool canCancel = true)
    {
        var dq = _windowRegistry.UiDispatcher;
        var window = _windowRegistry.GetActiveWindow() ?? _windowRegistry.GetMainWindow();
        dq ??= window?.DispatcherQueue;
        if (window == null || dq == null)
        {
            using var headlessCts = new CancellationTokenSource();
            var headlessReporter = new NullProgressReporter(headlessCts.Token);
            try
            {
                await work(headlessReporter);
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        }

        var tcs = new TaskCompletionSource<Exception?>();
        void Start()
        {
            _ = ExecuteOnUiThreadAsync(window, title, work, canCancel, tcs);
        }

        if (dq.HasThreadAccess)
            Start();
        else
            dq.TryEnqueue(Start);

        return await tcs.Task;
    }

    private async Task ExecuteOnUiThreadAsync(
        Microsoft.UI.Xaml.Window window,
        string title,
        Func<IProgressReporter, Task> work,
        bool canCancel,
        TaskCompletionSource<Exception?> tcs)
    {
        await _windowRegistry.DialogGate.WaitAsync();
        using var cts = new CancellationTokenSource();
        var xamlRoot = _windowRegistry.GetActiveXamlRoot();
        if (xamlRoot == null)
        {
            _windowRegistry.DialogGate.Release();
            try
            {
                await Task.Run(() => work(new NullProgressReporter(cts.Token)));
                tcs.TrySetResult(null);
            }
            catch (Exception ex)
            {
                tcs.TrySetResult(ex);
            }
            return;
        }

        var dialog = new ProgressOverlayDialog(title, canCancel, cts, window.DispatcherQueue);
        Helpers.ContentDialogHelper.Prepare(dialog, xamlRoot);

        Exception? captured = null;
        var dialogTask = dialog.ShowAsync().AsTask();

        try
        {
            await Task.Run(async () =>
            {
                try
                {
                    await work(dialog);
                }
                catch (OperationCanceledException)
                {
                    // Cancelled by user; treat gracefully.
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
            });
        }
        finally
        {
            try
            {
                dialog.Hide();
            }
            catch
            {
                // Dialog may already be closed.
            }

            try
            {
                await dialogTask;
            }
            catch
            {
                // Ignore dialog dismissal cancellation.
            }

            _windowRegistry.DialogGate.Release();
            tcs.TrySetResult(captured);
        }
    }

    private sealed class NullProgressReporter(CancellationToken token) : IProgressReporter
    {
        public CancellationToken CancellationToken { get; } = token;
        public void SetTitle(string title) { }
        public void SetPrimaryProgress(int current, int maximum, string? message = null) { }
        public void SetPrimaryIndeterminate(string? message = null) { }
        public void SetSecondaryVisible(bool visible) { }
        public void SetSecondaryProgress(int current, int maximum, string? message = null) { }
        public void SetSecondaryIndeterminate(string? message = null) { }
    }
}
