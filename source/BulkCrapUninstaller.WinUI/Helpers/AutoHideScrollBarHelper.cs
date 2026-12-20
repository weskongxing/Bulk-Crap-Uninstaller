using System.Runtime.CompilerServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace BulkCrapUninstaller.WinUI.Helpers;

/// <summary>
/// Hides all vertical and horizontal ScrollBars at rest (Opacity = 0, overriding Windows'
/// "Always show scrollbars" setting) and smoothly fades them in (Opacity = 1) only while
/// actively scrolling or hovering a scrollbar thumb, fading back out after ~1.0s of inactivity.
/// </summary>
internal static class AutoHideScrollBarHelper
{
    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan InactivityHideDelay = TimeSpan.FromMilliseconds(1000);
    private static readonly ConditionalWeakTable<ScrollViewer, AutoHideState> AttachedScrollViewers = new();
    private static readonly ConditionalWeakTable<ScrollBar, object> WiredScrollBars = new();

    private sealed class AutoHideState
    {
        public readonly List<ScrollBar> Bars = new();
        public DispatcherQueueTimer? HideTimer;
        public bool IsPointerOverBar;
        public double LastVerticalOffset;
        public double LastHorizontalOffset;
        public bool BarsDiscovered;
    }

    public static void AttachToTree(DependencyObject? root)
    {
        if (root == null) return;
        AttachRecursive(root, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    public static void AttachScrollViewer(ScrollViewer? sv)
    {
        if (sv == null) return;

        // Never force scrollbars permanently visible.
        if (sv.VerticalScrollBarVisibility == ScrollBarVisibility.Visible)
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        if (sv.HorizontalScrollBarVisibility == ScrollBarVisibility.Visible)
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;

        if (AttachedScrollViewers.TryGetValue(sv, out var existing))
        {
            if (!existing.BarsDiscovered)
                TryDiscoverAndHideBars(sv, existing);
            return;
        }

        var state = new AutoHideState
        {
            LastVerticalOffset = sv.VerticalOffset,
            LastHorizontalOffset = sv.HorizontalOffset
        };
        AttachedScrollViewers.Add(sv, state);

        var dq = sv.DispatcherQueue;
        if (dq != null)
        {
            var timer = dq.CreateTimer();
            timer.Interval = InactivityHideDelay;
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                if (!state.IsPointerOverBar)
                {
                    SetBarsOpacity(state, 0.0);
                }
            };
            state.HideTimer = timer;
        }

        sv.Loaded += (_, _) =>
        {
            TryDiscoverAndHideBars(sv, state);
            sv.DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Low, () => TryDiscoverAndHideBars(sv, state));
        };

        sv.ViewChanging += (_, args) =>
        {
            if (Math.Abs(args.NextView.VerticalOffset - sv.VerticalOffset) > 0.5 ||
                Math.Abs(args.NextView.HorizontalOffset - sv.HorizontalOffset) > 0.5)
            {
                ShowBarsTemporarily(sv, state);
            }
        };

        sv.ViewChanged += (_, _) =>
        {
            if (Math.Abs(sv.VerticalOffset - state.LastVerticalOffset) > 0.5 ||
                Math.Abs(sv.HorizontalOffset - state.LastHorizontalOffset) > 0.5)
            {
                state.LastVerticalOffset = sv.VerticalOffset;
                state.LastHorizontalOffset = sv.HorizontalOffset;
                ShowBarsTemporarily(sv, state);
            }
        };

        sv.AddHandler(
            UIElement.PointerWheelChangedEvent,
            new PointerEventHandler((_, _) => ShowBarsTemporarily(sv, state)),
            handledEventsToo: true);

        sv.Unloaded += (_, _) =>
        {
            try { state.HideTimer?.Stop(); } catch { }
        };

        if (sv.IsLoaded)
        {
            TryDiscoverAndHideBars(sv, state);
        }
    }

    private static void TryDiscoverAndHideBars(ScrollViewer sv, AutoHideState state)
    {
        try
        {
            var found = new List<ScrollBar>();
            CollectOwnedScrollBars(sv, sv, found);
            if (found.Count == 0)
                return;

            foreach (var bar in found)
            {
                if (!state.Bars.Contains(bar))
                    state.Bars.Add(bar);

                if (!WiredScrollBars.TryGetValue(bar, out _))
                {
                    WiredScrollBars.Add(bar, new object());
                    bar.OpacityTransition = new ScalarTransition { Duration = FadeDuration };
                    bar.Opacity = 0.0;

                    bar.PointerEntered += (_, _) =>
                    {
                        state.IsPointerOverBar = true;
                        state.HideTimer?.Stop();
                        SetBarsOpacity(state, 1.0);
                    };
                    bar.PointerMoved += (_, _) =>
                    {
                        if (!state.IsPointerOverBar)
                        {
                            state.IsPointerOverBar = true;
                            state.HideTimer?.Stop();
                            SetBarsOpacity(state, 1.0);
                        }
                    };
                    bar.PointerExited += (_, _) =>
                    {
                        state.IsPointerOverBar = false;
                        RestartHideTimer(state);
                    };
                    bar.PointerCaptureLost += (_, _) =>
                    {
                        state.IsPointerOverBar = false;
                        RestartHideTimer(state);
                    };
                }
            }

            state.BarsDiscovered = true;
        }
        catch
        {
            // Ignore transient visual-tree errors during teardown.
        }
    }

    private static void ShowBarsTemporarily(ScrollViewer sv, AutoHideState state)
    {
        if (!state.BarsDiscovered || state.Bars.Count == 0)
            TryDiscoverAndHideBars(sv, state);

        SetBarsOpacity(state, 1.0);
        RestartHideTimer(state);
    }

    private static void RestartHideTimer(AutoHideState state)
    {
        if (state.HideTimer == null) return;
        state.HideTimer.Stop();
        state.HideTimer.Start();
    }

    private static void SetBarsOpacity(AutoHideState state, double opacity)
    {
        foreach (var bar in state.Bars)
        {
            try
            {
                if (Math.Abs(bar.Opacity - opacity) > 0.01)
                    bar.Opacity = opacity;
            }
            catch
            {
                // Ignore if bar has unloaded.
            }
        }
    }

    private static void CollectOwnedScrollBars(DependencyObject current, ScrollViewer owner, List<ScrollBar> results)
    {
        var count = VisualTreeHelper.GetChildrenCount(current);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(current, i);
            if (child == null) continue;

            if (child is ScrollBar sb)
            {
                results.Add(sb);
                continue;
            }

            // Do not descend into a nested ScrollViewer — it owns its own scrollbars.
            if (child is ScrollViewer && !ReferenceEquals(child, owner))
                continue;

            CollectOwnedScrollBars(child, owner, results);
        }
    }

    private static void AttachRecursive(DependencyObject obj, HashSet<object> visited)
    {
        if (!visited.Add(obj))
            return;

        if (obj is ScrollViewer sv)
        {
            AttachScrollViewer(sv);
        }

        // Walk logical children first (catches unloaded panels/borders/content)
        switch (obj)
        {
            case Panel panel:
                foreach (var child in panel.Children)
                    AttachRecursive(child, visited);
                break;
            case Border border when border.Child != null:
                AttachRecursive(border.Child, visited);
                break;
            case NavigationView nav when nav.Content is DependencyObject navContent:
                AttachRecursive(navContent, visited);
                break;
            case ContentControl cc when cc.Content is DependencyObject ccContent:
                AttachRecursive(ccContent, visited);
                break;
            case ContentPresenter cp when cp.Content is DependencyObject cpContent:
                AttachRecursive(cpContent, visited);
                break;
            case UserControl uc when uc.Content is DependencyObject ucContent:
                AttachRecursive(ucContent, visited);
                break;
        }

        // Walk realized visual tree (catches internal ScrollViewers of ListView, TableView, TextBox, etc.)
        if (obj is UIElement)
        {
            try
            {
                var count = VisualTreeHelper.GetChildrenCount(obj);
                for (var i = 0; i < count; i++)
                {
                    var child = VisualTreeHelper.GetChild(obj, i);
                    if (child != null)
                        AttachRecursive(child, visited);
                }
            }
            catch
            {
                // Ignore unrealized visual children.
            }
        }
    }
}
