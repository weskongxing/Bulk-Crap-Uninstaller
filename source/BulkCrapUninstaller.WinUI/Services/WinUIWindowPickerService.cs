using System.Diagnostics;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Dispatching;

namespace BulkCrapUninstaller.WinUI.Services;

/// <summary>
/// Crosshair window targeting service using Win32 cursor polling, WindowFromPoint,
/// GetAncestor(GA_ROOT), and a transparent topmost Fluent highlight overlay.
/// </summary>
public sealed class WinUIWindowPickerService : IWindowPickerService
{
    private const int VK_LBUTTON = 0x01;
    private const int VK_ESCAPE = 0x1B;
    private readonly WindowRegistry _windowRegistry;

    public WinUIWindowPickerService(WindowRegistry windowRegistry)
    {
        _windowRegistry = windowRegistry;
    }

    public Task<WindowPickResult?> PickWindowAsync(CancellationToken cancellationToken = default)
    {
        var active = _windowRegistry.GetActiveWindow();
        var dispatcher = active?.DispatcherQueue ?? DispatcherQueue.GetForCurrentThread();
        var tcs = new TaskCompletionSource<WindowPickResult?>();

        void StartLoop()
        {
            var overlay = new WindowHighlightOverlay();
            var ownProcessId = (uint)Environment.ProcessId;
            nint lastTargetHwnd = 0;
            bool sawMouseDown = (Win32Interop.GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;

            var timer = dispatcher.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(25);
            timer.IsRepeating = true;

            void Finish(WindowPickResult? result)
            {
                timer.Stop();
                overlay.Dispose();
                tcs.TrySetResult(result);
            }

            timer.Tick += (_, _) =>
            {
                if (cancellationToken.IsCancellationRequested ||
                    (Win32Interop.GetAsyncKeyState(VK_ESCAPE) & 0x8000) != 0)
                {
                    Finish(null);
                    return;
                }

                if (!Win32Interop.GetCursorPos(out var pt))
                    return;

                var hwnd = Win32Interop.WindowFromPoint(pt);
                if (hwnd != 0)
                {
                    var root = Win32Interop.GetAncestor(hwnd, Win32Interop.GA_ROOT);
                    if (root != 0) hwnd = root;
                }

                if (hwnd != 0 && hwnd != overlay.Handle)
                {
                    Win32Interop.GetWindowThreadProcessId(hwnd, out var pid);
                    if (pid != ownProcessId)
                    {
                        lastTargetHwnd = hwnd;
                        if (Win32Interop.GetWindowRect(hwnd, out var rect))
                        {
                            overlay.HighlightRect(rect);
                        }
                    }
                    else
                    {
                        overlay.Hide();
                        lastTargetHwnd = 0;
                    }
                }

                var isDown = (Win32Interop.GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
                if (sawMouseDown && !isDown)
                {
                    // Released after drag from crosshair
                    Finish(BuildResult(lastTargetHwnd));
                }
                else if (!sawMouseDown && isDown && lastTargetHwnd != 0)
                {
                    // Clicked directly onto target window
                    Finish(BuildResult(lastTargetHwnd));
                }
                else if (isDown)
                {
                    sawMouseDown = true;
                }
            };

            timer.Start();
        }

        if (dispatcher != null)
        {
            if (dispatcher.HasThreadAccess)
                StartLoop();
            else
                dispatcher.TryEnqueue(StartLoop);
        }
        else
        {
            tcs.TrySetResult(null);
        }

        return tcs.Task;
    }

    private static WindowPickResult? BuildResult(nint hwnd)
    {
        if (hwnd == 0) return null;

        Win32Interop.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return null;

        var title = Win32Interop.GetWindowTitle(hwnd);
        string? processName = null;
        string? exePath = null;
        string? dirPath = null;

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            processName = proc.ProcessName;
            exePath = proc.MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(exePath))
                dirPath = Path.GetDirectoryName(exePath);
        }
        catch
        {
            // Access denied on protected process; return partial info.
        }

        return new WindowPickResult(hwnd, (int)pid, title, processName, exePath, dirPath);
    }
}
