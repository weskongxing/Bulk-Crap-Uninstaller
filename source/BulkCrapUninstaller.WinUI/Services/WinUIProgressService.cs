using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.WinUI.Views.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BulkCrapUninstaller.WinUI.Services;

/// <summary>
/// Dual-progress-bar cancellable Fluent progress dialog service (replaces legacy KlocTools LoadingDialog).
/// Leak-proof per-XamlRoot gating and race-safe fast-completion dismissal guarantee that
/// ProgressOverlayDialog can never hang awaiting dialogTask or leak DialogGate.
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
            return await RunHeadlessAsync(work);
        }

        var tcs = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Start()
        {
            _ = ExecuteOnUiThreadAsync(window, title, work, canCancel, tcs);
        }

        if (dq.HasThreadAccess)
            Start();
        else if (!dq.TryEnqueue(Start))
            return await RunHeadlessAsync(work);

        return await tcs.Task;
    }

    private static async Task<Exception?> RunHeadlessAsync(Func<IProgressReporter, Task> work)
    {
        using var headlessCts = new CancellationTokenSource();
        var headlessReporter = new NullProgressReporter(headlessCts.Token);
        try
        {
            await Task.Run(() => work(headlessReporter));
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    private async Task ExecuteOnUiThreadAsync(
        Window fallbackWindow,
        string title,
        Func<IProgressReporter, Task> work,
        bool canCancel,
        TaskCompletionSource<Exception?> tcs)
    {
        using var cts = new CancellationTokenSource();

        // Pick a live XamlRoot (prefer active window, fall back to main window) and acquire its per-XamlRoot gate.
        var hostWindow = _windowRegistry.GetActiveWindow() ?? _windowRegistry.GetMainWindow() ?? fallbackWindow;
        var xamlRoot = _windowRegistry.TryGetXamlRoot(hostWindow) ?? _windowRegistry.GetActiveXamlRoot();
        if (xamlRoot == null)
        {
            var err = await RunHeadlessAsync(work);
            tcs.TrySetResult(err);
            return;
        }

        var gate = _windowRegistry.GetDialogGate(xamlRoot);
        await gate.WaitAsync();
        Exception? captured = null;
        ProgressOverlayDialog? dialog = null;
        Task<ContentDialogResult>? dialogTask = null;
        var workFinished = false;

        try
        {
            // Re-verify XamlRoot after waiting on the gate in case the host window closed while waiting.
            xamlRoot = _windowRegistry.TryGetXamlRoot(hostWindow) ?? _windowRegistry.GetActiveXamlRoot();
            if (xamlRoot == null)
            {
                captured = await RunHeadlessAsync(work);
                return;
            }

            dialog = new ProgressOverlayDialog(title, canCancel, cts, hostWindow.DispatcherQueue);
            Helpers.ContentDialogHelper.Prepare(dialog, xamlRoot);

            // Race-safe fast-completion guard: if work finishes before WinUI completes the open animation,
            // calling Hide() before Opened is a WinUI 3 no-op. Hiding inside Opened guarantees immediate dismissal!
            dialog.Opened += (sender, _) =>
            {
                if (Volatile.Read(ref workFinished))
                {
                    try { sender.Hide(); } catch { }
                }
            };

            try
            {
                dialogTask = dialog.ShowAsync().AsTask();
            }
            catch (Exception showEx)
            {
                // If WinUI rejects ShowAsync (e.g., 0x80000019 or window closing), still execute work
                // cleanly without blocking or leaking the gate!
                Console.Error.WriteLine("[WinUIProgressService.ShowAsync] " + showEx.Message);
                dialog = null;
                dialogTask = null;
            }

            IProgressReporter reporter = dialog != null ? dialog : new NullProgressReporter(cts.Token);
            await Task.Run(async () =>
            {
                try
                {
                    await work(reporter);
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
        catch (Exception outerEx)
        {
            captured ??= outerEx;
        }
        finally
        {
            Volatile.Write(ref workFinished, true);

            if (dialog != null)
            {
                try { dialog.Hide(); } catch { }

                if (dialogTask != null && !dialogTask.IsCompleted)
                {
                    // Wait briefly for WinUI to finish dismissing, retry Hide() once if it was mid-open,
                    // and NEVER hang indefinitely if a window tore down mid-dialog.
                    var completed = await Task.WhenAny(dialogTask, Task.Delay(600));
                    if (completed != dialogTask)
                    {
                        try { dialog.Hide(); } catch { }
                        await Task.WhenAny(dialogTask, Task.Delay(600));
                    }
                }
            }

            gate.Release();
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
