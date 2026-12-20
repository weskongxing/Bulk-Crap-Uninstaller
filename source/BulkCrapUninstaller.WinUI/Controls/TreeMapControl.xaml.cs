using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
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
    private readonly List<Border> _borderPool = new();
    private readonly List<TextBlock> _textPool = new();
    private TileSlot? _hoveredSlot;
    private Func<double, double, IReadOnlyList<TreeMapVisualTile>>? _layoutProvider;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _resizeDebounceTimer;
    private readonly RectangleGeometry _rootClipGeometry = new();
    private Microsoft.UI.Composition.Visual? _tilesVisual;
    private double _lastRenderedWidth;
    private double _lastRenderedHeight;
    private bool _isInteractiveResizing;
    private bool _needsRefreshAfterResize;

    public event EventHandler<TreeMapTileInteractionEventArgs>? TileClicked;
    public event EventHandler<TreeMapTileInteractionEventArgs>? TileRightClicked;
    public event EventHandler<TreeMapVisualTile?>? TileHovered;

    public TreeMapControl()
    {
        InitializeComponent();
        RootGrid.Clip = _rootClipGeometry;
        _tilesVisual = ElementCompositionPreview.GetElementVisual(TilesCanvas);
        _resizeDebounceTimer = DispatcherQueue.CreateTimer();
        _resizeDebounceTimer.Interval = TimeSpan.FromMilliseconds(180);
        _resizeDebounceTimer.IsRepeating = false;
        _resizeDebounceTimer.Tick += (_, _) => RefreshLayout();
    }

    public void BeginInteractiveResize()
    {
        _isInteractiveResizing = true;
        _needsRefreshAfterResize = false;
        _resizeDebounceTimer.Stop();
        HoverTipBorder.Visibility = Visibility.Collapsed;
    }

    public void EndInteractiveResize()
    {
        _isInteractiveResizing = false;
        if (_needsRefreshAfterResize)
        {
            _needsRefreshAfterResize = false;
            RefreshLayout();
        }
    }

    public void SetLayoutProvider(Func<double, double, IReadOnlyList<TreeMapVisualTile>> layoutProvider)
    {
        _layoutProvider = layoutProvider;
        RefreshLayout();
    }

    public void RefreshLayout()
    {
        if (_tilesVisual != null)
            _tilesVisual.Scale = Vector3.One;
        _slots.Clear();
        _hoveredSlot = null;
        HoverTipBorder.Visibility = Visibility.Collapsed;

        var width = RootGrid.ActualWidth;
        var height = RootGrid.ActualHeight;
        if (_layoutProvider == null || width < 16 || height < 16)
        {
            HideUnusedPooledBorders(0);
            EmptyStateText.Visibility = Visibility.Collapsed;
            return;
        }

        _lastRenderedWidth = width;
        _lastRenderedHeight = height;
        // Pin TilesCanvas layout size to the rendered dimensions so Composition Visual.Scale during
        // window resize NEVER triggers XAML re-measure or BitmapCache re-rasterization of 120 tiles.
        TilesCanvas.Width = width;
        TilesCanvas.Height = height;
        _rootClipGeometry.Rect = new Rect(0, 0, width, height);

        var tiles = _layoutProvider(width, height);
        EmptyStateText.Visibility = tiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var accentBrush = GetAccentBrush();
        var borderDefaultBrush = GetTileStrokeBrush();

        var rendered = 0;
        var textIndex = 0;
        foreach (var tile in tiles)
        {
            if (rendered >= MaxRenderedTiles)
                break;

            if (tile.Width < MinTileEdgePx || tile.Height < MinTileEdgePx)
                continue;

            var pad = tile.Width > 10 && tile.Height > 10 ? 1.5 : 0.5;
            var w = Math.Max(4, tile.Width - pad * 2);
            var h = Math.Max(4, tile.Height - pad * 2);

            Border border;
            if (rendered < _borderPool.Count)
            {
                border = _borderPool[rendered];
                border.Visibility = Visibility.Visible;
            }
            else
            {
                border = new Border { Padding = new Thickness(4, 2, 4, 2) };
                _borderPool.Add(border);
                TilesCanvas.Children.Add(border);
            }

            border.Width = w;
            border.Height = h;
            border.CornerRadius = new CornerRadius(Math.Min(4, Math.Min(w, h) / 3));
            border.Background = GetCachedBrush(tile.FillColor);
            border.BorderBrush = tile.IsSelected ? accentBrush : borderDefaultBrush;
            border.BorderThickness = tile.IsSelected ? new Thickness(2) : new Thickness(1);

            if (w >= 48 && h >= 22)
            {
                TextBlock tb;
                if (border.Child is TextBlock existingTb)
                {
                    tb = existingTb;
                }
                else
                {
                    if (textIndex < _textPool.Count)
                    {
                        tb = _textPool[textIndex];
                    }
                    else
                    {
                        tb = new TextBlock
                        {
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            VerticalAlignment = VerticalAlignment.Top
                        };
                        _textPool.Add(tb);
                    }
                    if (tb.Parent is Border oldParent && !ReferenceEquals(oldParent, border))
                        oldParent.Child = null;
                    border.Child = tb;
                }
                textIndex++;

                tb.Text = tile.Label;
                tb.FontSize = h >= 44 ? 12 : 10;
                tb.FontWeight = tile.IsSelected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
                tb.Foreground = GetContrastingForegroundBrush(tile.FillColor);
                tb.TextWrapping = h >= 42 ? TextWrapping.Wrap : TextWrapping.NoWrap;
            }
            else if (border.Child != null)
            {
                border.Child = null;
            }

            Canvas.SetLeft(border, tile.X + pad);
            Canvas.SetTop(border, tile.Y + pad);

            _slots.Add(new TileSlot(tile, border, new Rect(tile.X, tile.Y, tile.Width, tile.Height)));
            rendered++;
        }

        HideUnusedPooledBorders(rendered);
    }

    private void HideUnusedPooledBorders(int usedCount)
    {
        for (var i = usedCount; i < _borderPool.Count; i++)
        {
            var b = _borderPool[i];
            if (b.Visibility != Visibility.Collapsed)
            {
                b.Visibility = Visibility.Collapsed;
                b.Child = null;
            }
        }
    }

    private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        _rootClipGeometry.Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height);

        if (Math.Abs(e.NewSize.Width - _lastRenderedWidth) < 4 &&
            Math.Abs(e.NewSize.Height - _lastRenderedHeight) < 4)
        {
            return;
        }

        // Pure DWM Composition Visual.Scale over the fixed-size TilesCanvas:
        // zero XAML RenderTransform invalidation, zero BitmapCache re-rasterization, zero allocations!
        if (_tilesVisual != null &&
            _lastRenderedWidth > 16 && _lastRenderedHeight > 16 &&
            e.NewSize.Width > 16 && e.NewSize.Height > 16)
        {
            _tilesVisual.Scale = new Vector3(
                (float)(e.NewSize.Width / _lastRenderedWidth),
                (float)(e.NewSize.Height / _lastRenderedHeight),
                1f);
            if (HoverTipBorder.Visibility != Visibility.Collapsed)
                HoverTipBorder.Visibility = Visibility.Collapsed;
        }

        if (_isInteractiveResizing)
        {
            _needsRefreshAfterResize = true;
            return;
        }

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
