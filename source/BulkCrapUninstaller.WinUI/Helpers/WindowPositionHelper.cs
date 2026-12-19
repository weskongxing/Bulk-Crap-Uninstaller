using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Helpers;

/// <summary>
/// Centers secondary WinUI 3 windows relative to MainWindow (or the primary display work area
/// when launched standalone), clamping safely inside the target monitor's WorkArea.
/// </summary>
internal static class WindowPositionHelper
{
    public static void CenterOverParent(Window child, Window? parent)
    {
        try
        {
            var childAppWindow = Win32Interop.GetAppWindow(child);
            var childSize = childAppWindow.Size;
            if (childSize.Width <= 0 || childSize.Height <= 0)
                return;

            DisplayArea displayArea;
            int targetX;
            int targetY;

            if (parent != null && !ReferenceEquals(child, parent))
            {
                var parentAppWindow = Win32Interop.GetAppWindow(parent);
                var parentPos = parentAppWindow.Position;
                var parentSize = parentAppWindow.Size;
                displayArea = DisplayArea.GetFromWindowId(parentAppWindow.Id, DisplayAreaFallback.Primary);

                targetX = parentPos.X + (parentSize.Width - childSize.Width) / 2;
                targetY = parentPos.Y + (parentSize.Height - childSize.Height) / 2;
            }
            else
            {
                displayArea = DisplayArea.GetFromWindowId(childAppWindow.Id, DisplayAreaFallback.Primary);
                var work = displayArea.WorkArea;
                targetX = work.X + (work.Width - childSize.Width) / 2;
                targetY = work.Y + (work.Height - childSize.Height) / 2;
            }

            var bounds = displayArea.WorkArea;
            var clampedX = Math.Clamp(targetX, bounds.X, Math.Max(bounds.X, bounds.X + bounds.Width - childSize.Width));
            var clampedY = Math.Clamp(targetY, bounds.Y, Math.Max(bounds.Y, bounds.Y + bounds.Height - childSize.Height));
            childAppWindow.Move(new PointInt32(clampedX, clampedY));
        }
        catch
        {
            // Ignore positioning errors on exotic multi-monitor / headless configurations.
        }
    }
}
