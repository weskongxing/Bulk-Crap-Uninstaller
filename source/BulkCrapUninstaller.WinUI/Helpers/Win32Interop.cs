using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;

namespace BulkCrapUninstaller.WinUI.Helpers;

/// <summary>
/// Native Win32 interop helpers for WinUI 3 Unpackaged elevated desktop scenarios:
/// single-instance activation, UIPI-safe WM_DROPFILES, crosshair window targeting,
/// layered highlight overlay, taskbar flashing, and AppWindow icon/geometry helpers.
/// </summary>
internal static class Win32Interop
{
    public const uint WM_ERASEBKGND = 0x0014;
    public const uint WM_NCDESTROY = 0x0082;
    public const uint WM_ENTERSIZEMOVE = 0x0231;
    public const uint WM_EXITSIZEMOVE = 0x0232;
    public const uint WM_DROPFILES = 0x0233;
    public const uint WM_COPYDATA = 0x004A;
    public const uint WM_COPYGLOBALDATA = 0x0049;
    public const uint MSGFLT_ALLOW = 1;

    public const int SW_RESTORE = 9;
    public const int SW_SHOWNA = 8;

    public const uint GA_ROOT = 2;

    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_EX_TOPMOST = 0x00000008;

    public const uint LWA_ALPHA = 0x2;
    public const uint LWA_COLORKEY = 0x1;

    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOSIZE = 0x0001;
    public static readonly nint HWND_TOPMOST = new(-1);

    public const uint FLASHW_STOP = 0;
    public const uint FLASHW_ALL = 3;
    public const uint FLASHW_TIMERNOFG = 12;

    public const uint MB_ICONINFORMATION = 0x00000040;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FLASHWINFO
    {
        public uint cbSize;
        public nint hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CHANGEFILTERSTRUCT
    {
        public uint cbSize;
        public uint ExtStatus;
    }

    public delegate nint SUBCLASSPROC(nint hWnd, uint uMsg, nuint wParam, nint lParam, nuint uIdSubclass, nuint dwRefData);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

    [DllImport("user32.dll")]
    public static extern bool MessageBeep(uint uType);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool ChangeWindowMessageFilterEx(nint hWnd, uint msg, uint action, ref CHANGEFILTERSTRUCT changeInfo);

    [DllImport("shell32.dll")]
    public static extern void DragAcceptFiles(nint hWnd, bool fAccept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern uint DragQueryFile(nint hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    [DllImport("shell32.dll")]
    public static extern void DragFinish(nint hDrop);

    [DllImport("comctl32.dll", SetLastError = true)]
    public static extern bool SetWindowSubclass(nint hWnd, SUBCLASSPROC pfnSubclass, nuint uIdSubclass, nuint dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    public static extern bool RemoveWindowSubclass(nint hWnd, SUBCLASSPROC pfnSubclass, nuint uIdSubclass);

    [DllImport("comctl32.dll")]
    public static extern nint DefSubclassProc(nint hWnd, uint uMsg, nuint wParam, nint lParam);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern nint WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    public static extern nint GetAncestor(nint hWnd, uint gaFlags);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern bool GetClientRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern int FillRect(nint hDC, ref RECT lprc, nint hbr);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(nint hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    public static extern nint SetCapture(nint hWnd);

    [DllImport("user32.dll")]
    public static extern bool ReleaseCapture();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static extern nint GetWindowLongPtr(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    public static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll")]
    public static extern bool SetLayeredWindowAttributes(nint hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    public const uint DWMWA_CLOAK = 13;
    public const uint DWMWA_CLOAKED = 14;
    public const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const uint DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const int DWMWCP_ROUND = 2;
    private const int GCLP_HBRBACKGROUND = -10;
    private const nuint ThemeBgSubclassId = 0x4655_4247; // "FUBG"

    private static readonly nint DarkFrameBrush = CreateSolidBrush(0x00202020); // BGR #202020
    private static readonly nint LightFrameBrush = CreateSolidBrush(0x00F3F3F3); // BGR #F3F3F3
    private static readonly ConcurrentDictionary<nint, ThemeBgSubclassState> ThemeBgSubclasses = new();
    private static readonly HashSet<object> ActiveUncloakGuards = new();

    private sealed class ThemeBgSubclassState
    {
        public volatile bool IsDark;
        public volatile bool HasUncloaked;
        public volatile bool IsInSizeMove;
        public SUBCLASSPROC Proc = null!;
        public readonly object SizeMoveGate = new();
        public readonly List<(Action? OnEnter, Action? OnExit)> SizeMoveCallbacks = new();
    }

    [DllImport("gdi32.dll")]
    private static extern nint CreateSolidBrush(uint crColor);

    [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")]
    private static extern nint SetClassLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmSetWindowAttribute(nint hwnd, uint dwAttribute, ref int pvAttribute, uint cbAttribute);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmGetWindowAttribute(nint hwnd, uint dwAttribute, out int pvAttribute, uint cbAttribute);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(nint hWnd);

    public static nint GetHwnd(Window window) => WindowNative.GetWindowHandle(window);

    public static AppWindow GetAppWindow(Window window)
    {
        var hwnd = GetHwnd(window);
        var windowId = Win32InteropWindowId(hwnd);
        return AppWindow.GetFromWindowId(windowId);
    }

    private static WindowId Win32InteropWindowId(nint hwnd)
        => Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);

    public static void ApplyAppIcon(Window window)
    {
        try
        {
            var appWindow = GetAppWindow(window);
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "logo.ico");
            if (File.Exists(iconPath))
            {
                appWindow.SetIcon(iconPath);
            }
        }
        catch
        {
            // Ignore icon errors on exotic environments.
        }
    }

    public static void ApplyRoundedCorners(Window window)
    {
        try
        {
            var hwnd = GetHwnd(window);
            if (hwnd == 0) return;
            var pref = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch
        {
            // Windows 10 or non-DWM environments ignore gracefully.
        }
    }

    public static void ApplyImmersiveDarkMode(Window window, bool isDark)
    {
        try
        {
            var hwnd = GetHwnd(window);
            if (hwnd == 0) return;
            var value = isDark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
            _ = SetClassLongPtr(hwnd, GCLP_HBRBACKGROUND, isDark ? DarkFrameBrush : LightFrameBrush);
            InstallOrUpdateThemeBackgroundSubclass(hwnd, isDark);
        }
        catch
        {
            // Ignore on older OS builds.
        }
    }

    public static void SetWindowCloaked(Window window, bool cloaked)
    {
        try
        {
            var hwnd = GetHwnd(window);
            if (hwnd == 0) return;
            var value = cloaked ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref value, sizeof(int));
        }
        catch
        {
            // Ignore on non-DWM / closing windows.
        }
    }

    public static void RemoveThemeBackgroundSubclass(Window window)
    {
        try
        {
            var hwnd = GetHwnd(window);
            if (hwnd == 0) return;
            if (ThemeBgSubclasses.TryRemove(hwnd, out var state))
            {
                _ = RemoveWindowSubclass(hwnd, state.Proc, ThemeBgSubclassId);
            }
        }
        catch
        {
            // Ignore if HWND is already destroyed.
        }
    }

    /// <summary>
    /// Eliminates the 1-frame white Win32 HWND flash on initial window open by keeping the HWND
    /// DWM-cloaked during Activate() until XAML + SystemBackdrop have rendered their first real frame,
    /// backed by a 120ms fail-safe timer so no window can ever remain hidden.
    /// </summary>
    public static void ActivateSmoothly(Window window)
    {
        SetWindowCloaked(window, true);

        var uncloaked = false;
        var renderTicksAfterLoaded = 0;
        var root = window.Content as FrameworkElement;

        var failsafeTimer = window.DispatcherQueue.CreateTimer();
        failsafeTimer.Interval = TimeSpan.FromMilliseconds(120);
        failsafeTimer.IsRepeating = false;

        EventHandler<object>? onRendering = null;
        global::Windows.Foundation.TypedEventHandler<object, WindowEventArgs>? onClosed = null;

        lock (ActiveUncloakGuards)
        {
            ActiveUncloakGuards.Add(failsafeTimer);
        }

        void CleanupAndUncloak(bool shouldUncloak)
        {
            if (uncloaked) return;
            uncloaked = true;

            lock (ActiveUncloakGuards)
            {
                ActiveUncloakGuards.Remove(failsafeTimer);
            }

            try { failsafeTimer.Stop(); } catch { }
            if (onRendering != null)
            {
                try { CompositionTarget.Rendering -= onRendering; } catch { }
            }
            if (onClosed != null)
            {
                try { window.Closed -= onClosed; } catch { }
            }

            if (shouldUncloak)
            {
                MarkWindowUncloaked(window);
                SetWindowCloaked(window, false);
            }
        }

        onRendering = (_, _) =>
        {
            if (uncloaked) return;
            if (root == null || root.IsLoaded)
            {
                renderTicksAfterLoaded++;
                if (renderTicksAfterLoaded >= 2)
                {
                    CleanupAndUncloak(shouldUncloak: true);
                }
            }
        };

        onClosed = (_, _) => CleanupAndUncloak(shouldUncloak: false);
        failsafeTimer.Tick += (_, _) => CleanupAndUncloak(shouldUncloak: true);

        window.Closed += onClosed;
        CompositionTarget.Rendering += onRendering;
        failsafeTimer.Start();

        window.Activate();
    }

    public static bool IsWindowInSizeMove(Window window)
    {
        try
        {
            var hwnd = GetHwnd(window);
            return hwnd != 0 && ThemeBgSubclasses.TryGetValue(hwnd, out var state) && state.IsInSizeMove;
        }
        catch
        {
            return false;
        }
    }

    public static void RegisterSizeMoveCallbacks(Window window, Action? onEnter, Action? onExit)
    {
        try
        {
            var hwnd = GetHwnd(window);
            if (hwnd == 0) return;

            if (!ThemeBgSubclasses.TryGetValue(hwnd, out var state))
            {
                InstallOrUpdateThemeBackgroundSubclass(hwnd, isDark: true);
                if (!ThemeBgSubclasses.TryGetValue(hwnd, out state))
                    return;
            }

            lock (state.SizeMoveGate)
            {
                state.SizeMoveCallbacks.Add((onEnter, onExit));
            }
        }
        catch
        {
            // Ignore on closing windows.
        }
    }

    public static void MarkWindowUncloaked(Window window)
    {
        try
        {
            var hwnd = GetHwnd(window);
            if (hwnd != 0 && ThemeBgSubclasses.TryGetValue(hwnd, out var state))
            {
                state.HasUncloaked = true;
            }
        }
        catch
        {
            // Ignore on closing windows.
        }
    }

    private static void InstallOrUpdateThemeBackgroundSubclass(nint hwnd, bool isDark)
    {
        if (ThemeBgSubclasses.TryGetValue(hwnd, out var existing))
        {
            existing.IsDark = isDark;
            return;
        }

        var state = new ThemeBgSubclassState { IsDark = isDark };
        state.Proc = (hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData) =>
        {
            // Ultra-fast path for high-frequency drag/move/hover messages (WM_MOVING, WM_MOVE,
            // WM_MOUSEMOVE, WM_NCHITTEST, WM_WINDOWPOSCHANGED) — zero try/catch or allocation overhead.
            if (uMsg != WM_ERASEBKGND &&
                uMsg != WM_ENTERSIZEMOVE &&
                uMsg != WM_EXITSIZEMOVE &&
                uMsg != WM_NCDESTROY)
            {
                return DefSubclassProc(hWnd, uMsg, wParam, lParam);
            }

            try
            {
                if (uMsg == WM_ERASEBKGND && wParam != 0)
                {
                    // Before the window has finished its first composed frame, fill with the theme
                    // frame color so initial activation never flashes white. Once uncloaked, simply
                    // suppress Win32's default white erase (return 1 without FillRect) so DWM Mica/
                    // Acrylic composites cleanly during interactive window resize with zero opaque lag slab.
                    if (!state.HasUncloaked && GetClientRect(hWnd, out var rc))
                    {
                        var brush = state.IsDark ? DarkFrameBrush : LightFrameBrush;
                        _ = FillRect(unchecked((nint)wParam), ref rc, brush);
                    }
                    return 1;
                }
                else if (uMsg == WM_ENTERSIZEMOVE)
                {
                    state.IsInSizeMove = true;
                    List<(Action? OnEnter, Action? OnExit)> snapshot;
                    lock (state.SizeMoveGate)
                        snapshot = new List<(Action?, Action?)>(state.SizeMoveCallbacks);
                    foreach (var cb in snapshot)
                    {
                        try { cb.OnEnter?.Invoke(); } catch { }
                    }
                }
                else if (uMsg == WM_EXITSIZEMOVE)
                {
                    state.IsInSizeMove = false;
                    List<(Action? OnEnter, Action? OnExit)> snapshot;
                    lock (state.SizeMoveGate)
                        snapshot = new List<(Action?, Action?)>(state.SizeMoveCallbacks);
                    foreach (var cb in snapshot)
                    {
                        try { cb.OnExit?.Invoke(); } catch { }
                    }
                }
                else if (uMsg == WM_NCDESTROY)
                {
                    ThemeBgSubclasses.TryRemove(hWnd, out _);
                    _ = RemoveWindowSubclass(hWnd, state.Proc, ThemeBgSubclassId);
                }
            }
            catch
            {
                // Never allow managed exceptions to cross the native Win32 subclass boundary.
            }

            return DefSubclassProc(hWnd, uMsg, wParam, lParam);
        };

        if (ThemeBgSubclasses.TryAdd(hwnd, state))
        {
            if (!SetWindowSubclass(hwnd, state.Proc, ThemeBgSubclassId, 0))
            {
                ThemeBgSubclasses.TryRemove(hwnd, out _);
            }
        }
        else if (ThemeBgSubclasses.TryGetValue(hwnd, out var raced))
        {
            raced.IsDark = isDark;
        }
    }

    public static bool IsCurrentProcessForeground()
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg == 0) return false;
            _ = GetWindowThreadProcessId(fg, out var fgPid);
            return fgPid == (uint)Environment.ProcessId;
        }
        catch
        {
            return true;
        }
    }

    public static void FlashTaskbarIfBackground(Window window)
    {
        var hwnd = GetHwnd(window);
        if (hwnd == 0 || GetForegroundWindow() == hwnd)
            return;

        var info = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = hwnd,
            dwFlags = FLASHW_ALL | FLASHW_TIMERNOFG,
            uCount = 5,
            dwTimeout = 0
        };
        FlashWindowEx(ref info);
    }

    public static void BringToFront(nint hwnd)
    {
        if (hwnd == 0) return;
        if (IsIconic(hwnd))
            ShowWindow(hwnd, SW_RESTORE);
        SetForegroundWindow(hwnd);
    }

    public static string GetWindowTitle(nint hwnd)
    {
        if (hwnd == 0) return string.Empty;
        var sb = new StringBuilder(512);
        _ = GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }
}
