using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Klocman.IO;
using SimpleTreeMap;
using UninstallTools;

namespace BulkCrapUninstaller.Application.ViewModels
{
    public sealed record TreeMapBlock(
        int X,
        int Y,
        int Width,
        int Height,
        string Label,
        string SizeText,
        RgbColor FillColor,
        bool IsSelected,
        IReadOnlyList<ApplicationUninstallerEntry> Entries);

    public partial class TreeMapViewModel : ObservableObject
    {
        private readonly ApplicationPresentationMapper _mapper;
        private IReadOnlyList<ApplicationUninstallerEntry> _currentEntries = Array.Empty<ApplicationUninstallerEntry>();
        private HashSet<ApplicationUninstallerEntry> _selectedEntries = new();
        private Slice<ApplicationUninstallerEntry>? _cachedSlice;
        private IReadOnlyList<SliceRectangle<ApplicationUninstallerEntry>> _cachedRectangles = Array.Empty<SliceRectangle<ApplicationUninstallerEntry>>();
        private int _lastWidth;
        private int _lastHeight;

        public TreeMapViewModel(ApplicationPresentationMapper mapper)
        {
            _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
        }

        [ObservableProperty] private bool _useLogValueScaling;
        [ObservableProperty] private IReadOnlyList<TreeMapBlock> _blocks = Array.Empty<TreeMapBlock>();
        [ObservableProperty] private string _hoveredLabel = string.Empty;
        [ObservableProperty] private string _hoveredSizeText = string.Empty;

        public event EventHandler<IReadOnlyList<ApplicationUninstallerEntry>>? SelectionRequested;

        public void Populate(IEnumerable<ApplicationUninstallerEntry> entries)
        {
            _currentEntries = entries.ToList();
            RebuildSlice();
            RecomputeBlocks(_lastWidth, _lastHeight);
        }

        public void SetSelectedEntries(IEnumerable<ApplicationUninstallerEntry> selected)
        {
            _selectedEntries = new HashSet<ApplicationUninstallerEntry>(selected);
            RebuildBlockModels();
        }

        public void UpdateViewport(int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                _lastWidth = 0;
                _lastHeight = 0;
                _cachedRectangles = Array.Empty<SliceRectangle<ApplicationUninstallerEntry>>();
                Blocks = Array.Empty<TreeMapBlock>();
                return;
            }

            if (width == _lastWidth && height == _lastHeight && _cachedRectangles.Count > 0)
                return;

            _lastWidth = width;
            _lastHeight = height;
            RecomputeBlocks(width, height);
        }

        public TreeMapBlock? HitTest(int x, int y)
        {
            var rect = TreeMapLayoutEngine.HitTest(_cachedRectangles, x, y);
            if (rect == null)
                return null;

            return ToBlock(rect);
        }

        public void HandleHover(int x, int y)
        {
            var block = HitTest(x, y);
            if (block == null)
            {
                HoveredLabel = string.Empty;
                HoveredSizeText = string.Empty;
                return;
            }

            HoveredLabel = block.Label;
            HoveredSizeText = block.SizeText;
        }

        public void HandleClick(int x, int y, bool addToSelection)
        {
            var rect = TreeMapLayoutEngine.HitTest(_cachedRectangles, x, y);
            if (rect == null)
                return;

            var clicked = rect.Slice.Elements.Select(e => e.Object).ToList();
            if (addToSelection)
            {
                var combined = new HashSet<ApplicationUninstallerEntry>(_selectedEntries);
                foreach (var item in clicked)
                    combined.Add(item);
                SelectionRequested?.Invoke(this, combined.ToList());
            }
            else
            {
                SelectionRequested?.Invoke(this, clicked);
            }
        }

        partial void OnUseLogValueScalingChanged(bool value)
        {
            RebuildSlice();
            RecomputeBlocks(_lastWidth, _lastHeight);
        }

        private void RebuildSlice()
        {
            _cachedSlice = TreeMapLayoutEngine.BuildSlice(
                _currentEntries,
                entry => entry.EstimatedSize.GetKbSize(),
                entry => entry.DisplayName ?? string.Empty,
                entry =>
                {
                    var rgb = _mapper.GetTreemapColor(entry);
                    return Color.FromArgb(rgb.R, rgb.G, rgb.B);
                },
                UseLogValueScaling);
        }

        private void RecomputeBlocks(int width, int height)
        {
            if (_cachedSlice == null || width <= 0 || height <= 0)
            {
                _cachedRectangles = Array.Empty<SliceRectangle<ApplicationUninstallerEntry>>();
                Blocks = Array.Empty<TreeMapBlock>();
                return;
            }

            _cachedRectangles = TreeMapLayoutEngine.ComputeRectangles(_cachedSlice, width, height, borderThickness: 1);
            RebuildBlockModels();
        }

        private void RebuildBlockModels()
        {
            if (_cachedRectangles.Count == 0)
            {
                Blocks = Array.Empty<TreeMapBlock>();
                return;
            }

            Blocks = _cachedRectangles
                .Where(r => !r.PaintRect.IsEmpty && r.PaintRect.Width > 0 && r.PaintRect.Height > 0)
                .Select(ToBlock)
                .ToList();
        }

        private TreeMapBlock ToBlock(SliceRectangle<ApplicationUninstallerEntry> rect)
        {
            var entries = rect.Slice.Elements.Select(e => e.Object).ToList();
            var first = entries.FirstOrDefault();
            var fillColor = first != null ? _mapper.GetTreemapColor(first) : RgbColor.White;
            var totalSize = FileSize.SumFileSizes(entries.Select(e => e.EstimatedSize)).ToString();
            var isSelected = entries.Any(e => _selectedEntries.Contains(e));
            var label = rect.Slice.ToElementNames();

            return new TreeMapBlock(
                rect.PaintRect.X,
                rect.PaintRect.Y,
                rect.PaintRect.Width,
                rect.PaintRect.Height,
                label,
                totalSize,
                fillColor,
                isSelected,
                entries);
        }
    }
}
