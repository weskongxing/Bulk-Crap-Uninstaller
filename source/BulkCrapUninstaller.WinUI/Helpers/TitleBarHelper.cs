using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Helpers;

/// <summary>
/// Configures Windows 11 Fluent custom title bars across MainWindow and secondary windows:
/// - Matches AppWindow.TitleBar.PreferredHeightOption (Tall=48px or Standard=32px) so system caption buttons align pixel-perfectly.
/// - Dynamically sizes RightInset / LeftInset padding columns for all DPI scale factors.
/// - Calls SetTitleBar on the full title bar Grid AND sets InputNonClientPointerSource Passthrough rects
///   ONLY for interactive child controls using a debounced timer (zero LayoutUpdated thrashing, zero overhead during window drag).
/// </summary>
internal static class TitleBarHelper
{
    public static void Configure(
        Window window,
        FrameworkElement titleBarContainer,
        ColumnDefinition? rightInsetColumn = null,
        ColumnDefinition? leftInsetColumn = null,
        bool tall = false,
        params FrameworkElement[] interactiveControls)
    {
        window.ExtendsContentIntoTitleBar = true;

        var appWindow = Win32Interop.GetAppWindow(window);
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
            appWindow.TitleBar.PreferredHeightOption = tall
                ? TitleBarHeightOption.Tall
                : TitleBarHeightOption.Standard;
        }

        if (titleBarContainer is Panel panel && panel.Background == null)
        {
            panel.Background = new SolidColorBrush(Colors.Transparent);
        }

        window.SetTitleBar(titleBarContainer);

        var lastRightDip = -1.0;
        var lastLeftDip = -1.0;
        RectInt32[]? lastRects = null;
        var isClosed = false;

        var debounceTimer = window.DispatcherQueue.CreateTimer();
        debounceTimer.Interval = TimeSpan.FromMilliseconds(220);
        debounceTimer.IsRepeating = false;

        void UpdateRegionsCore()
        {
            if (isClosed) return;
            try
            {
                if (titleBarContainer.XamlRoot == null)
                    return;

                var scale = titleBarContainer.XamlRoot.RasterizationScale;
                if (scale <= 0) scale = 1.0;

                var insetChanged = false;
                if (AppWindowTitleBar.IsCustomizationSupported())
                {
                    if (rightInsetColumn != null)
                    {
                        var rightDip = Math.Ceiling(appWindow.TitleBar.RightInset / scale);
                        if (rightDip > 0 && Math.Abs(rightDip - lastRightDip) >= 1.0)
                        {
                            lastRightDip = rightDip;
                            rightInsetColumn.Width = new GridLength(rightDip);
                            insetChanged = true;
                        }
                    }

                    if (leftInsetColumn != null)
                    {
                        var leftDip = Math.Max(0, Math.Ceiling(appWindow.TitleBar.LeftInset / scale));
                        if (Math.Abs(leftDip - lastLeftDip) >= 1.0)
                        {
                            lastLeftDip = leftDip;
                            leftInsetColumn.Width = new GridLength(leftDip);
                            insetChanged = true;
                        }
                    }
                }

                // If inset columns just changed width, child controls (ThemeToggleButton, SettingsButton,
                // GlobalSearchBox) will shift X on the next layout pass — schedule a follow-up rect update
                // so passthrough regions never stay stuck at pre-shift coordinates!
                if (insetChanged)
                {
                    ScheduleUpdate();
                }

                var nonClient = InputNonClientPointerSource.GetForWindowId(appWindow.Id);
                if (interactiveControls == null || interactiveControls.Length == 0)
                {
                    if (lastRects == null || lastRects.Length > 0)
                    {
                        lastRects = Array.Empty<RectInt32>();
                        nonClient.ClearRegionRects(NonClientRegionKind.Passthrough);
                    }
                    return;
                }

                var rects = new List<RectInt32>(interactiveControls.Length);
                foreach (var element in interactiveControls)
                {
                    if (element == null ||
                        element.Visibility != Visibility.Visible ||
                        element.ActualWidth <= 0 ||
                        element.ActualHeight <= 0)
                    {
                        continue;
                    }

                    var transform = element.TransformToVisual(null);
                    var bounds = transform.TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
                    rects.Add(new RectInt32(
                        (int)Math.Floor(bounds.X * scale),
                        (int)Math.Floor(bounds.Y * scale),
                        (int)Math.Ceiling(bounds.Width * scale),
                        (int)Math.Ceiling(bounds.Height * scale)));
                }

                var nextArr = rects.ToArray();
                if (AreRectsEqual(lastRects, nextArr))
                    return;

                lastRects = nextArr;
                if (nextArr.Length > 0)
                    nonClient.SetRegionRects(NonClientRegionKind.Passthrough, nextArr);
                else
                    nonClient.ClearRegionRects(NonClientRegionKind.Passthrough);
            }
            catch
            {
                // Window may be tearing down or not yet in visual tree.
            }
        }

        void ScheduleUpdate()
        {
            if (isClosed) return;
            // Never run TransformToVisual / InputNonClientPointerSource COM updates mid-drag!
            if (Win32Interop.IsWindowInSizeMove(window))
            {
                debounceTimer.Stop();
                return;
            }
            debounceTimer.Stop();
            debounceTimer.Start();
        }

        Win32Interop.RegisterSizeMoveCallbacks(
            window,
            onEnter: () => debounceTimer.Stop(),
            onExit: () => window.DispatcherQueue.TryEnqueue(UpdateRegionsCore));

        debounceTimer.Tick += (_, _) => UpdateRegionsCore();
        titleBarContainer.Loaded += (_, _) =>
        {
            UpdateRegionsCore();
            // Run one follow-up pass after initial layout settles (e.g. badge visibility / DPI inset adjustments)
            ScheduleUpdate();
        };
        titleBarContainer.SizeChanged += (_, _) => ScheduleUpdate();

        foreach (var ctrl in interactiveControls)
        {
            if (ctrl != null)
            {
                ctrl.SizeChanged += (_, _) => ScheduleUpdate();
            }
        }

        // Never subscribe to appWindow.Changed (fires managed WinRT callbacks on every pixel of
        // DidPositionChange window drag!); titleBarContainer.SizeChanged + WM_EXITSIZEMOVE cover
        // every size, maximize, and restore transition with zero drag-time overhead.
        window.Closed += (_, _) =>
        {
            isClosed = true;
            debounceTimer.Stop();
        };
    }

    private static bool AreRectsEqual(RectInt32[]? a, RectInt32[] b)
    {
        if (a == null || a.Length != b.Length)
            return false;

        for (var i = 0; i < a.Length; i++)
        {
            if (a[i].X != b[i].X || a[i].Y != b[i].Y || a[i].Width != b[i].Width || a[i].Height != b[i].Height)
                return false;
        }

        return true;
    }
}
