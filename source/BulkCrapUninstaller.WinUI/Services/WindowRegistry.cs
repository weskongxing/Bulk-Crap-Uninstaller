using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using BulkCrapUninstaller.WinUI.Helpers;

namespace BulkCrapUninstaller.WinUI.Services;

/// <summary>
/// Tracks all open WinUI 3 windows (MainWindow and secondary tool/dialog windows)
/// via weak references with closed-window protection so appearance updates, dialogs,
/// pickers, and power helpers never dereference a closed Window (avoiding 0x800710DD)
/// and never call WinUI COM properties off the UI thread (avoiding 0x8001010E).
/// </summary>
public sealed class WindowRegistry
{
    private const int RpcEWrongThread = unchecked((int)0x8001010E);

    private readonly object _gate = new();
    private readonly List<WeakReference<Window>> _windows = new();
    private readonly HashSet<Window> _closedWindows = new(ReferenceEqualityComparer.Instance);
    private readonly ConditionalWeakTable<XamlRoot, SemaphoreSlim> _perRootDialogGates = new();
    private WeakReference<Window>? _mainWindow;
    private WeakReference<Window>? _activeWindow;
    private DispatcherQueue? _uiDispatcher;

    /// <summary>
    /// Thread-safe WinUI DispatcherQueue captured on the UI thread when the first window registers.
    /// </summary>
    public DispatcherQueue? UiDispatcher => _uiDispatcher;

    /// <summary>
    /// Fallback process-wide dialog gate used only when no XamlRoot is available.
    /// Prefer <see cref="GetDialogGate(XamlRoot?)"/> so dialogs on secondary windows
    /// (e.g. JunkRemoveWindow) never block MainWindow dialogs or Refresh progress.
    /// </summary>
    public SemaphoreSlim DialogGate { get; } = new(1, 1);

    /// <summary>
    /// Returns the per-XamlRoot dialog gate (WinUI 3's 1-ContentDialog limit is per-XamlRoot,
    /// not process-wide). Prevents cross-window dialog deadlocks.
    /// </summary>
    public SemaphoreSlim GetDialogGate(XamlRoot? xamlRoot)
    {
        if (xamlRoot == null)
            return DialogGate;

        return _perRootDialogGates.GetValue(xamlRoot, _ => new SemaphoreSlim(1, 1));
    }

    public event Action<Window>? WindowRegistered;

    public void Register(Window window, bool isMain = false)
    {
        lock (_gate)
        {
            PruneLocked();
            _closedWindows.Remove(window);
            _uiDispatcher ??= window.DispatcherQueue;
            if (!_windows.Any(w => w.TryGetTarget(out var target) && ReferenceEquals(target, window)))
            {
                _windows.Add(new WeakReference<Window>(window));
            }

            if (isMain)
            {
                _mainWindow = new WeakReference<Window>(window);
            }

            _activeWindow = new WeakReference<Window>(window);
        }

        window.Activated += (_, _) =>
        {
            lock (_gate)
            {
                if (!_closedWindows.Contains(window))
                {
                    _activeWindow = new WeakReference<Window>(window);
                }
            }
        };

        window.Closed += (_, _) =>
        {
            Win32Interop.RemoveThemeBackgroundSubclass(window);
            Unregister(window);
        };

        // Cloak before styling/activating so Win32 HWND never reveals an unstyled white frame on open.
        Win32Interop.SetWindowCloaked(window, true);
        Win32Interop.ApplyAppIcon(window);
        Win32Interop.ApplyRoundedCorners(window);
        FlyoutBackdropHelper.AttachToWindow(window);

        try
        {
            var appWindow = Win32Interop.GetAppWindow(window);
            appWindow.Closing += (sender, args) =>
            {
                // Registered after window-specific Closing handlers (e.g., UninstallProgressWindow),
                // so cancelled closes are respected untouched.
                if (args.Cancel)
                    return;

                // Cloak and hide before WinUI tears down the XAML tree & SystemBackdrop to prevent
                // the 1-frame white Win32 surface flash on close.
                Win32Interop.SetWindowCloaked(window, true);
                try { sender.Hide(); } catch { }
            };
        }
        catch
        {
            // Ignore AppWindow hook errors during shutdown.
        }

        WindowRegistered?.Invoke(window);
    }

    public void Unregister(Window window)
    {
        lock (_gate)
        {
            _closedWindows.Add(window);
            _windows.RemoveAll(w => !w.TryGetTarget(out var target) || ReferenceEquals(target, window));
            if (_activeWindow != null && (!_activeWindow.TryGetTarget(out var a) || ReferenceEquals(a, window)))
            {
                _activeWindow = _mainWindow;
            }
            if (_mainWindow != null && (!_mainWindow.TryGetTarget(out var m) || ReferenceEquals(m, window)))
            {
                _mainWindow = null;
            }
        }
    }

    public bool IsWindowOpen(Window? window)
    {
        if (window == null) return false;
        lock (_gate)
        {
            if (_closedWindows.Contains(window))
                return false;
        }

        // Never probe Window.Content from a background thread (that throws 0x8001010E RPC_E_WRONG_THREAD!).
        // On background threads, _closedWindows tracking is authoritative.
        var dq = _uiDispatcher;
        if (dq != null && !dq.HasThreadAccess)
        {
            return true;
        }

        try
        {
            _ = window.Content;
            return true;
        }
        catch (COMException ex) when (ex.HResult == RpcEWrongThread)
        {
            return true;
        }
        catch (COMException)
        {
            Unregister(window);
            return false;
        }
        catch (ObjectDisposedException)
        {
            Unregister(window);
            return false;
        }
    }

    public Window? GetMainWindow()
    {
        Window? candidate;
        lock (_gate)
        {
            if (_mainWindow != null && _mainWindow.TryGetTarget(out var main) && !_closedWindows.Contains(main))
                candidate = main;
            else
            {
                PruneLocked();
                candidate = null;
                foreach (var wr in _windows)
                {
                    if (wr.TryGetTarget(out var w) && !_closedWindows.Contains(w))
                    {
                        candidate = w;
                        break;
                    }
                }
            }
        }

        return IsWindowOpen(candidate) ? candidate : null;
    }

    public Window? GetActiveWindow()
    {
        Window? active = null;
        lock (_gate)
        {
            if (_activeWindow != null && _activeWindow.TryGetTarget(out var a) && !_closedWindows.Contains(a))
                active = a;
        }

        if (IsWindowOpen(active))
            return active;

        return GetMainWindow();
    }

    public void CloseAllSecondaryWindows(Window? exceptWindow = null)
    {
        var targets = GetAllOpenWindows()
            .Where(w => exceptWindow == null || !ReferenceEquals(w, exceptWindow))
            .ToList();

        foreach (var w in targets)
        {
            try
            {
                Win32Interop.SetWindowCloaked(w, true);
                w.Close();
            }
            catch
            {
                // Ignore windows already tearing down.
            }
        }
    }

    public IReadOnlyList<Window> GetAllOpenWindows()
    {
        List<Window> snapshot;
        lock (_gate)
        {
            PruneLocked();
            snapshot = new List<Window>(_windows.Count);
            foreach (var wr in _windows)
            {
                if (wr.TryGetTarget(out var w) && !_closedWindows.Contains(w))
                    snapshot.Add(w);
            }
        }

        var open = new List<Window>(snapshot.Count);
        foreach (var w in snapshot)
        {
            if (IsWindowOpen(w))
                open.Add(w);
        }

        return open;
    }

    public XamlRoot? GetActiveXamlRoot()
    {
        var active = GetActiveWindow();
        var root = TryGetXamlRoot(active);
        if (root != null)
            return root;

        var main = GetMainWindow();
        if (!ReferenceEquals(main, active))
            return TryGetXamlRoot(main);

        return null;
    }

    public nint GetActiveHwnd()
    {
        var window = GetActiveWindow() ?? GetMainWindow();
        if (window == null) return 0;
        try
        {
            return Win32Interop.GetHwnd(window);
        }
        catch
        {
            return 0;
        }
    }

    public XamlRoot? TryGetXamlRoot(Window? window)
    {
        if (window == null) return null;
        try
        {
            return window.Content?.XamlRoot;
        }
        catch (COMException)
        {
            Unregister(window);
            return null;
        }
        catch (ObjectDisposedException)
        {
            Unregister(window);
            return null;
        }
    }

    private void PruneLocked()
    {
        _windows.RemoveAll(w => !w.TryGetTarget(out var target) || _closedWindows.Contains(target));
    }
}
