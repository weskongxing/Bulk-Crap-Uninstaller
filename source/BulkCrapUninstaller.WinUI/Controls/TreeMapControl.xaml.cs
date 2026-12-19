using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace BulkCrapUninstaller.WinUI.Controls;

public sealed record TreeMapVisualTile(
    object Tag,
    string Label,
    string Subtitle,
    double X,
    double Y,
    double Width,
    double Height,
    Color FillColor,
    bool IsSelected);

public sealed class TreeMapTileInteractionEventArgs : EventArgs
{
    public object Tag { get; }
    public bool IsMultiSelect { get; }
    public Point Position { get; }

    public TreeMapTileInteractionEventArgs(object tag, bool isMultiSelect, Point position)
    {
        Tag = tag;
        IsMultiSelect = isMultiSelect;
        Position = position;
    }
}

/// <summary>
/// Fluent interactive TreeMap renderer with 4px rounded tiles, hover highlight border,
/// floating Fluent tooltip, click/Ctrl-click selection sync, and right-click context menu forwarding.
/// </summary>
public sealed partial class TreeMapControl : UserControl
{
    private const int MaxRenderedTiles = 120;
    private const double MinTileEdgePx = 6.0;

    private static readonly Dictionary<Color, SolidColorBrush> BrushCache = new();
    private static readonly SolidColorBrush BlackBrush = new(Colors.Black);
    private static readonly SolidColorBrush WhiteBrush = new(Colors.White);

    private readonly List<TileSlot> _slots = new();
    private TileSlot? _hoveredSlot;
    private Func<double, double, IReadOnlyList<TreeMapVisualTile>>? _layoutProvider;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _resizeDebounceTimer;
    private double _lastRenderedWidth;
    private double _lastRenderedHeight;

    public event EventHandler<TreeMapTileInteractionEventArgs>? TileClicked;
    public event EventHandler<TreeMapTileInteractionEventArgs>? TileRightClicked;
    public event EventHandler<TreeMapVisualTile?>? TileHovered;

    public TreeMapControl()
    {
        InitializeComponent();
        TilesCanvas.CacheMode = new BitmapCache();
        _resizeDebounceTimer = DispatcherQueue.CreateTimer();
        _resizeDebounceTimer.Interval = TimeSpan.FromMilliseconds(150);
        _resizeDebounceTimer.IsRepeating = false;
        _resizeDebounceTimer.Tick += (_, _) => RefreshLayout();
    }

    public void SetLayoutProvider(Func<double, double, IReadOnlyList<TreeMapVisualTile>> layoutProvider)
    {
        _layoutProvider = layoutProvider;
        RefreshLayout();
    }

    public void RefreshLayout()
    {
        TilesCanvas.Children.Clear();
        _slots.Clear();
        _hoveredSlot = null;
        HoverTipBorder.Visibility = Visibility.Collapsed;

        var width = RootGrid.ActualWidth;
        var height = RootGrid.ActualHeight;
        if (_layoutProvider == null || width < 16 || height < 16)
        {
            EmptyStateText.Visibility = Visibility.Collapsed;
            return;
        }

        _lastRenderedWidth = width;
        _lastRenderedHeight = height;

        var tiles = _layoutProvider(width, height);
        EmptyStateText.Visibility = tiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var accentBrush = GetAccentBrush();
        var borderDefaultBrush = GetTileStrokeBrush();

        var rendered = 0;
        foreach (var tile in tiles)
        {
            if (rendered >= MaxRenderedTiles)
                break;

            if (tile.Width < MinTileEdgePx || tile.Height < MinTileEdgePx)
                continue;

            var pad = tile.Width > 10 && tile.Height > 10 ? 1.5 : 0.5;
            var w = Math.Max(4, tile.Width - pad * 2);
            var h = Math.Max(4, tile.Height - pad * 2);

            var border = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(Math.Min(4, Math.Min(w, h) / 3)),
                Background = GetCachedBrush(tile.FillColor),
                BorderBrush = tile.IsSelected ? accentBrush : borderDefaultBrush,
                BorderThickness = tile.IsSelected ? new Thickness(2) : new Thickness(1),
                Padding = new Thickness(4, 2, 4, 2)
            };

            if (w >= 48 && h >= 22)
            {
                var fgBrush = GetContrastingForegroundBrush(tile.FillColor);
                var tb = new TextBlock
                {
                    Text = tile.Label,
                    FontSize = h >= 44 ? 12 : 10,
                    FontWeight = tile.IsSelected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                    Foreground = fgBrush,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextWrapping = h >= 42 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    VerticalAlignment = VerticalAlignment.Top
                };
                border.Child = tb;
            }

            Canvas.SetLeft(border, tile.X + pad);
            Canvas.SetTop(border, tile.Y + pad);
            TilesCanvas.Children.Add(border);

            _slots.Add(new TileSlot(tile, border, new Rect(tile.X, tile.Y, tile.Width, tile.Height)));
            rendered++;
        }
    }

    private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _lastRenderedWidth) < 4 &&
            Math.Abs(e.NewSize.Height - _lastRenderedHeight) < 4)
        {
            return;
        }

        // Debounce relayout during interactive window resize to prevent frame drops.
        _resizeDebounceTimer.Stop();
        _resizeDebounceTimer.Start();
    }

    private void RootGrid_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(RootGrid).Position;
        var hit = FindSlot(pt);

        if (!ReferenceEquals(hit, _hoveredSlot))
        {
            ClearHoverVisual();
            _hoveredSlot = hit;

            if (hit != null)
            {
                hit.Border.BorderBrush = GetAccentBrush();
                hit.Border.BorderThickness = new Thickness(2);
                HoverTitleText.Text = hit.Tile.Label;
                HoverSubtitleText.Text = hit.Tile.Subtitle;
                HoverTipBorder.Visibility = Visibility.Visible;
                TileHovered?.Invoke(this, hit.Tile);
            }
            else
            {
                HoverTipBorder.Visibility = Visibility.Collapsed;
                TileHovered?.Invoke(this, null);
            }
        }

        if (_hoveredSlot != null)
        {
            PositionTooltip(pt);
        }
    }

    private void RootGrid_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        ClearHoverVisual();
        _hoveredSlot = null;
        HoverTipBorder.Visibility = Visibility.Collapsed;
        TileHovered?.Invoke(this, null);
    }

    private void RootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(RootGrid);
        if (!point.Properties.IsLeftButtonPressed)
            return;

        var hit = FindSlot(point.Position);
        if (hit == null) return;

        var ctrlDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down);
        TileClicked?.Invoke(this, new TreeMapTileInteractionEventArgs(hit.Tile.Tag, ctrlDown, point.Position));
    }

    private void RootGrid_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        var pos = e.GetPosition(RootGrid);
        var hit = FindSlot(pos);
        if (hit == null) return;

        var ctrlDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down);
        TileRightClicked?.Invoke(this, new TreeMapTileInteractionEventArgs(hit.Tile.Tag, ctrlDown, pos));
        e.Handled = true;
    }

    private void ClearHoverVisual()
    {
        if (_hoveredSlot == null) return;
        _hoveredSlot.Border.BorderBrush = _hoveredSlot.Tile.IsSelected
            ? GetAccentBrush()
            : GetTileStrokeBrush();
        _hoveredSlot.Border.BorderThickness = _hoveredSlot.Tile.IsSelected
            ? new Thickness(2)
            : new Thickness(1);
    }

    private void PositionTooltip(Point pt)
    {
        var maxW = RootGrid.ActualWidth;
        var maxH = RootGrid.ActualHeight;
        var tipW = HoverTipBorder.ActualWidth > 0 ? HoverTipBorder.ActualWidth : 200;
        var tipH = HoverTipBorder.ActualHeight > 0 ? HoverTipBorder.ActualHeight : 48;

        var left = pt.X + 14;
        if (left + tipW > maxW - 8)
            left = Math.Max(8, pt.X - tipW - 14);

        var top = pt.Y + 14;
        if (top + tipH > maxH - 8)
            top = Math.Max(8, pt.Y - tipH - 14);

        HoverTipBorder.Margin = new Thickness(left, top, 0, 0);
    }

    private TileSlot? FindSlot(Point pt)
    {
        for (var i = _slots.Count - 1; i >= 0; i--)
        {
            if (_slots[i].Bounds.Contains(pt))
                return _slots[i];
        }

        return null;
    }

    private Brush GetAccentBrush()
    {
        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("AccentFillColorDefaultBrush", out var brush) && brush is Brush b)
            return b;
        return new SolidColorBrush(Colors.DodgerBlue);
    }

    private Brush GetTileStrokeBrush()
    {
        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("CardStrokeColorDefaultBrush", out var brush) && brush is Brush b)
            return b;
        return new SolidColorBrush(Color.FromArgb(80, 128, 128, 128));
    }

    private static SolidColorBrush GetCachedBrush(Color c)
    {
        if (!BrushCache.TryGetValue(c, out var brush))
        {
            brush = new SolidColorBrush(c);
            BrushCache[c] = brush;
        }
        return brush;
    }

    private static SolidColorBrush GetContrastingForegroundBrush(Color bg)
    {
        var luminance = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255.0;
        return luminance > 0.56 ? BlackBrush : WhiteBrush;
    }

    private sealed record TileSlot(TreeMapVisualTile Tile, Border Border, Rect Bounds);
}
