using System.Collections.ObjectModel;
using System.Text.Json;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Services;
using BulkCrapUninstaller.Application.ViewModels;
using BulkCrapUninstaller.WinUI.Controls;
using BulkCrapUninstaller.WinUI.Converters;
using BulkCrapUninstaller.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using UninstallTools.Lists;
using WinUI.TableView;
using Windows.UI;

namespace BulkCrapUninstaller.WinUI.Views;

internal sealed record ComparisonMethodOption(ComparisonMethod Value, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public sealed partial class MainPage : Page
{
    private static readonly SolidColorBrush TransparentBrush = new(Microsoft.UI.Colors.Transparent);
    private static readonly Dictionary<(ApplicationHighlightKind Kind, bool IsDark, bool Colorblind), Brush> RowTintCache = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> HoverResetHooked = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Panel> RowInnerPanelCache = new();
    private static readonly CornerRadius ZeroCornerRadius = new(0);
    private static readonly Thickness ZeroThickness = new(0);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, object> HeaderCornerWired = new();

    private readonly MainViewModel _vm;
    private readonly WinUIIconProvider _iconProvider;
    private readonly ISettingsService _settingsService;
    private readonly ILocalizationService _localizationService;
    private readonly WindowRegistry _windowRegistry;
    private List<ApplicationListItem> _uiApplications = new();
    private readonly ObservableCollection<FilterRuleItem> _uiRules = new();
    private List<ComparisonMethodOption> _comparisonMethodOptions = new();

    private bool _isInitialized;
    private bool _syncingUi;
    private bool _syncingSelection;
    private bool _syncingRuleEditor;
    private bool _syncingRulesList;
    private bool _useCheckboxSelection = true;
    private bool _headerWired;
    private bool _headerCheckboxAligned;
    private bool _wasLoading;
    private bool _wasLocked;
    private long _lastHeaderRowRightTapTick;
    private long _lastHeaderMenuTick;
    private Control? _lastHoveredRow;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _postLayoutHighlightTimer;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _treeMapRefreshTimer;

    public MainViewModel ViewModel => _vm;

    public MainPage(
        MainViewModel viewModel,
        IIconProvider iconProvider,
        ISettingsService settingsService,
        ILocalizationService localizationService,
        WindowRegistry windowRegistry)
    {
        _vm = viewModel;
        _iconProvider = (WinUIIconProvider)iconProvider;
        _settingsService = settingsService;
        _localizationService = localizationService;
        _windowRegistry = windowRegistry;

        InitializeComponent();
        _isInitialized = true;

        Helpers.FlyoutBackdropHelper.Attach(LegendFlyout);
        Helpers.FlyoutBackdropHelper.Attach(AppContextMenu);

        // Marshal background cert verification and search debounce callbacks onto the WinUI DispatcherQueue
        _vm.SetUiDispatcher(action =>
        {
            if (DispatcherQueue.HasThreadAccess)
                action();
            else
                DispatcherQueue.TryEnqueue(() => action());
        });

        AppsTableView.ItemsSource = _uiApplications;
        AppsTableView.SelectionMode = ListViewSelectionMode.Multiple;
        AppsTableView.AddHandler(
            UIElement.DoubleTappedEvent,
            new DoubleTappedEventHandler(AppsTableView_DoubleTapped),
            handledEventsToo: true);
        AdvancedRulesList.ItemsSource = _uiRules;

        PopulateRuleMethodCombo();

        AppTreeMap.SetLayoutProvider(BuildTreeMapVisualTiles);

        _vm.ApplicationItemsUpdated += (_, _) => DispatcherQueue.TryEnqueue(RefreshApplicationsView);
        _vm.ApplicationsRefreshed += (_, _) => DispatcherQueue.TryEnqueue(SchedulePostLayoutHighlightRefresh);
        _vm.CertificateItemsUpdated += (_, updated) => DispatcherQueue.TryEnqueue(() =>
        {
            RefreshRowHighlightsFor(updated);
            SchedulePostLayoutHighlightRefresh();
        });
        _vm.PropertyChanged += (_, args) => DispatcherQueue.TryEnqueue(() =>
        {
            if (args.PropertyName == nameof(MainViewModel.IsRefreshing))
            {
                if (_wasLoading && !_vm.IsRefreshing)
                {
                    SchedulePostLayoutHighlightRefresh();
                }
                _wasLoading = _vm.IsRefreshing;
            }
            else if (args.PropertyName == nameof(MainViewModel.IsApplicationLocked))
            {
                if (_wasLocked && !_vm.IsApplicationLocked)
                {
                    SchedulePostLayoutHighlightRefresh();
                }
                _wasLocked = _vm.IsApplicationLocked;
            }
            SyncAllState();
        });
        _vm.AdvancedFilterEditor.PropertyChanged += (_, args) => DispatcherQueue.TryEnqueue(() => OnAdvancedFilterPropertyChanged(args.PropertyName));
        _vm.AdvancedFilterEditor.Rules.CollectionChanged += (_, _) => DispatcherQueue.TryEnqueue(SyncAdvancedRulesList);
        _vm.TreeMap.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(TreeMapViewModel.Blocks))
                DispatcherQueue.TryEnqueue(() => AppTreeMap.RefreshLayout());
        };
        _vm.SelectionSynchronizedFromTreeMap += (_, items) => DispatcherQueue.TryEnqueue(() => ApplyTreeMapSelectionToTable(items));
        _localizationService.CultureChanged += (_, _) => DispatcherQueue.TryEnqueue(OnCultureChanged);

        ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(RefreshAllRowHighlights);
        RestoreColumnVisibility();
        SyncAllState();
    }

    public void OnEnterInteractiveResize() => AppTreeMap.BeginInteractiveResize();

    public void OnExitInteractiveResize() => AppTreeMap.EndInteractiveResize();

    private void OnCultureChanged()
    {
        PopulateRuleMethodCombo();
        LegendControl.RefreshLocalizedText();
        UpdateGroupingBannerText();
        MainToolbar.InvalidateItemWidths();
        SyncAllState();
    }

    private void PopulateRuleMethodCombo()
    {
        var currentMethod = _vm.AdvancedFilterEditor.SelectedRule?.ComparisonMethod;
        _syncingRuleEditor = true;
        try
        {
            _comparisonMethodOptions = Enum.GetValues<ComparisonMethod>()
                .Select(m => new ComparisonMethodOption(m, _localizationService.GetComparisonMethodName(m)))
                .ToList();
            RuleMethodCombo.ItemsSource = _comparisonMethodOptions;
            if (currentMethod.HasValue)
            {
                RuleMethodCombo.SelectedItem = _comparisonMethodOptions.FirstOrDefault(o => o.Value == currentMethod.Value);
            }
        }
        finally
        {
            _syncingRuleEditor = false;
        }
    }

    public void FocusSearchOrFilter()
    {
        _vm.FocusSearchCommand.Execute(null);
    }

    private void RefreshApplicationsView()
    {
        try
        {
            var snapshot = _vm.FilteredApplications.ToList();
            var prevSelected = new HashSet<ApplicationListItem>(_vm.SelectedApplications);

            _syncingSelection = true;
            try
            {
                // Atomic ItemsSource swap avoids firing hundreds of individual CollectionChanged.Add
                // events into WinUI.TableView's CollectionView (prevents search lag & grouped-mode crashes).
                _uiApplications = snapshot;
                AppsTableView.ItemsSource = _uiApplications;

                if (prevSelected.Count > 0)
                {
                    var restored = new List<ApplicationListItem>();
                    foreach (var item in _uiApplications)
                    {
                        if (prevSelected.Contains(item))
                        {
                            AppsTableView.SelectedItems.Add(item);
                            restored.Add(item);
                        }
                    }

                    if (restored.Count != prevSelected.Count)
                    {
                        _vm.UpdateSelection(restored);
                    }
                }
            }
            finally
            {
                _syncingSelection = false;
            }

            UpdateGroupingBannerText();
            ScheduleTreeMapRefresh();
            SyncAllState();
            RefreshAllRowHighlights();
            SchedulePostLayoutHighlightRefresh();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[MainPage.RefreshApplicationsView] " + ex);
        }
    }

    private void ScheduleTreeMapRefresh()
    {
        if (_treeMapRefreshTimer == null)
        {
            _treeMapRefreshTimer = DispatcherQueue.CreateTimer();
            _treeMapRefreshTimer.Interval = TimeSpan.FromMilliseconds(100);
            _treeMapRefreshTimer.IsRepeating = false;
            _treeMapRefreshTimer.Tick += (_, _) => AppTreeMap.RefreshLayout();
        }
        _treeMapRefreshTimer.Stop();
        _treeMapRefreshTimer.Start();
    }

    public void SchedulePostLayoutHighlightRefresh()
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            RefreshAllRowHighlights();
            if (!_headerWired)
                TryWireHeaderSelectAllContextMenu();
            if (!_headerCheckboxAligned)
                AlignHeaderSelectAllCheckBox();
        });

        // Debounced 180ms one-shot timer catches post-Clear()/post-appWindow.Show() container
        // realization and VisualStateManager Disabled->Normal transitions after an uninstall.
        if (_postLayoutHighlightTimer == null)
        {
            _postLayoutHighlightTimer = DispatcherQueue.CreateTimer();
            _postLayoutHighlightTimer.Interval = TimeSpan.FromMilliseconds(180);
            _postLayoutHighlightTimer.IsRepeating = false;
            _postLayoutHighlightTimer.Tick += (_, _) =>
            {
                RefreshAllRowHighlights();
                if (!_headerWired)
                    TryWireHeaderSelectAllContextMenu();
                if (!_headerCheckboxAligned)
                    AlignHeaderSelectAllCheckBox();
            };
        }
        _postLayoutHighlightTimer.Stop();
        _postLayoutHighlightTimer.Start();
    }

    private void UpdateGroupingBannerText()
    {
        if (_vm.Settings.UninstallerListUseGroups)
        {
            var groups = _vm.GroupedApplications.ToList();
            var colName = Helpers.UiLocalizer.T($"UI.Column.{_vm.SortColumn}", _vm.SortColumn.ToString());
            var groupLabel = Helpers.UiLocalizer.T("UI.Sidebar.GroupByColumn", "Group by column");
            GroupingBanner.Visibility = Visibility.Visible;
            GroupingBannerText.Text = $"{groupLabel}: {colName} ({groups.Count} / {_uiApplications.Count})";
        }
        else
        {
            GroupingBanner.Visibility = Visibility.Collapsed;
        }
    }

    private void AppsTableView_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer is Control container)
        {
            EnsureRowHoverResetHooked(container);

            if (args.InRecycleQueue)
            {
                VisualStateManager.GoToState(container, "Normal", false);
                SetSingleRowSurfaceBackground(container, TransparentBrush);
                return;
            }

            if (args.Item is ApplicationListItem item)
            {
                var isSelected = container is Microsoft.UI.Xaml.Controls.Primitives.SelectorItem si && si.IsSelected;
                VisualStateManager.GoToState(container, isSelected ? "Selected" : "Normal", false);
                ApplyFullRowHighlight(container, item);

                if (!_headerCheckboxAligned && AppsTableView.SelectionMode == ListViewSelectionMode.Multiple)
                {
                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, AlignHeaderSelectAllCheckBox);
                }
            }
        }
    }

    private void AppsTableView_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        // Guarantee zero stuck PointerOver highlights after cursor leaves the table,
        // and immediately restore every row's flat semantic tint.
        _lastHoveredRow = null;
        foreach (var item in _uiApplications)
        {
            if (AppsTableView.ContainerFromItem(item) is Control container)
            {
                ResetRowVisualState(container);
            }
        }
    }

    private void EnsureRowHoverResetHooked(Control rowContainer)
    {
        if (HoverResetHooked.TryGetValue(rowContainer, out _))
            return;

        HoverResetHooked.Add(rowContainer, new object());
        rowContainer.PointerEntered += (s, _) =>
        {
            if (s is Control c)
            {
                if (_lastHoveredRow != null && !ReferenceEquals(_lastHoveredRow, c))
                {
                    ResetRowVisualState(_lastHoveredRow);
                }
                _lastHoveredRow = c;
            }
        };
        rowContainer.PointerExited += (s, _) =>
        {
            if (s is Control c)
            {
                if (ReferenceEquals(_lastHoveredRow, c))
                    _lastHoveredRow = null;
                ResetRowVisualState(c);
            }
        };
    }

    private void ResetRowVisualState(Control rowContainer)
    {
        try
        {
            var isSelected = rowContainer is Microsoft.UI.Xaml.Controls.Primitives.SelectorItem si && si.IsSelected;
            VisualStateManager.GoToState(rowContainer, isSelected ? "Selected" : "Normal", false);

            // Re-apply the row's semantic tint after VSM resets PointerOver so colored rows
            // never lose their flat tint or retain a stale hover background.
            if (AppsTableView.ItemFromContainer(rowContainer) is ApplicationListItem item)
            {
                SetSingleRowSurfaceBackground(rowContainer, GetCachedRowTintBrush(item.HighlightKind));
            }
            else
            {
                SetSingleRowSurfaceBackground(rowContainer, TransparentBrush);
            }
        }
        catch
        {
            // Ignore while control template is not yet realized.
        }
    }

    private void RefreshAllRowHighlights()
    {
        RefreshRowHighlightsFor(_uiApplications);
    }

    private void RefreshRowHighlightsFor(IEnumerable<ApplicationListItem> items)
    {
        try
        {
            foreach (var item in items)
            {
                if (AppsTableView.ContainerFromItem(item) is Control container)
                {
                    ApplyFullRowHighlight(container, item);
                }
            }
        }
        catch
        {
            // Ignore while TableView is uninitialized.
        }
    }

    private Brush GetCachedRowTintBrush(ApplicationHighlightKind kind)
    {
        if (!_vm.Settings.AdvancedHighlightSpecial || kind == ApplicationHighlightKind.None)
            return TransparentBrush;

        var isDark = ActualTheme == ElementTheme.Dark;
        var colorblind = _vm.Settings.MiscColorblind;
        var key = (kind, isDark, colorblind);
        if (RowTintCache.TryGetValue(key, out var cached))
            return cached;

        var conv = new HighlightKindToRowTintBrushConverter
        {
            UseColorblind = colorblind,
            IsDarkTheme = isDark
        };
        var brush = conv.Convert(kind, typeof(Brush), string.Empty, string.Empty) as Brush ?? TransparentBrush;
        RowTintCache[key] = brush;
        return brush;
    }

    private void ApplyFullRowHighlight(Control rowContainer, ApplicationListItem item)
    {
        var targetBrush = GetCachedRowTintBrush(item.HighlightKind);

        if (SetSingleRowSurfaceBackground(rowContainer, targetBrush))
            return;

        // TableViewRowPresenter -> RootGrid isn't realized yet (common right after Clear/repopulate on
        // post-uninstall refresh). Hook both one-shot Loaded and a Low-priority retry to guarantee painting.
        if (!rowContainer.IsLoaded)
        {
            RoutedEventHandler? onLoaded = null;
            onLoaded = (s, _) =>
            {
                if (s is Control c)
                {
                    c.Loaded -= onLoaded;
                    ResetRowVisualState(c);
                }
            };
            rowContainer.Loaded += onLoaded;
        }

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (AppsTableView.ItemFromContainer(rowContainer) is ApplicationListItem currentItem)
            {
                SetSingleRowSurfaceBackground(rowContainer, GetCachedRowTintBrush(currentItem.HighlightKind));
            }
        });
    }

    /// <summary>
    /// Paints the flat semantic row tint onto TableViewRowPresenter's internal RootGrid (full edge-to-edge
    /// row width, zero corner radius, zero double-rendered nested rects), completely separate from
    /// ListViewItemPresenter's VisualStateManager PointerOver/Selected chrome layer.
    /// Returns true once the target surface inside TableViewRowPresenter was found and painted.
    /// </summary>
    private bool SetSingleRowSurfaceBackground(Control rowContainer, Brush brush)
    {
        // Fast O(1) path once the row's inner Panel has been discovered — avoids two recursive
        // VisualTreeHelper walks on every row realization/recycle during vertical resize & scrolling.
        if (RowInnerPanelCache.TryGetValue(rowContainer, out var cachedPanel))
        {
            if (!ReferenceEquals(cachedPanel.Background, brush))
                cachedPanel.Background = brush;
            return true;
        }

        if (!ReferenceEquals(rowContainer.Background, TransparentBrush))
            rowContainer.Background = TransparentBrush;
        if (rowContainer.CornerRadius != ZeroCornerRadius)
            rowContainer.CornerRadius = ZeroCornerRadius;
        if (rowContainer.Margin != ZeroThickness)
            rowContainer.Margin = ZeroThickness;
        if (rowContainer.Padding != ZeroThickness)
            rowContainer.Padding = ZeroThickness;

        if (FindDescendant<Microsoft.UI.Xaml.Controls.Primitives.ListViewItemPresenter>(rowContainer) is { } lvip)
        {
            if (lvip.CornerRadius != ZeroCornerRadius)
                lvip.CornerRadius = ZeroCornerRadius;
            if (lvip.ContentMargin != ZeroThickness)
                lvip.ContentMargin = ZeroThickness;
        }

        if (FindDescendant<TableViewRowPresenter>(rowContainer) is { } presenter)
        {
            var pCount = VisualTreeHelper.GetChildrenCount(presenter);
            for (var j = 0; j < pCount; j++)
            {
                if (VisualTreeHelper.GetChild(presenter, j) is Panel innerPanel)
                {
                    presenter.CornerRadius = ZeroCornerRadius;
                    presenter.Margin = ZeroThickness;
                    presenter.Padding = ZeroThickness;
                    presenter.Background = TransparentBrush;
                    if (innerPanel is Grid innerGrid) innerGrid.CornerRadius = ZeroCornerRadius;
                    innerPanel.Margin = ZeroThickness;
                    if (!ReferenceEquals(innerPanel.Background, brush))
                        innerPanel.Background = brush;
                    RowInnerPanelCache.AddOrUpdate(rowContainer, innerPanel);
                    return true;
                }
            }

            if (!ReferenceEquals(presenter.Background, brush))
                presenter.Background = brush;
            return true;
        }

        return false;
    }

    private void AppsTableView_Loaded(object sender, RoutedEventArgs e)
    {
        Helpers.AutoHideScrollBarHelper.AttachToTree(AppsTableView);
        TryWireHeaderSelectAllContextMenu();
        if (FindDescendant<TableViewHeaderRow>(AppsTableView) is { } hrNow)
            FlattenHeaderRowCorners(hrNow);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            Helpers.AutoHideScrollBarHelper.AttachToTree(AppsTableView);
            TryWireHeaderSelectAllContextMenu();
            if (FindDescendant<TableViewHeaderRow>(AppsTableView) is { } hrLater)
                FlattenHeaderRowCorners(hrLater);
            AlignHeaderSelectAllCheckBox();
            foreach (var item in _uiApplications)
            {
                if (AppsTableView.ContainerFromItem(item) is Control container)
                {
                    ResetRowVisualState(container);
                }
            }
        });
    }

    private void AlignHeaderSelectAllCheckBox()
    {
        if (AppsTableView.SelectionMode != ListViewSelectionMode.Multiple)
            return;

        try
        {
            var headerRow = FindDescendant<TableViewHeaderRow>(AppsTableView);
            if (headerRow == null) return;

            var selectAllCheckBox = FindDescendant<CheckBox>(headerRow, cb =>
                string.Equals(cb.Name, "selectAllCheckBox", StringComparison.OrdinalIgnoreCase))
                ?? FindDescendant<CheckBox>(headerRow);
            if (selectAllCheckBox == null || !selectAllCheckBox.IsLoaded || selectAllCheckBox.ActualWidth <= 0)
                return;

            // Find the first realized TableViewRow with a visible CheckBox (or ListViewItemPresenter checkbox box)
            TableViewRow? sampleRow = null;
            foreach (var app in _uiApplications)
            {
                if (AppsTableView.ContainerFromItem(app) is TableViewRow r && r.IsLoaded && r.ActualWidth > 0)
                {
                    sampleRow = r;
                    break;
                }
            }
            if (sampleRow == null) return;

            var headerVisual = FindCheckBoxGlyphVisual(selectAllCheckBox) ?? selectAllCheckBox;
            var existingShift = selectAllCheckBox.RenderTransform is TranslateTransform tt ? tt.X : 0.0;
            var headerPt = headerVisual.TransformToVisual(AppsTableView).TransformPoint(new global::Windows.Foundation.Point(0, 0));
            var baseHeaderX = headerPt.X - existingShift;

            double? rowBoxLeft = null;
            var rowCheckBox = FindDescendant<CheckBox>(sampleRow);
            if (rowCheckBox != null && rowCheckBox.ActualWidth > 0)
            {
                var rowVisual = FindCheckBoxGlyphVisual(rowCheckBox) ?? rowCheckBox;
                rowBoxLeft = rowVisual.TransformToVisual(AppsTableView).TransformPoint(new global::Windows.Foundation.Point(0, 0)).X;
            }
            else if (FindDescendant<Microsoft.UI.Xaml.Controls.Primitives.ListViewItemPresenter>(sampleRow) is { } lvip)
            {
                // WinUI 3 ListViewItemPresenter paints its built-in multi-select checkbox at Left + 14.7 DIPs.
                var lvipPt = lvip.TransformToVisual(AppsTableView).TransformPoint(new global::Windows.Foundation.Point(0, 0));
                rowBoxLeft = lvipPt.X + 14.7;
            }

            if (!rowBoxLeft.HasValue)
                return;

            var deltaX = Math.Clamp(Math.Round(rowBoxLeft.Value - baseHeaderX, 1), -6.0, 6.0);
            if (Math.Abs(deltaX) > 0.2)
            {
                selectAllCheckBox.RenderTransform = new TranslateTransform { X = deltaX };
            }
            else if (selectAllCheckBox.RenderTransform is TranslateTransform)
            {
                selectAllCheckBox.RenderTransform = null;
            }

            _headerCheckboxAligned = true;
        }
        catch
        {
            // Ignore while visual tree is still realizing.
        }
    }

    private static FrameworkElement? FindCheckBoxGlyphVisual(CheckBox cb)
    {
        return FindDescendant<FrameworkElement>(cb, fe =>
            string.Equals(fe.Name, "NormalRectangle", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fe.Name, "CheckGlyph", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fe.Name, "ContentPresenter", StringComparison.OrdinalIgnoreCase) && false);
    }

    private void TryWireHeaderSelectAllContextMenu()
    {
        var headerRow = FindDescendant<TableViewHeaderRow>(AppsTableView);
        if (headerRow == null) return;

        var selectAllCheckBox = FindDescendant<CheckBox>(headerRow, cb =>
            string.Equals(cb.Name, "selectAllCheckBox", StringComparison.OrdinalIgnoreCase))
            ?? FindDescendant<CheckBox>(headerRow);

        // Wire the CheckBox directly so right-clicking (or Shift+F10 / Apps key on) the CheckBox always opens Fig. 3's menu.
        // Leave ContextFlyout = null so WinUI never opens a stale startup MenuFlyout snapshot; ContextRequested & RightTapped
        // always open the live native optionsButton.Flyout or a fresh dynamic-IsEnabled fallback menu.
        if (selectAllCheckBox != null && !HeaderCornerWired.TryGetValue(selectAllCheckBox, out _))
        {
            HeaderCornerWired.Add(selectAllCheckBox, new object());
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(selectAllCheckBox, "SelectAllCheckBox");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(
                selectAllCheckBox,
                Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Control);
            selectAllCheckBox.ContextFlyout = null;
            selectAllCheckBox.ContextRequested += (_, args) =>
            {
                args.Handled = true;
                TriggerHeaderCornerMenu(selectAllCheckBox, headerRow);
            };
            selectAllCheckBox.AddHandler(
                UIElement.RightTappedEvent,
                new RightTappedEventHandler((_, args) =>
                {
                    args.Handled = true;
                    TriggerHeaderCornerMenu(selectAllCheckBox, headerRow);
                }),
                handledEventsToo: true);
        }

        // Also wire TableViewHeaderRow itself:
        // - Inside the top-left corner cell (Select-All CheckBox area): open the exact 10-item corner menu.
        // - On ANY OTHER column header (TableViewColumnHeader): mark ContextRequested handled so
        //   AppsTableView.ContextFlyout (AppContextMenu) NEVER bubbles up to light-dismiss WinUI.TableView's
        //   native TableViewColumnHeader right-click menu!
        if (!HeaderCornerWired.TryGetValue(headerRow, out _))
        {
            HeaderCornerWired.Add(headerRow, new object());
            headerRow.ContextRequested += (_, args) =>
            {
                if (args.TryGetPosition(headerRow, out var pos) && IsPointInHeaderCornerCell(headerRow, pos))
                {
                    args.Handled = true;
                    var cb = FindDescendant<CheckBox>(headerRow) ?? (FrameworkElement)headerRow;
                    TriggerHeaderCornerMenu(cb, headerRow);
                }
                else
                {
                    // Stop ContextRequested from bubbling to AppsTableView.ContextFlyout (AppContextMenu),
                    // allowing TableViewColumnHeader's own right-click menu to stay open cleanly.
                    args.Handled = true;
                }
            };
            headerRow.AddHandler(
                UIElement.RightTappedEvent,
                new RightTappedEventHandler((_, args) =>
                {
                    var pos = args.GetPosition(headerRow);
                    if (IsPointInHeaderCornerCell(headerRow, pos))
                    {
                        args.Handled = true;
                        var cb = FindDescendant<CheckBox>(headerRow) ?? (FrameworkElement)headerRow;
                        TriggerHeaderCornerMenu(cb, headerRow);
                    }
                }),
                handledEventsToo: true);
        }

        // Attach Fluent Acrylic blur to every TableViewColumnHeader's native OptionsFlyout
        // and collapse any empty-menu trailing OptionsButton so clicking "..." never shows an empty box.
        AttachAcrylicToColumnHeaderFlyouts(headerRow);
        CleanColumnHeaderDragVisual(headerRow);
        _headerWired = true;
    }

    private void CleanColumnHeaderDragVisual(TableViewHeaderRow headerRow)
    {
        try
        {
            // Strip sharp rectangular backing and outer halo shadow from WinUI.TableView's
            // column-reorder DragHeaderImage and its host wrappers.
            var dragImg = FindDescendant<FrameworkElement>(headerRow, fe =>
                string.Equals(fe.Name, "DragHeaderImage", StringComparison.OrdinalIgnoreCase))
                ?? FindDescendant<FrameworkElement>(AppsTableView, fe =>
                string.Equals(fe.Name, "DragHeaderImage", StringComparison.OrdinalIgnoreCase));

            if (dragImg != null)
            {
                StripDragVisualHalo(dragImg);
            }

            var headers = new List<TableViewColumnHeader>();
            CollectDescendants(headerRow, headers);
            foreach (var colHeader in headers)
            {
                if (colHeader.Shadow != null) colHeader.Shadow = null;
                if (colHeader.Translation != System.Numerics.Vector3.Zero) colHeader.Translation = System.Numerics.Vector3.Zero;

                if (!HeaderCornerWired.TryGetValue(colHeader, out _))
                {
                    HeaderCornerWired.Add(colHeader, new object());
                    colHeader.DragStarting += (_, _) =>
                    {
                        DispatcherQueue.TryEnqueue(() => CleanOpenDragVisualPopups(headerRow));
                    };
                    colHeader.ManipulationStarted += (_, _) =>
                    {
                        DispatcherQueue.TryEnqueue(() => CleanOpenDragVisualPopups(headerRow));
                    };
                }
            }
        }
        catch
        {
            // Ignore transient visual-tree errors.
        }
    }

    private void CleanOpenDragVisualPopups(TableViewHeaderRow headerRow)
    {
        try
        {
            var dragImg = FindDescendant<FrameworkElement>(headerRow, fe =>
                string.Equals(fe.Name, "DragHeaderImage", StringComparison.OrdinalIgnoreCase))
                ?? FindDescendant<FrameworkElement>(AppsTableView, fe =>
                string.Equals(fe.Name, "DragHeaderImage", StringComparison.OrdinalIgnoreCase));
            if (dragImg != null)
                StripDragVisualHalo(dragImg);

            if (AppsTableView.XamlRoot != null)
            {
                foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(AppsTableView.XamlRoot))
                {
                    if (popup.Child is FrameworkElement child &&
                        FindDescendant<FrameworkElement>(child, fe =>
                            string.Equals(fe.Name, "DragHeaderImage", StringComparison.OrdinalIgnoreCase)) is { } popupDragImg)
                    {
                        StripDragVisualHalo(popupDragImg);
                    }
                }
            }
        }
        catch
        {
            // Ignore transient popup errors.
        }
    }

    private static void StripDragVisualHalo(FrameworkElement dragImg)
    {
        dragImg.Shadow = null;
        dragImg.Translation = System.Numerics.Vector3.Zero;

        DependencyObject? cur = VisualTreeHelper.GetParent(dragImg);
        for (var depth = 0; depth < 3 && cur != null; depth++)
        {
            if (cur is TableViewHeaderRow or TableView)
                break;

            if (cur is Border b)
            {
                b.Shadow = null;
                b.Translation = System.Numerics.Vector3.Zero;
                b.Background = TransparentBrush;
                b.BorderThickness = new Thickness(0);
                b.CornerRadius = new CornerRadius(6);
            }
            else if (cur is Panel p)
            {
                p.Shadow = null;
                p.Translation = System.Numerics.Vector3.Zero;
                if (p is Grid g) g.CornerRadius = new CornerRadius(6);
            }
            else if (cur is UIElement ue)
            {
                ue.Shadow = null;
                ue.Translation = System.Numerics.Vector3.Zero;
            }

            cur = VisualTreeHelper.GetParent(cur);
        }
    }

    private void AttachAcrylicToColumnHeaderFlyouts(TableViewHeaderRow headerRow)
    {
        FlattenHeaderRowCorners(headerRow);

        var headers = new List<TableViewColumnHeader>();
        CollectDescendants(headerRow, headers);
        foreach (var colHeader in headers)
        {
            if (colHeader.CornerRadius != ZeroCornerRadius)
                colHeader.CornerRadius = ZeroCornerRadius;

            if (colHeader.ContextFlyout != null)
                Helpers.FlyoutBackdropHelper.Attach(colHeader.ContextFlyout);

            var optionsBtn = FindDescendant<Button>(colHeader, b => b.Flyout != null);
            if (optionsBtn?.Flyout != null)
                Helpers.FlyoutBackdropHelper.Attach(optionsBtn.Flyout);
        }

        // Collapse any empty-flyout OptionsButton directly on TableViewHeaderRow outside column headers
        // (e.g. WinUI.TableView's trailing "..." button when no commands/filters are present).
        var allHeaderButtons = new List<Button>();
        CollectDescendants(headerRow, allHeaderButtons);
        foreach (var btn in allHeaderButtons)
        {
            if (FindAncestor<TableViewColumnHeader>(btn) != null)
                continue;

            if (btn.Flyout is MenuFlyout mf && mf.Items.Count == 0)
            {
                btn.Visibility = Visibility.Collapsed;
                btn.IsHitTestVisible = false;
            }
            else if (btn.Flyout is Flyout f && f.Content == null)
            {
                btn.Visibility = Visibility.Collapsed;
                btn.IsHitTestVisible = false;
            }
        }
    }

    private void FlattenHeaderRowCorners(TableViewHeaderRow headerRow)
    {
        if (headerRow.CornerRadius != ZeroCornerRadius)
            headerRow.CornerRadius = ZeroCornerRadius;
        if (headerRow.Margin != ZeroThickness)
            headerRow.Margin = ZeroThickness;

        // 1. Flatten any wrapper Border/Grid/ContentPresenter immediately above TableViewHeaderRow
        //    inside AppsTableView's template (stop before AppsTableView / TableHost card border!).
        DependencyObject? parent = VisualTreeHelper.GetParent(headerRow);
        for (var up = 0; up < 4 && parent != null && !ReferenceEquals(parent, AppsTableView); up++)
        {
            if (parent is Border pb && pb.CornerRadius != ZeroCornerRadius)
                pb.CornerRadius = ZeroCornerRadius;
            else if (parent is Grid pg && pg.CornerRadius != ZeroCornerRadius)
                pg.CornerRadius = ZeroCornerRadius;
            else if (parent is ContentPresenter pcp && pcp.CornerRadius != ZeroCornerRadius)
                pcp.CornerRadius = ZeroCornerRadius;
            else if (parent is StackPanel psp && psp.CornerRadius != ZeroCornerRadius)
                psp.CornerRadius = ZeroCornerRadius;
            else if (parent is Control pc && pc is not TableView && pc.CornerRadius != ZeroCornerRadius)
                pc.CornerRadius = ZeroCornerRadius;

            parent = VisualTreeHelper.GetParent(parent);
        }

        // 2. Flatten ALL non-CheckBox / non-Button descendants inside TableViewHeaderRow
        //    (preserving the Select-All CheckBox's standard Fluent 4px rounded corners).
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(headerRow);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is CheckBox || child is Button)
                    continue;

                if (child is Grid g && g.CornerRadius != ZeroCornerRadius)
                    g.CornerRadius = ZeroCornerRadius;
                else if (child is Border b && b.CornerRadius != ZeroCornerRadius)
                    b.CornerRadius = ZeroCornerRadius;
                else if (child is ContentPresenter cp && cp.CornerRadius != ZeroCornerRadius)
                    cp.CornerRadius = ZeroCornerRadius;
                else if (child is StackPanel sp && sp.CornerRadius != ZeroCornerRadius)
                    sp.CornerRadius = ZeroCornerRadius;
                else if (child is RelativePanel rp && rp.CornerRadius != ZeroCornerRadius)
                    rp.CornerRadius = ZeroCornerRadius;
                else if (child is Control ctrl && ctrl.CornerRadius != ZeroCornerRadius)
                    ctrl.CornerRadius = ZeroCornerRadius;
                else if (child is Microsoft.UI.Xaml.Shapes.Rectangle rect && (rect.RadiusX != 0 || rect.RadiusY != 0))
                {
                    rect.RadiusX = 0;
                    rect.RadiusY = 0;
                }

                queue.Enqueue(child);
            }
        }
    }

    private static void CollectDescendants<T>(DependencyObject root, List<T> results) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                results.Add(match);
            CollectDescendants(child, results);
        }
    }

    private bool IsPointInHeaderCornerCell(TableViewHeaderRow headerRow, global::Windows.Foundation.Point pos)
    {
        if (pos.X < 0 || pos.Y < 0 || pos.Y > headerRow.ActualHeight)
            return false;

        // Only intercept right-click in the corner cell when checkboxes are shown (SelectionMode == Multiple).
        if (AppsTableView.SelectionMode != ListViewSelectionMode.Multiple)
            return false;

        double cornerRight = 48.0;
        var firstHeader = FindDescendant<TableViewColumnHeader>(headerRow, h => h.Visibility == Visibility.Visible && h.ActualWidth > 0);
        if (firstHeader != null)
        {
            try
            {
                var offset = firstHeader.TransformToVisual(headerRow).TransformPoint(new global::Windows.Foundation.Point(0, 0));
                if (offset.X > 16)
                    cornerRight = offset.X;
            }
            catch
            {
                // Keep default corner width fallback.
            }
        }

        return pos.X <= cornerRight;
    }

    private void TriggerHeaderCornerMenu(FrameworkElement anchor, TableViewHeaderRow headerRow)
    {
        var now = Environment.TickCount64;
        if (now - _lastHeaderMenuTick < 250)
            return;
        _lastHeaderMenuTick = now;

        // Prefer WinUI.TableView's native optionsButton MenuFlyout (exact Fig. 3 10-item menu)
        var optionsButton = FindDescendant<Button>(headerRow, b => b.Flyout is MenuFlyout)
            ?? FindDescendant<Button>(headerRow, b =>
                string.Equals(b.Name, "optionsButton", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(b.Name, "cornerButton", StringComparison.OrdinalIgnoreCase));

        ShowHeaderCornerMenu(anchor, optionsButton);
    }

    private void ShowHeaderCornerMenu(FrameworkElement anchor, Button? optionsButton)
    {
        var showOptions = new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
        {
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft
        };

        if (optionsButton?.Flyout is MenuFlyout nativeFlyout && nativeFlyout.Items.Count > 0)
        {
            try
            {
                nativeFlyout.XamlRoot ??= anchor.XamlRoot ?? XamlRoot;
                Helpers.FlyoutBackdropHelper.Attach(nativeFlyout);
                nativeFlyout.ShowAt(anchor, showOptions);
                if (nativeFlyout.IsOpen)
                    return;
            }
            catch
            {
                // Fall back to our matching 10-item MenuFlyout below.
            }
        }

        var menu = BuildFallbackHeaderCornerMenu();
        menu.XamlRoot = anchor.XamlRoot ?? XamlRoot;
        Helpers.FlyoutBackdropHelper.Attach(menu);
        menu.ShowAt(anchor, showOptions);
    }

    private MenuFlyout BuildFallbackHeaderCornerMenu()
    {
        // Exact 10-item fallback matching WinUI.TableView's native corner menu (Fig. 3) with dynamic IsEnabled states
        var hasSelection = AppsTableView.SelectedItems.Count > 0;
        var menu = new MenuFlyout();

        var itemSelectAll = new MenuFlyoutItem
        {
            Text = Helpers.UiLocalizer.T("UI.TableCorner.SelectAll", "Select all"),
            KeyboardAcceleratorTextOverride = "Ctrl+A",
            Icon = new SymbolIcon(Symbol.SelectAll),
            IsEnabled = _uiApplications.Count > 0
        };
        itemSelectAll.Click += SelectAll_Click;

        var itemDeselectAll = new MenuFlyoutItem
        {
            Text = Helpers.UiLocalizer.T("UI.TableCorner.DeselectAll", "Deselect all"),
            KeyboardAcceleratorTextOverride = "Ctrl+Shift+A",
            Icon = new SymbolIcon(Symbol.ClearSelection),
            IsEnabled = hasSelection
        };
        itemDeselectAll.Click += SelectNone_Click;

        var itemCopy = new MenuFlyoutItem
        {
            Text = Helpers.UiLocalizer.T("UI.TableCorner.Copy", "Copy"),
            KeyboardAcceleratorTextOverride = "Ctrl+C",
            Icon = new SymbolIcon(Symbol.Copy),
            IsEnabled = hasSelection
        };
        itemCopy.Click += (_, _) => _vm.CopyFullInfoCommand.Execute(null);

        var itemPaste = new MenuFlyoutItem
        {
            Text = Helpers.UiLocalizer.T("UI.TableCorner.Paste", "Paste"),
            KeyboardAcceleratorTextOverride = "Ctrl+V",
            Icon = new SymbolIcon(Symbol.Paste),
            IsEnabled = AppsTableView.CanPaste
        };

        var itemCopyHeaders = new MenuFlyoutItem
        {
            Text = Helpers.UiLocalizer.T("UI.TableCorner.CopyWithHeaders", "Copy with headers"),
            KeyboardAcceleratorTextOverride = "Ctrl+Shift+C",
            IsEnabled = hasSelection
        };
        itemCopyHeaders.Click += (_, _) => _vm.CopyFullInfoCommand.Execute(null);

        var itemClearSort = new MenuFlyoutItem
        {
            Text = Helpers.UiLocalizer.T("UI.TableCorner.ClearSorting", "Clear sorting")
        };
        itemClearSort.Click += (_, _) => AppsTableView.ClearAllSorting();

        var itemClearFilter = new MenuFlyoutItem
        {
            Text = Helpers.UiLocalizer.T("UI.TableCorner.ClearFiltering", "Clear filtering")
        };
        itemClearFilter.Click += (_, _) => AppsTableView.ClearAllFilters();

        var itemUngroup = new MenuFlyoutItem
        {
            Text = Helpers.UiLocalizer.T("UI.TableCorner.UngroupAll", "Ungroup all"),
            IsEnabled = _vm.Settings.UninstallerListUseGroups
        };
        itemUngroup.Click += (_, _) =>
        {
            _vm.Settings.UninstallerListUseGroups = false;
            SyncAllState();
        };

        var itemExportCsv = new MenuFlyoutItem
        {
            Text = Helpers.UiLocalizer.T("UI.TableCorner.ExportCsv", "Export to CSV"),
            Icon = new FontIcon { Glyph = "\uEDE1" },
            IsEnabled = _uiApplications.Count > 0
        };
        itemExportCsv.Click += (_, _) =>
        {
            if (!TryInvokeTableViewMethod("ExportAllToCSV"))
                _vm.ExportSelectedXmlCommand.Execute(null);
        };

        var itemExportSelCsv = new MenuFlyoutItem
        {
            Text = Helpers.UiLocalizer.T("UI.TableCorner.ExportSelectedCsv", "Export selected to CSV"),
            Icon = new FontIcon { Glyph = "\uEDE1" },
            IsEnabled = hasSelection
        };
        itemExportSelCsv.Click += (_, _) =>
        {
            if (!TryInvokeTableViewMethod("ExportSelectedToCSV"))
                _vm.ExportSelectedXmlCommand.Execute(null);
        };

        menu.Items.Add(itemSelectAll);
        menu.Items.Add(itemDeselectAll);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(itemCopy);
        menu.Items.Add(itemPaste);
        menu.Items.Add(itemCopyHeaders);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(itemClearSort);
        menu.Items.Add(itemClearFilter);
        menu.Items.Add(itemUngroup);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(itemExportCsv);
        menu.Items.Add(itemExportSelCsv);

        Helpers.FlyoutBackdropHelper.Attach(menu);
        return menu;
    }

    private bool TryInvokeTableViewMethod(string methodName, params object[] args)
    {
        try
        {
            var mi = typeof(TableView).GetMethod(
                methodName,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (mi == null) return false;
            mi.Invoke(AppsTableView, args);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static T? FindDescendant<T>(DependencyObject root, Func<T, bool>? predicate = null) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && (predicate == null || predicate(match)))
                return match;
            var nested = FindDescendant(child, predicate);
            if (nested != null)
                return nested;
        }
        return null;
    }

    private void SyncAllState()
    {
        _syncingUi = true;
        try
        {
            var s = _vm.Settings;

            // Colorblind & theme converter synchronization
            var isDark = ActualTheme == ElementTheme.Dark;
            var appResources = Microsoft.UI.Xaml.Application.Current?.Resources;
            if (appResources != null)
            {
                if (appResources.TryGetValue("HighlightIndicatorBrushConverter", out var indObj) &&
                    indObj is HighlightKindToIndicatorBrushConverter indConv)
                {
                    indConv.UseColorblind = s.MiscColorblind;
                    indConv.IsDarkTheme = isDark;
                }
                if (appResources.TryGetValue("HighlightRowTintBrushConverter", out var rowObj) &&
                    rowObj is HighlightKindToRowTintBrushConverter rowConv)
                {
                    rowConv.UseColorblind = s.MiscColorblind;
                    rowConv.IsDarkTheme = isDark;
                }
            }
            LegendControl.UpdatePalette(s.MiscColorblind);
            RefreshAllRowHighlights();

            // Visibility preferences
            ToolbarHost.Visibility = s.ToolbarsShowToolbar ? Visibility.Visible : Visibility.Collapsed;
            MenuShowToolbar.IsChecked = s.ToolbarsShowToolbar;

            SidebarHost.Visibility = s.ToolbarsShowSettings ? Visibility.Visible : Visibility.Collapsed;
            SidebarSplitter.Visibility = s.ToolbarsShowSettings ? Visibility.Visible : Visibility.Collapsed;
            SidebarColumn.Width = s.ToolbarsShowSettings ? new GridLength(272) : new GridLength(0);
            MenuShowSidebar.IsChecked = s.ToolbarsShowSettings;

            TreeMapHost.Visibility = s.ShowTreeMap ? Visibility.Visible : Visibility.Collapsed;
            TreeMapSplitter.Visibility = s.ShowTreeMap ? Visibility.Visible : Visibility.Collapsed;
            TreeMapRow.Height = s.ShowTreeMap ? new GridLength(190) : new GridLength(0);
            MenuShowTreeMap.IsChecked = s.ShowTreeMap;

            StatusBarHost.Visibility = s.ToolbarsShowStatusbar ? Visibility.Visible : Visibility.Collapsed;
            MenuShowStatusbar.IsChecked = s.ToolbarsShowStatusbar;

            var desiredSelectionMode = _useCheckboxSelection
                ? ListViewSelectionMode.Multiple
                : ListViewSelectionMode.Extended;
            if (AppsTableView.SelectionMode != desiredSelectionMode)
            {
                // Preserve selected items cleanly across checkbox mode toggle in BOTH directions.
                var preservedSelection = AppsTableView.SelectedItems.OfType<ApplicationListItem>().ToList();
                if (preservedSelection.Count == 0 && _vm.SelectedApplications.Count > 0)
                    preservedSelection = _vm.SelectedApplications.ToList();

                _syncingSelection = true;
                try
                {
                    AppsTableView.SelectionMode = desiredSelectionMode;
                    AppsTableView.SelectedItems.Clear();
                    var restored = new List<ApplicationListItem>();
                    foreach (var sel in preservedSelection)
                    {
                        if (_uiApplications.Contains(sel))
                        {
                            AppsTableView.SelectedItems.Add(sel);
                            restored.Add(sel);
                        }
                    }
                    _vm.UpdateSelection(restored);
                }
                finally
                {
                    _syncingSelection = false;
                }

                _headerWired = false;
                _headerCheckboxAligned = false;
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (preservedSelection.Count > 0 && AppsTableView.SelectedItems.Count == 0)
                    {
                        _syncingSelection = true;
                        try
                        {
                            var restored = new List<ApplicationListItem>();
                            foreach (var sel in preservedSelection)
                            {
                                if (_uiApplications.Contains(sel))
                                {
                                    AppsTableView.SelectedItems.Add(sel);
                                    restored.Add(sel);
                                }
                            }
                            _vm.UpdateSelection(restored);
                        }
                        finally
                        {
                            _syncingSelection = false;
                        }
                    }
                    TryWireHeaderSelectAllContextMenu();
                    AlignHeaderSelectAllCheckBox();
                });
            }
            MenuCheckboxes.IsChecked = _useCheckboxSelection;
            MenuGroups.IsChecked = s.UninstallerListUseGroups;

            // Basic filter checkboxes & toggles
            ChkHideMicrosoft.IsChecked = s.FilterHideMicrosoft;
            ChkShowStoreApps.IsChecked = s.FilterShowStoreApps;
            ChkShowWinFeatures.IsChecked = s.FilterShowWinFeatures;
            ChkShowOrphans.IsChecked = s.AdvancedDisplayOrphans;
            ChkShowProtected.IsChecked = s.FilterShowProtected;
            ChkShowSystem.IsChecked = s.FilterShowSystemComponents;
            ChkShowUpdates.IsChecked = s.FilterShowUpdates;
            ChkShowTweaks.IsChecked = s.FilterShowTweaks;

            SwCheckboxes.IsOn = _useCheckboxSelection;
            SwGroups.IsOn = s.UninstallerListUseGroups;
            SwHighlight.IsOn = s.AdvancedHighlightSpecial;
            SwTestCerts.IsOn = s.AdvancedTestCertificates;
            SwTestInvalid.IsOn = s.AdvancedTestInvalid;

            // Basic vs Advanced sidebar panel
            BasicFilterPanel.Visibility = _vm.IsAdvancedFilteringActive ? Visibility.Collapsed : Visibility.Visible;
            AdvancedFilterPanel.Visibility = _vm.IsAdvancedFilteringActive ? Visibility.Visible : Visibility.Collapsed;

            // Command enabled states
            var hasSel = _vm.HasSelection && !_vm.IsApplicationLocked;
            BtnUninstall.IsEnabled = hasSel;
            BtnQuietUninstall.IsEnabled = hasSel;
            BtnManualUninstall.IsEnabled = hasSel;
            BtnProperties.IsEnabled = hasSel;
            MenuModify.IsEnabled = _vm.CanModifySelected;
            MenuMsiSub.IsEnabled = _vm.CanMsiUninstallSelected;
            MenuDisableAutostart.IsEnabled = _vm.CanDisableAutostartSelected;
            MenuExportStorePs1.IsEnabled = _vm.CanExportStoreAppsPowerShell;
            MenuOpenRegedit.IsEnabled = _vm.CanOpenInRegedit;
            MenuInstallNet35.IsEnabled = _vm.CanInstallNet35;
            MenuCreateRestorePoint.IsEnabled = _vm.IsSysRestoreAvailable;
            MenuDebugTools.Visibility = _vm.IsDebugMode ? Visibility.Visible : Visibility.Collapsed;

            // Loading & status bar
            LoadingOverlay.Visibility = _vm.IsRefreshing ? Visibility.Visible : Visibility.Collapsed;
            LoadingRing.IsActive = _vm.IsRefreshing;

            StatusTextBlock.Text = _vm.StatusText;
            TotalSummaryText.Text = _vm.TotalSummaryText;
            SelectedSummaryText.Text = _vm.SelectedApplicationCount > 0
                ? $"{_vm.SelectedApplicationCount} ({_vm.SelectedSizeText})"
                : string.Empty;

            var verifying = _vm.IsVerifyingCertificates;
            CertVerifyPanel.Visibility = verifying ? Visibility.Visible : Visibility.Collapsed;
            if (CertVerifyRing.IsActive != verifying)
                CertVerifyRing.IsActive = verifying;
            var certLabel = Helpers.UiLocalizer.T("UI.Column.Certificate", "Certificate");
            CertVerifyText.Text = $"{certLabel}: {_vm.CertVerificationRemaining}";
        }
        finally
        {
            _syncingUi = false;
        }
    }

    private void OnAdvancedFilterPropertyChanged(string? propertyName)
    {
        var editor = _vm.AdvancedFilterEditor;
        BculFileLabel.Text = editor.DisplayListTitle;
        BtnDeleteDefaultBcul.IsEnabled = editor.HasDefaultList;

        // NEVER rebuild _uiRules when only SelectedRule changes — clearing _uiRules resets ListView.SelectedItem to null!
        if (propertyName == nameof(AdvancedFilterEditorViewModel.SelectedRule))
        {
            SyncRuleEditor();
            return;
        }

        if (propertyName is nameof(AdvancedFilterEditorViewModel.IsActive) or nameof(AdvancedFilterEditorViewModel.CurrentListFileName))
        {
            SyncAdvancedRulesList();
        }
        SyncRuleEditor();
    }

    private void SyncAdvancedRulesList()
    {
        _syncingRulesList = true;
        try
        {
            var selected = _vm.AdvancedFilterEditor.SelectedRule;
            var snapshot = _vm.AdvancedFilterEditor.Rules.ToList();
            if (_uiRules.Count != snapshot.Count || !_uiRules.SequenceEqual(snapshot))
            {
                _uiRules.Clear();
                foreach (var r in snapshot)
                    _uiRules.Add(r);
            }

            if (selected != null && _uiRules.Contains(selected) && !ReferenceEquals(AdvancedRulesList.SelectedItem, selected))
                AdvancedRulesList.SelectedItem = selected;
            else if (selected == null && AdvancedRulesList.SelectedItem != null)
                AdvancedRulesList.SelectedItem = null;
        }
        finally
        {
            _syncingRulesList = false;
        }
    }

    private void SyncRuleEditor()
    {
        var rule = _vm.AdvancedFilterEditor.SelectedRule;
        RuleEditorCard.Visibility = rule != null ? Visibility.Visible : Visibility.Collapsed;
        if (rule == null) return;

        _syncingRuleEditor = true;
        try
        {
            RuleNameBox.Text = rule.Name;
            RuleTextBox.Text = rule.FilterText;
            RuleMethodCombo.SelectedItem = _comparisonMethodOptions.FirstOrDefault(o => o.Value == rule.ComparisonMethod);
            RuleExcludeCheck.IsChecked = rule.Exclude;
            RuleInvertCheck.IsChecked = rule.InvertResults;
        }
        finally
        {
            _syncingRuleEditor = false;
        }
    }

    private IReadOnlyList<TreeMapVisualTile> BuildTreeMapVisualTiles(double width, double height)
    {
        _vm.TreeMap.UpdateViewport((int)width, (int)height);
        var blocks = _vm.TreeMap.Blocks;
        var tiles = new List<TreeMapVisualTile>(blocks.Count);
        foreach (var b in blocks)
        {
            var c = Color.FromArgb(255, b.FillColor.R, b.FillColor.G, b.FillColor.B);
            tiles.Add(new TreeMapVisualTile(b, b.Label, b.SizeText, b.X, b.Y, b.Width, b.Height, c, b.IsSelected));
        }

        return tiles;
    }

    private void AppTreeMap_TileClicked(object? sender, TreeMapTileInteractionEventArgs e)
    {
        _vm.TreeMap.HandleClick((int)e.Position.X, (int)e.Position.Y, e.IsMultiSelect);
    }

    private void AppTreeMap_TileRightClicked(object? sender, TreeMapTileInteractionEventArgs e)
    {
        _vm.TreeMap.HandleClick((int)e.Position.X, (int)e.Position.Y, e.IsMultiSelect);
        AppContextMenu.ShowAt(AppTreeMap, e.Position);
    }

    private void AppTreeMap_TileHovered(object? sender, TreeMapVisualTile? tile)
    {
        if (tile != null)
            StatusTextBlock.Text = $"{tile.Label} — {tile.Subtitle}";
        else
            StatusTextBlock.Text = _vm.StatusText;
    }

    private void ApplyTreeMapSelectionToTable(IReadOnlyList<ApplicationListItem> items)
    {
        _syncingSelection = true;
        try
        {
            AppsTableView.SelectedItems.Clear();
            foreach (var item in items)
            {
                if (_uiApplications.Contains(item))
                    AppsTableView.SelectedItems.Add(item);
            }

            if (items.Count > 0)
                AppsTableView.ScrollIntoView(items[0]);
        }
        finally
        {
            _syncingSelection = false;
        }

        AppTreeMap.RefreshLayout();
    }

    private void AppIcon_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Image img)
        {
            _ = LoadRowIconAsync(img, img.DataContext as ApplicationListItem ?? img.Tag as ApplicationListItem);
        }
    }

    private void AppIcon_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender is Image img)
        {
            _ = LoadRowIconAsync(img, args.NewValue as ApplicationListItem);
        }
    }

    private async Task LoadRowIconAsync(Image img, ApplicationListItem? item)
    {
        img.Tag = item;
        if (item == null)
        {
            img.Source = null;
            return;
        }

        // Fast synchronous UI-thread cache hit prevents blank/stale flash on row recycling & search.
        var cached = _iconProvider.TryGetCachedBitmapImage(item.Entry);
        if (cached != null)
        {
            img.Source = cached;
            return;
        }

        img.Source = null;
        var bmp = await _iconProvider.GetBitmapImageAsync(item.Entry);
        if (ReferenceEquals(img.Tag, item))
        {
            img.Source = bmp;
        }
    }

    private void AppsTableView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _syncingSelection) return;
        var selected = AppsTableView.SelectedItems.OfType<ApplicationListItem>().ToList();
        var selectedSet = new HashSet<ApplicationListItem>(selected);
        foreach (var app in _uiApplications)
        {
            var shouldCheck = selectedSet.Contains(app);
            if (app.IsChecked != shouldCheck)
                app.IsChecked = shouldCheck;
        }

        _vm.UpdateSelection(selected);
        AppTreeMap.RefreshLayout();

        var changed = e.AddedItems.OfType<ApplicationListItem>()
            .Concat(e.RemovedItems.OfType<ApplicationListItem>())
            .ToList();
        if (changed.Count > 0)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                RefreshRowHighlightsFor(changed);
            });
        }
    }

    private void AppsTableView_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (source == null)
            return;

        // Ignore double-taps on selection checkboxes, header rows/columns, scrollbars, or buttons
        // so rapidly toggling a row checkbox never triggers the row double-click action (e.g. Properties).
        if (FindAncestor<CheckBox>(source) != null ||
            FindAncestor<TableViewHeaderRow>(source) != null ||
            FindAncestor<TableViewColumnHeader>(source) != null ||
            FindAncestor<Microsoft.UI.Xaml.Controls.Primitives.ScrollBar>(source) != null ||
            FindAncestor<Microsoft.UI.Xaml.Controls.Primitives.Thumb>(source) != null ||
            FindAncestor<Microsoft.UI.Xaml.Controls.Primitives.ButtonBase>(source) != null)
        {
            e.Handled = true;
            return;
        }

        var row = FindAncestor<TableViewRow>(source);
        if (row == null)
            return;

        // In checkbox selection mode, also ignore double-taps anywhere in the left selection/checkbox column
        // (including padding/gutter around the CheckBox control itself).
        if (AppsTableView.SelectionMode == ListViewSelectionMode.Multiple &&
            IsPointInRowCheckboxColumn(row, e.GetPosition(row)))
        {
            e.Handled = true;
            return;
        }

        var item = (AppsTableView.ItemFromContainer(row) as ApplicationListItem)
            ?? FindDataContext<ApplicationListItem>(row)
            ?? FindDataContext<ApplicationListItem>(source);
        if (item == null)
            return;

        e.Handled = true;
        _ = _vm.HandleItemDoubleClickAsync(item);
    }

    private static bool IsPointInRowCheckboxColumn(TableViewRow row, global::Windows.Foundation.Point pos)
    {
        if (pos.X < 0 || pos.Y < 0 || pos.Y > row.ActualHeight)
            return false;

        double checkboxColumnRight = 52.0;
        var firstCell = FindDescendant<TableViewCell>(row, c => c.Visibility == Visibility.Visible && c.ActualWidth > 0);
        if (firstCell != null)
        {
            try
            {
                var offset = firstCell.TransformToVisual(row).TransformPoint(new global::Windows.Foundation.Point(0, 0));
                if (offset.X > 16)
                    checkboxColumnRight = offset.X;
            }
            catch
            {
                // Keep default selection-column width fallback.
            }
        }

        return pos.X <= checkboxColumnRight;
    }

    private void AppsTableView_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        // Keep header-row right-clicks cleanly separated from row AppContextMenu:
        // - Top-left corner cell -> exact 10-item Select-All corner menu
        // - Other column headers -> WinUI.TableView's native TableViewColumnHeader right-click menu
        if (FindAncestor<TableViewHeaderRow>(e.OriginalSource as DependencyObject) is { } headerRow)
        {
            _lastHeaderRowRightTapTick = Environment.TickCount64;
            var pos = e.GetPosition(headerRow);
            if (IsPointInHeaderCornerCell(headerRow, pos))
            {
                e.Handled = true;
                var cb = FindDescendant<CheckBox>(headerRow) ?? (FrameworkElement)headerRow;
                TriggerHeaderCornerMenu(cb, headerRow);
            }
            return;
        }

        _lastHeaderRowRightTapTick = 0;
        var item = FindDataContext<ApplicationListItem>(e.OriginalSource as DependencyObject);
        if (item != null)
        {
            if (!AppsTableView.SelectedItems.Contains(item))
            {
                AppsTableView.SelectedItems.Clear();
                AppsTableView.SelectedItems.Add(item);
                _vm.UpdateSelection(new[] { item });
            }
        }
    }

    private static T? FindAncestor<T>(DependencyObject? start) where T : DependencyObject
    {
        var cur = start;
        while (cur != null)
        {
            if (cur is T match)
                return match;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return null;
    }

    private static T? FindDataContext<T>(DependencyObject? start) where T : class
    {
        var cur = start;
        while (cur != null)
        {
            if (cur is FrameworkElement fe && fe.DataContext is T match)
                return match;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return null;
    }

    private void AppContextMenu_Opening(object sender, object e)
    {
        // Suppress AppContextMenu whenever a header corner menu was just triggered or right-click targeted TableViewHeaderRow
        var now = Environment.TickCount64;
        if (now - _lastHeaderRowRightTapTick < 350 || now - _lastHeaderMenuTick < 350)
        {
            AppContextMenu.Hide();
            return;
        }

        CtxModify.IsEnabled = _vm.CanModifySelected;
        CtxMsiSub.IsEnabled = _vm.CanMsiUninstallSelected;
        CtxRegedit.IsEnabled = _vm.CanOpenInRegedit;
        CtxAddToFilter.Visibility = _vm.IsAdvancedFilteringActive ? Visibility.Visible : Visibility.Collapsed;

        // Populate associated executables submenu dynamically
        CtxRunExeSub.Items.Clear();
        var exes = _vm.GetSelectedExecutables();
        CtxRunExeSub.IsEnabled = exes.Count > 0;
        foreach (var exe in exes.Take(15))
        {
            var mi = new MenuFlyoutItem { Text = Path.GetFileName(exe), Tag = exe };
            mi.Click += (s, _) =>
            {
                if (s is MenuFlyoutItem { Tag: string path })
                    _vm.RunExecutableCommand.Execute(path);
            };
            CtxRunExeSub.Items.Add(mi);
        }
    }

    private async void ColumnChooser_Click(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Spacing = 6 };
        var columnPairs = new List<(TableViewColumn Col, CheckBox Box)>();
        foreach (var col in AppsTableView.Columns)
        {
            var cb = new CheckBox
            {
                Content = col.Header?.ToString() ?? "Column",
                IsChecked = col.Visibility == Visibility.Visible
            };
            columnPairs.Add((col, cb));
            panel.Children.Add(cb);
        }

        var dialog = new ContentDialog
        {
            Title = Helpers.UiLocalizer.T("UI.MainPage.ColumnsChooserTitle", "Choose Visible Columns"),
            Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
            PrimaryButtonText = Helpers.UiLocalizer.T("UI.Common.Save", "Save"),
            CloseButtonText = Helpers.UiLocalizer.T("UI.Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };

        if (await Helpers.ContentDialogHelper.ShowSerializedAsync(dialog, _windowRegistry, XamlRoot) == ContentDialogResult.Primary)
        {
            foreach (var (col, cb) in columnPairs)
            {
                col.Visibility = cb.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            }
            SaveColumnVisibility();
        }
    }

    private void SaveColumnVisibility()
    {
        try
        {
            var dict = new Dictionary<string, bool>();
            foreach (var col in AppsTableView.Columns)
            {
                var header = col.Header?.ToString();
                if (!string.IsNullOrEmpty(header))
                    dict[header] = col.Visibility == Visibility.Visible;
            }

            _vm.Settings.ColumnLayoutJson = JsonSerializer.Serialize(dict);
            _settingsService.Save();
        }
        catch
        {
            // Ignore layout serialization failures.
        }
    }

    private void RestoreColumnVisibility()
    {
        if (string.IsNullOrWhiteSpace(_vm.Settings.ColumnLayoutJson))
            return;

        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, bool>>(_vm.Settings.ColumnLayoutJson);
            if (dict == null) return;

            foreach (var col in AppsTableView.Columns)
            {
                var header = col.Header?.ToString();
                if (!string.IsNullOrEmpty(header) && dict.TryGetValue(header, out var visible))
                {
                    col.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        }
        catch
        {
            // Ignore corrupt column layout JSON.
        }
    }

    // --- Filter Sidebar Handlers ---
    private void FilterCheck_Click(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized || _syncingUi) return;
        var s = _vm.Settings;
        s.FilterHideMicrosoft = ChkHideMicrosoft.IsChecked == true;
        s.FilterShowStoreApps = ChkShowStoreApps.IsChecked == true;
        s.FilterShowWinFeatures = ChkShowWinFeatures.IsChecked == true;
        s.AdvancedDisplayOrphans = ChkShowOrphans.IsChecked == true;
        s.FilterShowProtected = ChkShowProtected.IsChecked == true;
        s.FilterShowSystemComponents = ChkShowSystem.IsChecked == true;
        s.FilterShowUpdates = ChkShowUpdates.IsChecked == true;
        s.FilterShowTweaks = ChkShowTweaks.IsChecked == true;
    }

    private void SidebarToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized || _syncingUi) return;
        var s = _vm.Settings;
        _useCheckboxSelection = SwCheckboxes.IsOn;
        s.UninstallerListUseCheckboxes = SwCheckboxes.IsOn;
        s.UninstallerListUseGroups = SwGroups.IsOn;
        s.AdvancedHighlightSpecial = SwHighlight.IsOn;
        s.AdvancedTestCertificates = SwTestCerts.IsOn;
        s.AdvancedTestInvalid = SwTestInvalid.IsOn;
        SyncAllState();
    }

    // --- Advanced Filter Editor Handlers ---
    private void AdvancedRulesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _syncingRulesList) return;
        _vm.AdvancedFilterEditor.SelectedRule = AdvancedRulesList.SelectedItem as FilterRuleItem;
        SyncRuleEditor();
    }

    private void RuleField_Changed(object sender, TextChangedEventArgs e) => ApplyCurrentRuleEdits();
    private void RuleCombo_Changed(object sender, SelectionChangedEventArgs e) => ApplyCurrentRuleEdits();
    private void RuleCheck_Click(object sender, RoutedEventArgs e) => ApplyCurrentRuleEdits();

    private void ApplyCurrentRuleEdits()
    {
        if (!_isInitialized || _syncingRuleEditor) return;
        var rule = _vm.AdvancedFilterEditor.SelectedRule;
        if (rule == null) return;

        rule.Name = RuleNameBox.Text;
        rule.FilterText = RuleTextBox.Text;
        if (RuleMethodCombo.SelectedItem is ComparisonMethodOption option)
            rule.ComparisonMethod = option.Value;
        rule.Exclude = RuleExcludeCheck.IsChecked == true;
        rule.InvertResults = RuleInvertCheck.IsChecked == true;
        _vm.AdvancedFilterEditor.ApplyRuleEdits(rule);
    }

    private void SwitchAdvancedFilter_Click(object sender, RoutedEventArgs e) => _vm.SwitchToAdvancedFilteringCommand.Execute(null);
    private void CloseAdvancedFilter_Click(object sender, RoutedEventArgs e) => _vm.AdvancedFilterEditor.CloseAdvancedFilteringCommand.Execute(null);
    private void OpenBcul_Click(object sender, RoutedEventArgs e) => _vm.AdvancedFilterEditor.OpenListCommand.Execute(null);
    private void SaveBcul_Click(object sender, RoutedEventArgs e) => _vm.AdvancedFilterEditor.SaveListCommand.Execute(null);
    private void SaveAsBcul_Click(object sender, RoutedEventArgs e) => _vm.AdvancedFilterEditor.SaveListAsCommand.Execute(null);
    private void SetDefaultBcul_Click(object sender, RoutedEventArgs e) => _vm.AdvancedFilterEditor.SetAsDefaultListCommand.Execute(null);
    private void DeleteDefaultBcul_Click(object sender, RoutedEventArgs e) => _vm.AdvancedFilterEditor.DeleteDefaultListCommand.Execute(null);
    private void AddIncludeRule_Click(object sender, RoutedEventArgs e) => _vm.AdvancedFilterEditor.AddRuleCommand.Execute(false);
    private void AddExcludeRule_Click(object sender, RoutedEventArgs e) => _vm.AdvancedFilterEditor.AddRuleCommand.Execute(true);
    private void RemoveRule_Click(object sender, RoutedEventArgs e) => _vm.AdvancedFilterEditor.RemoveSelectedRuleCommand.Execute(null);
    private void CtxFilterInclude_Click(object sender, RoutedEventArgs e) => _vm.AddSelectedToAdvancedFilterCommand.Execute(false);
    private void CtxFilterExclude_Click(object sender, RoutedEventArgs e) => _vm.AddSelectedToAdvancedFilterCommand.Execute(true);

    // --- Menu, Toolbar & Context Menu Click Handlers ---
    private void Refresh_Click(object sender, RoutedEventArgs e) => _vm.RefreshApplicationsCommand.Execute(null);
    private void ExportXml_Click(object sender, RoutedEventArgs e) => _vm.ExportSelectedXmlCommand.Execute(null);
    private void ExportBat_Click(object sender, RoutedEventArgs e) => _vm.ExportBatchScriptCommand.Execute(null);
    private void ExportPs1_Click(object sender, RoutedEventArgs e) => _vm.ExportStoreAppsPowerShellCommand.Execute(null);
    private void Exit_Click(object sender, RoutedEventArgs e) => _vm.ExitApplicationCommand.Execute(null);

    private void Legend_Click(object sender, RoutedEventArgs e)
    {
        if (LegendFlyout.IsOpen)
            LegendFlyout.Hide();
        else
            LegendFlyout.ShowAt(LegendButton);
    }

    private void LegendFlyout_Opened(object? sender, object e)
    {
        LegendControl.RefreshLocalizedText();
        Helpers.FlyoutBackdropHelper.StripHaloFromAncestors(LegendControl);
    }
    private void ToggleToolbar_Click(object sender, RoutedEventArgs e) { _vm.Settings.ToolbarsShowToolbar = MenuShowToolbar.IsChecked; SyncAllState(); }
    private void ToggleSidebar_Click(object sender, RoutedEventArgs e) { _vm.Settings.ToolbarsShowSettings = MenuShowSidebar.IsChecked; SyncAllState(); }
    private void ToggleTreeMap_Click(object sender, RoutedEventArgs e) { _vm.Settings.ShowTreeMap = MenuShowTreeMap.IsChecked; SyncAllState(); }
    private void ToggleStatusbar_Click(object sender, RoutedEventArgs e) { _vm.Settings.ToolbarsShowStatusbar = MenuShowStatusbar.IsChecked; SyncAllState(); }
    private void ToggleCheckboxes_Click(object sender, RoutedEventArgs e)
    {
        _useCheckboxSelection = MenuCheckboxes.IsChecked;
        _vm.Settings.UninstallerListUseCheckboxes = MenuCheckboxes.IsChecked;
        SyncAllState();
    }
    private void ToggleGroups_Click(object sender, RoutedEventArgs e) { _vm.Settings.UninstallerListUseGroups = MenuGroups.IsChecked; SyncAllState(); }
    private void OpenAppearanceSettings_Click(object sender, RoutedEventArgs e) => _vm.OpenSettingsCommand.Execute(null);

    private void FocusSearch_Click(object sender, RoutedEventArgs e) => _vm.FocusSearchCommand.Execute(null);
    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: string tag } && Enum.TryParse<FilterPreset>(tag, out var preset))
            _vm.ApplyFilterPresetCommand.Execute(preset);
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _vm.UninstallSelectedCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[MainPage.Uninstall_Click] " + ex);
        }
    }
    private void QuietUninstall_Click(object sender, RoutedEventArgs e) => _vm.QuietUninstallSelectedCommand.Execute(null);
    private void ManualUninstall_Click(object sender, RoutedEventArgs e) => _vm.ManualUninstallSelectedCommand.Execute(null);
    private void Modify_Click(object sender, RoutedEventArgs e) => _vm.ModifySelectedCommand.Execute(null);
    private void MsiModify_Click(object sender, RoutedEventArgs e) => _vm.MsiInstallModifyCommand.Execute(null);
    private void MsiUninstall_Click(object sender, RoutedEventArgs e) => _vm.MsiUninstallCommand.Execute(null);
    private void MsiQuiet_Click(object sender, RoutedEventArgs e) => _vm.MsiQuietUninstallCommand.Execute(null);

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        AppsTableView.SelectAll();
        _vm.SelectAllCommand.Execute(null);
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        AppsTableView.SelectedItems.Clear();
        _vm.SelectNoneCommand.Execute(null);
    }

    private void InvertSelection_Click(object sender, RoutedEventArgs e)
    {
        _vm.InvertSelectionCommand.Execute(null);
        ApplyTreeMapSelectionToTable(_vm.SelectedApplications.ToList());
    }

    private void OpenInstallLoc_Click(object sender, RoutedEventArgs e) => _vm.OpenInstallLocationsCommand.Execute(null);
    private void OpenUninstLoc_Click(object sender, RoutedEventArgs e) => _vm.OpenUninstallerLocationsCommand.Execute(null);
    private void OpenInstallSrc_Click(object sender, RoutedEventArgs e) => _vm.OpenInstallSourcesCommand.Execute(null);
    private void OpenAboutUrl_Click(object sender, RoutedEventArgs e) => _vm.OpenAboutUrlsCommand.Execute(null);

    private void SearchOnline_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: string tag } && Enum.TryParse<OnlineSearchEngine>(tag, out var engine))
            _vm.SearchOnlineCommand.Execute(engine);
    }

    private void Properties_Click(object sender, RoutedEventArgs e) => _vm.OpenPropertiesCommand.Execute(null);
    private void Rename_Click(object sender, RoutedEventArgs e) => _vm.RenameSelectedCommand.Execute(null);
    private void EditNote_Click(object sender, RoutedEventArgs e) => _vm.EditCustomNoteCommand.Execute(null);
    private void DisableAutostart_Click(object sender, RoutedEventArgs e) => _vm.DisableAutostartSelectedCommand.Execute(null);
    private void DeleteRegistry_Click(object sender, RoutedEventArgs e) => _vm.DeleteRegistryEntriesCommand.Execute(null);
    private void BackupRegistry_Click(object sender, RoutedEventArgs e) => _vm.BackupRegistrySelectedCommand.Execute(null);
    private void OpenRegedit_Click(object sender, RoutedEventArgs e) => _vm.OpenInRegeditCommand.Execute(null);

    private void TakeOwnership_Click(object sender, RoutedEventArgs e)
    {
        var dirs = _vm.GetSelectedOwnershipDirectories();
        foreach (var dir in dirs)
            _vm.TakeOwnershipCommand.Execute(dir);
    }

    private void CopyFullInfo_Click(object sender, RoutedEventArgs e) => _vm.CopyFullInfoCommand.Execute(null);
    private void CopyNames_Click(object sender, RoutedEventArgs e) => _vm.CopyNamesCommand.Execute(null);
    private void CopyGuids_Click(object sender, RoutedEventArgs e) => _vm.CopyGuidsCommand.Execute(null);
    private void CopyRegPaths_Click(object sender, RoutedEventArgs e) => _vm.CopyRegistryPathsCommand.Execute(null);
    private void CopyUninstallStrings_Click(object sender, RoutedEventArgs e) => _vm.CopyUninstallStringsCommand.Execute(null);
    private void AdvancedCopy_Click(object sender, RoutedEventArgs e) => _vm.OpenAdvancedClipboardCopyCommand.Execute(null);

    private void StartupManager_Click(object sender, RoutedEventArgs e) => _vm.OpenStartupManagerCommand.Execute(null);
    private void CleanProgramFiles_Click(object sender, RoutedEventArgs e) => _vm.CleanUpProgramFilesCommand.Execute(null);
    private void TargetWindow_Click(object sender, RoutedEventArgs e) => _vm.OpenTargetWindowCommand.Execute(null);
    private void UninstallFromDir_Click(object sender, RoutedEventArgs e) => _vm.UninstallFromDirectoryCommand.Execute(null);
    private void Troubleshooter_Click(object sender, RoutedEventArgs e) => _vm.OpenTroubleshooterCommand.Execute(null);
    private void DiskCleanup_Click(object sender, RoutedEventArgs e) => _vm.StartDiskCleanupCommand.Execute(null);
    private void InstallNet35_Click(object sender, RoutedEventArgs e) => _vm.InstallNet35Command.Execute(null);
    private void CreateRestorePoint_Click(object sender, RoutedEventArgs e) => _vm.CreateSystemRestorePointCommand.Execute(null);
    private void ProgramsAndFeatures_Click(object sender, RoutedEventArgs e) => _vm.OpenProgramsAndFeaturesCommand.Execute(null);
    private void SystemRestoreUi_Click(object sender, RoutedEventArgs e) => _vm.OpenSystemRestoreUiCommand.Execute(null);
    private void Settings_Click(object sender, RoutedEventArgs e) => _vm.OpenSettingsCommand.Execute(null);

    private void Help_Click(object sender, RoutedEventArgs e) => _vm.OpenHelpCommand.Execute(null);
    private void FirstStart_Click(object sender, RoutedEventArgs e) => _vm.RunFirstStartWizardCommand.Execute(null);
    private void CheckUpdates_Click(object sender, RoutedEventArgs e) => _vm.CheckForUpdatesCommand.Execute(null);
    private void Feedback_Click(object sender, RoutedEventArgs e) => _vm.OpenFeedbackCommand.Execute(null);
    private void ResetSettings_Click(object sender, RoutedEventArgs e) => _vm.ResetSettingsCommand.Execute(null);
    private void SelfUninstall_Click(object sender, RoutedEventArgs e) => _vm.SelfUninstallCommand.Execute(null);
    private void DebugWindow_Click(object sender, RoutedEventArgs e) => _vm.OpenDebugWindowCommand.Execute(null);
    private void About_Click(object sender, RoutedEventArgs e) => _vm.OpenAboutCommand.Execute(null);

    // --- 13 Keyboard Accelerators ---
    private void Accel_Refresh(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { _vm.RefreshApplicationsCommand.Execute(null); args.Handled = true; }
    private void Accel_OpenList(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { _vm.AdvancedFilterEditor.OpenListCommand.Execute(null); args.Handled = true; }
    private void Accel_FocusSearch(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { _vm.FocusSearchCommand.Execute(null); args.Handled = true; }
    private void Accel_Uninstall(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { if (_vm.HasSelection) _vm.UninstallSelectedCommand.Execute(null); args.Handled = true; }
    private void Accel_QuietUninstall(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { if (_vm.HasSelection) _vm.QuietUninstallSelectedCommand.Execute(null); args.Handled = true; }
    private void Accel_ManualUninstall(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { if (_vm.HasSelection) _vm.ManualUninstallSelectedCommand.Execute(null); args.Handled = true; }
    private void Accel_CopyFullInfo(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { if (_vm.HasSelection) _vm.CopyFullInfoCommand.Execute(null); args.Handled = true; }
    private void Accel_Properties(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { if (_vm.HasSelection) _vm.OpenPropertiesCommand.Execute(null); args.Handled = true; }
    private void Accel_BackupRegistry(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { if (_vm.HasSelection) _vm.BackupRegistrySelectedCommand.Execute(null); args.Handled = true; }
    private void Accel_OpenRegedit(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { if (_vm.CanOpenInRegedit) _vm.OpenInRegeditCommand.Execute(null); args.Handled = true; }
    private void Accel_Settings(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { _vm.OpenSettingsCommand.Execute(null); args.Handled = true; }
    private void Accel_Rename(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { if (_vm.HasSingleSelection) _vm.RenameSelectedCommand.Execute(null); args.Handled = true; }
}
