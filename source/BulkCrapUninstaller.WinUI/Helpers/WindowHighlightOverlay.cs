using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;

namespace BulkCrapUninstaller.WinUI.Helpers;

/// <summary>
/// Translucent click-through topmost Fluent highlight frame displayed over hovered external windows
/// during crosshair targeting (replaces legacy WinForms ControlPaint.DrawReversibleFrame).
/// </summary>
internal sealed class WindowHighlightOverlay : IDisposable
{
    private readonly Window _overlayWindow;
    private readonly AppWindow _appWindow;
    private readonly nint _hwnd;
    private bool _disposed;

    public WindowHighlightOverlay()
    {
        _overlayWindow = new Window
        {
            Title = string.Empty,
            Content = new Border
            {
                BorderThickness = new Thickness(4),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 0, 120, 212)),
                Background = new SolidColorBrush(Color.FromArgb(60, 0, 120, 212)),
                CornerRadius = new CornerRadius(6)
            }
        };

        _hwnd = Win32Interop.GetHwnd(_overlayWindow);
        _appWindow = Win32Interop.GetAppWindow(_overlayWindow);

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
        }

        _appWindow.IsShownInSwitchers = false;

        var exStyle = Win32Interop.GetWindowLongPtr(_hwnd, Win32Interop.GWL_EXSTYLE);
        var newExStyle = new nint(exStyle.ToInt64()
            | Win32Interop.WS_EX_LAYERED
            | Win32Interop.WS_EX_TRANSPARENT
            | Win32Interop.WS_EX_TOOLWINDOW
            | Win32Interop.WS_EX_NOACTIVATE
            | Win32Interop.WS_EX_TOPMOST);
        Win32Interop.SetWindowLongPtr(_hwnd, Win32Interop.GWL_EXSTYLE, newExStyle);
        Win32Interop.SetLayeredWindowAttributes(_hwnd, 0, 145, Win32Interop.LWA_ALPHA);
    }

    public nint Handle => _hwnd;

    public void HighlightRect(Win32Interop.RECT rect)
    {
        if (_disposed) return;
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            Hide();
            return;
        }

        _appWindow.MoveAndResize(new RectInt32(rect.Left, rect.Top, rect.Width, rect.Height));
        Win32Interop.SetWindowPos(
            _hwnd,
            Win32Interop.HWND_TOPMOST,
            rect.Left,
            rect.Top,
            rect.Width,
            rect.Height,
            Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_SHOWWINDOW);
    }

    public void Hide()
    {
        if (_disposed) return;
        _appWindow.Hide();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _overlayWindow.Close();
        }
        catch
        {
            // Ignore shutdown errors.
        }
    }
}
