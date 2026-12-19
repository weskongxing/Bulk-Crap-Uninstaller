using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Xaml;

namespace BulkCrapUninstaller.WinUI.Helpers;

/// <summary>
/// Enables elevated (Administrator) WinUI 3 windows to receive drag-and-drop files/folders
/// from standard-privilege Explorer windows by relaxing UIPI filters for WM_DROPFILES
/// and subclassing the window handle.
/// </summary>
public sealed class WindowDragDropHelper : IDisposable
{
    private const nuint SubclassId = 0xBC01;
    private readonly nint _hwnd;
    private readonly Action<IReadOnlyList<string>> _onFilesDropped;
    private readonly Win32Interop.SUBCLASSPROC _subclassProc;
    private bool _disposed;

    public WindowDragDropHelper(Window window, Action<IReadOnlyList<string>> onFilesDropped)
    {
        _hwnd = Win32Interop.GetHwnd(window);
        _onFilesDropped = onFilesDropped;
        _subclassProc = SubclassWndProc;

        var filter = new Win32Interop.CHANGEFILTERSTRUCT
        {
            cbSize = (uint)Marshal.SizeOf<Win32Interop.CHANGEFILTERSTRUCT>()
        };

        Win32Interop.ChangeWindowMessageFilterEx(_hwnd, Win32Interop.WM_DROPFILES, Win32Interop.MSGFLT_ALLOW, ref filter);
        Win32Interop.ChangeWindowMessageFilterEx(_hwnd, Win32Interop.WM_COPYDATA, Win32Interop.MSGFLT_ALLOW, ref filter);
        Win32Interop.ChangeWindowMessageFilterEx(_hwnd, Win32Interop.WM_COPYGLOBALDATA, Win32Interop.MSGFLT_ALLOW, ref filter);

        Win32Interop.DragAcceptFiles(_hwnd, true);
        Win32Interop.SetWindowSubclass(_hwnd, _subclassProc, SubclassId, 0);
    }

    private nint SubclassWndProc(nint hWnd, uint uMsg, nuint wParam, nint lParam, nuint uIdSubclass, nuint dwRefData)
    {
        if (uMsg == Win32Interop.WM_DROPFILES)
        {
            var hDrop = (nint)wParam;
            try
            {
                var count = Win32Interop.DragQueryFile(hDrop, 0xFFFFFFFF, null, 0);
                var paths = new List<string>((int)count);
                for (uint i = 0; i < count; i++)
                {
                    var len = Win32Interop.DragQueryFile(hDrop, i, null, 0);
                    var sb = new StringBuilder((int)len + 2);
                    Win32Interop.DragQueryFile(hDrop, i, sb, (uint)sb.Capacity);
                    var path = sb.ToString();
                    if (!string.IsNullOrWhiteSpace(path))
                        paths.Add(path);
                }

                if (paths.Count > 0)
                {
                    _onFilesDropped(paths);
                }
            }
            finally
            {
                Win32Interop.DragFinish(hDrop);
            }

            return 0;
        }

        return Win32Interop.DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            Win32Interop.DragAcceptFiles(_hwnd, false);
            Win32Interop.RemoveWindowSubclass(_hwnd, _subclassProc, SubclassId);
        }
        catch
        {
            // Window already destroyed.
        }
    }
}
