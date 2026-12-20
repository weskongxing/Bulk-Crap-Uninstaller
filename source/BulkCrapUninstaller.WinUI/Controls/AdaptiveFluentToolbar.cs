using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using BulkCrapUninstaller.WinUI.Helpers;

namespace BulkCrapUninstaller.WinUI.Controls;

/// <summary>
/// Single-pass, zero-reparenting Fluent action toolbar replacing CommandBar's expensive
/// multi-pass DynamicOverflow layout loop during horizontal window resize.
/// Overflowed Buttons stay in place (arranged to 0x0 with Opacity=0, zero visual-tree churn)
/// and surface in a standard FlyoutBackdropHelper-blurred MenuFlyout when "..." is clicked.
/// </summary>
public sealed class AdaptiveFluentToolbar : Panel
{
    private const double ToolbarHeight = 40.0;
    private const double OverflowButtonWidth = 36.0;
    private const double ItemSpacing = 2.0;

    private readonly Button _overflowButton;
    private readonly MenuFlyout _overflowFlyout;
    private readonly List<Button> _overflowedButtons = new();
    private readonly Dictionary<UIElement, double> _cachedWidths = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Button, string> _cachedLabels = new(ReferenceEqualityComparer.Instance);
    private bool _hasOverflow;

    public AdaptiveFluentToolbar()
    {
        Height = ToolbarHeight;

        _overflowFlyout = new MenuFlyout
        {
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight
        };
        FlyoutBackdropHelper.Attach(_overflowFlyout);
        _overflowFlyout.Opening += OverflowFlyout_Opening;

        _overflowButton = new Button
        {
            Width = OverflowButtonWidth,
            Height = 32,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Content = new FontIcon { Glyph = "\uE712", FontSize = 15 },
            Flyout = _overflowFlyout
        };
        AutomationProperties.SetName(_overflowButton, "More");
        AutomationProperties.SetAutomationId(_overflowButton, "ToolbarOverflowButton");

        Loaded += (_, _) => EnsureOverflowButtonAttached();
    }

    public void InvalidateItemWidths()
    {
        _cachedWidths.Clear();
        _cachedLabels.Clear();
        InvalidateMeasure();
    }

    private void EnsureOverflowButtonAttached()
    {
        if (!Children.Contains(_overflowButton))
        {
            Children.Add(_overflowButton);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        EnsureOverflowButtonAttached();

        var infinite = new Size(double.PositiveInfinity, ToolbarHeight);
        foreach (var child in Children)
        {
            if (ReferenceEquals(child, _overflowButton))
            {
                child.Measure(new Size(OverflowButtonWidth, ToolbarHeight));
                continue;
            }

            if (child is Button btn)
            {
                var currentLabel = ExtractLabel(btn);
                if (!_cachedWidths.ContainsKey(child) ||
                    !_cachedLabels.TryGetValue(btn, out var prevLabel) ||
                    !string.Equals(prevLabel, currentLabel, StringComparison.Ordinal))
                {
                    child.Measure(infinite);
                    _cachedWidths[child] = Math.Ceiling(child.DesiredSize.Width);
                    _cachedLabels[btn] = currentLabel;
                }
            }
            else if (!_cachedWidths.ContainsKey(child))
            {
                child.Measure(infinite);
                _cachedWidths[child] = Math.Ceiling(child.DesiredSize.Width);
            }
        }

        var w = double.IsInfinity(availableSize.Width) ? 800.0 : availableSize.Width;
        return new Size(w, ToolbarHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        EnsureOverflowButtonAttached();
        _overflowedButtons.Clear();

        var totalItemsWidth = 0.0;
        var itemCount = 0;
        foreach (var child in Children)
        {
            if (ReferenceEquals(child, _overflowButton) || child.Visibility == Visibility.Collapsed)
                continue;
            if (itemCount > 0) totalItemsWidth += ItemSpacing;
            totalItemsWidth += GetItemWidth(child);
            itemCount++;
        }

        const double padLeft = 6.0;
        const double padRight = 6.0;
        var usableWidth = Math.Max(0, finalSize.Width - padLeft - padRight);
        _hasOverflow = totalItemsWidth > usableWidth + 0.5;
        var limitX = _hasOverflow
            ? Math.Max(padLeft, finalSize.Width - padRight - OverflowButtonWidth - 4.0)
            : finalSize.Width - padRight;

        var x = padLeft;
        var overflowing = false;
        UIElement? lastVisibleChild = null;
        var zeroRect = new Rect(0, 0, 0, 0);

        foreach (var child in Children)
        {
            if (ReferenceEquals(child, _overflowButton))
                continue;

            if (child.Visibility == Visibility.Collapsed)
            {
                child.Arrange(zeroRect);
                continue;
            }

            var w = GetItemWidth(child);
            var nextX = x + (lastVisibleChild != null ? ItemSpacing : 0) + w;

            if (!overflowing && nextX <= limitX + 0.5)
            {
                if (lastVisibleChild != null) x += ItemSpacing;
                var h = Math.Min(ToolbarHeight, child.DesiredSize.Height > 0 ? child.DesiredSize.Height : ToolbarHeight);
                var y = Math.Max(0, (ToolbarHeight - h) * 0.5);
                if (child.Opacity < 0.99) child.Opacity = 1.0;
                if (!child.IsHitTestVisible) child.IsHitTestVisible = true;
                child.Arrange(new Rect(x, y, w, h));
                x += w;
                lastVisibleChild = child;
            }
            else
            {
                overflowing = true;
                if (child.Opacity > 0.01) child.Opacity = 0.0;
                if (child.IsHitTestVisible) child.IsHitTestVisible = false;
                child.Arrange(zeroRect);

                if (child is Button btn)
                {
                    _overflowedButtons.Add(btn);
                }
            }
        }

        // Hide a dangling trailing separator right before the "..." button.
        if (lastVisibleChild is Border danglingSep)
        {
            if (danglingSep.Opacity > 0.01) danglingSep.Opacity = 0.0;
            if (danglingSep.IsHitTestVisible) danglingSep.IsHitTestVisible = false;
            danglingSep.Arrange(zeroRect);
        }

        if (_hasOverflow && _overflowedButtons.Count > 0)
        {
            if (_overflowButton.Opacity < 0.99) _overflowButton.Opacity = 1.0;
            if (!_overflowButton.IsHitTestVisible) _overflowButton.IsHitTestVisible = true;
            _overflowButton.Arrange(new Rect(
                Math.Max(0, finalSize.Width - padRight - OverflowButtonWidth),
                (ToolbarHeight - 32.0) * 0.5,
                OverflowButtonWidth,
                32.0));
        }
        else
        {
            if (_overflowButton.Opacity > 0.01) _overflowButton.Opacity = 0.0;
            if (_overflowButton.IsHitTestVisible) _overflowButton.IsHitTestVisible = false;
            _overflowButton.Arrange(zeroRect);
        }

        return finalSize;
    }

    private double GetItemWidth(UIElement child)
    {
        if (_cachedWidths.TryGetValue(child, out var w) && w > 0)
            return w;
        return Math.Ceiling(child.DesiredSize.Width);
    }

    private void OverflowFlyout_Opening(object? sender, object e)
    {
        _overflowFlyout.Items.Clear();
        foreach (var btn in _overflowedButtons)
        {
            var item = new MenuFlyoutItem
            {
                Text = ExtractLabel(btn),
                IsEnabled = btn.IsEnabled,
                Icon = ExtractIcon(btn)
            };
            var captured = btn;
            item.Click += (_, _) => InvokeButton(captured);
            _overflowFlyout.Items.Add(item);
        }

        FlyoutBackdropHelper.ApplyToFlyout(_overflowFlyout);
    }

    private static string ExtractLabel(Button btn)
    {
        if (btn.Content is string s) return s;
        if (btn.Content is StackPanel sp)
        {
            foreach (var c in sp.Children)
            {
                if (c is TextBlock tb)
                    return tb.Text ?? string.Empty;
            }
        }
        return AutomationProperties.GetName(btn) ?? string.Empty;
    }

    private static IconElement? ExtractIcon(Button btn)
    {
        if (btn.Content is StackPanel sp)
        {
            foreach (var c in sp.Children)
            {
                if (c is FontIcon fi)
                {
                    return new FontIcon
                    {
                        Glyph = fi.Glyph,
                        FontFamily = fi.FontFamily,
                        FontSize = fi.FontSize > 0 ? fi.FontSize : 15
                    };
                }
                if (c is SymbolIcon sym)
                {
                    return new SymbolIcon(sym.Symbol);
                }
            }
        }
        return null;
    }

    private static void InvokeButton(Button button)
    {
        if (!button.IsEnabled) return;
        try
        {
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(button);
            if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoker)
            {
                invoker.Invoke();
            }
        }
        catch
        {
            // Ignore transient peer errors.
        }
    }
}
