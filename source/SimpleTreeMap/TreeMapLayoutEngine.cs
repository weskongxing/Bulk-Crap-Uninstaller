using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace SimpleTreeMap
{
    /// <summary>
    /// Pure-math treemap layout engine producing coordinate rectangles for UI rendering (WinUI 3, tests, etc.).
    /// </summary>
    public static class TreeMapLayoutEngine
    {
        public const double DefaultMinSliceRatio = 0.35;
        public const double MinElementValue = 0.0001;

        /// <summary>
        /// Build a hierarchical slice tree from source items.
        /// Items with value &lt;= 0.0001 are excluded; remaining items are sorted descending by value.
        /// </summary>
        public static Slice<T> BuildSlice<T>(
            IEnumerable<T> items,
            Func<T, double> valueGetter,
            Func<T, string> nameGetter,
            Func<T, Color> colorGetter = null,
            bool useLogValueScaling = false,
            double minSliceRatio = DefaultMinSliceRatio)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (valueGetter == null) throw new ArgumentNullException(nameof(valueGetter));
            if (nameGetter == null) throw new ArgumentNullException(nameof(nameGetter));

            var elements = items.Select(x => new Element<T>
            {
                Object = x,
                Text = nameGetter(x),
                Value = valueGetter(x),
                Color = colorGetter != null ? colorGetter(x) : Color.Empty
            })
            .Where(x => x.Value > MinElementValue && !double.IsNaN(x.Value) && !double.IsInfinity(x.Value))
            .OrderByDescending(x => x.Value)
            .ToList();

            if (elements.Count == 0)
                return null;

            if (useLogValueScaling)
                ScaleValuesLog(elements);

            return SliceMaker.GetSlice(elements, 1, minSliceRatio);
        }

        /// <summary>
        /// Compute layout rectangles for an existing slice tree within the specified viewport dimensions.
        /// </summary>
        public static IReadOnlyList<SliceRectangle<T>> ComputeRectangles<T>(
            Slice<T> slice,
            int width,
            int height,
            int borderThickness = 1)
        {
            if (slice == null || width <= 0 || height <= 0)
                return Array.Empty<SliceRectangle<T>>();

            var rectangles = SliceMaker.GetRectangles(slice, width, height).ToList();
            foreach (var r in rectangles)
            {
                CalculatePaintRect(r, borderThickness);
            }
            return rectangles;
        }

        /// <summary>
        /// Convenience method combining <see cref="BuildSlice{T}"/> and <see cref="ComputeRectangles{T}"/>.
        /// </summary>
        public static IReadOnlyList<SliceRectangle<T>> ComputeLayout<T>(
            IEnumerable<T> items,
            int width,
            int height,
            Func<T, double> valueGetter,
            Func<T, string> nameGetter,
            Func<T, Color> colorGetter = null,
            bool useLogValueScaling = false,
            double minSliceRatio = DefaultMinSliceRatio,
            int borderThickness = 1)
        {
            var slice = BuildSlice(items, valueGetter, nameGetter, colorGetter, useLogValueScaling, minSliceRatio);
            return ComputeRectangles(slice, width, height, borderThickness);
        }

        /// <summary>
        /// Find the rectangle under the given viewport coordinate.
        /// </summary>
        public static SliceRectangle<T> HitTest<T>(IEnumerable<SliceRectangle<T>> rectangles, int x, int y)
        {
            if (rectangles == null) return null;
            var pt = new Point(x, y);
            return rectangles.FirstOrDefault(r => r.Contains(pt));
        }

        public static void ScaleValuesLog<T>(ICollection<Element<T>> elements)
        {
            if (elements == null || elements.Count == 0) return;

            var max = elements.Max(x => x.Value);
            if (max <= 0) return;

            foreach (var element in elements)
            {
                element.Value = (Math.Log10(element.Value / max + 0.3174) + 0.5) * 1.6;
            }
        }

        /// <summary>
        /// Calculate inner paint rectangle leaving a border around the map and between adjacent rectangles.
        /// </summary>
        private static void CalculatePaintRect<T>(SliceRectangle<T> r, int borderThickness)
        {
            if (borderThickness <= 0)
            {
                r.PaintRect = r.Width >= 2 && r.Height >= 2
                    ? new Rectangle(r.X, r.Y, r.Width, r.Height)
                    : Rectangle.Empty;
                return;
            }

            var x = r.X == 0 ? borderThickness : r.X;
            var y = r.Y == 0 ? borderThickness : r.Y;
            var w = r.Width - (r.X == 0 ? borderThickness * 2 : borderThickness);
            var h = r.Height - (r.Y == 0 ? borderThickness * 2 : borderThickness);

            r.PaintRect = (h < 2 || w < 2) ? Rectangle.Empty : new Rectangle(x, y, w, h);
        }
    }
}
