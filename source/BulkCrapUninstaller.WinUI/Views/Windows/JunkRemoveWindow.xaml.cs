using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.ViewModels;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UninstallTools.Junk.Confidence;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Views.Windows;

public sealed partial class JunkRemoveWindow : Window
{
    private readonly JunkRemoveViewModel _vm;
    private readonly System.Collections.ObjectModel.ObservableCollection<JunkItemModel> _uiItems = new();
    private bool _isInitialized;
    private bool _isClosed;

    public JunkRemoveViewModel ViewModel => _vm;

    public JunkRemoveWindow(JunkRemoveViewModel viewModel)
    {
        _vm = viewModel;
        InitializeComponent();
        _isInitialized = true;

        Win32Interop.ApplyAppIcon(this);
        TitleBarHelper.Configure(this, AppTitleBar, tall: false);

        var appWindow = Win32Interop.GetAppWindow(this);
        appWindow.Resize(new SizeInt32(940, 620));

        JunkListView.ItemsSource = _uiItems;
        _vm.VisibleItems.CollectionChanged += OnVisibleItemsChanged;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.ReviewCompleted += OnReviewCompleted;
        Closed += OnWindowClosed;

        SyncUi();
    }

    private void OnVisibleItemsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(SyncUi);
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(SyncUi);
    }

    private void OnReviewCompleted(object? sender, bool e)
    {
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_isClosed) Close();
        });
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _vm.VisibleItems.CollectionChanged -= OnVisibleItemsChanged;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.ReviewCompleted -= OnReviewCompleted;
    }

    private void SyncUi()
    {
        if (_isClosed) return;
        var snapshot = _vm.VisibleItems.ToList();
        if (_uiItems.Count != snapshot.Count || !_uiItems.SequenceEqual(snapshot))
        {
            _uiItems.Clear();
            foreach (var item in snapshot)
                _uiItems.Add(item);
        }

        HideLowConfidenceCheckBox.Content = string.IsNullOrWhiteSpace(_vm.HideLowConfidenceLabel)
            ? string.Format(UiLocalizer.T("UI.Junk.HideLowConfidenceFormat", "Hide low-confidence items ({0})"), _vm.LowConfidenceCount)
            : _vm.HideLowConfidenceLabel;
        HideLowConfidenceCheckBox.IsChecked = _vm.HideLowConfidence;
        HideLowConfidenceCheckBox.IsEnabled = _vm.CanToggleHideLowConfidence;
        RemoveButton.IsEnabled = !_vm.IsBusy;

        var total = _uiItems.Count;
        var selected = _uiItems.Count(x => x.IsSelected);
        CountSummaryText.Text = string.Format(
            UiLocalizer.T("UI.Junk.StatusFormat", "{0} selected / {1} visible"),
            selected,
            total);
    }

    private void JunkListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        _vm.FocusedItem = JunkListView.SelectedItem as JunkItemModel;
    }

    private void HideLowConfidence_Click(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized) return;
        var hide = HideLowConfidenceCheckBox.IsChecked == true;
        _vm.ToggleHideLowConfidenceCommand.Execute(hide);
    }

    private void SelectConfidence_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: string tag } && Enum.TryParse<ConfidenceLevel>(tag, out var level))
        {
            _vm.SelectUpToConfidenceCommand.Execute(level);
            SyncUi();
        }
    }

    private void UncheckAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _vm.VisibleItems)
            item.IsSelected = false;
        SyncUi();
    }

    private void WhyButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn)
            btn.Content = UiLocalizer.T("UI.Junk.Why", "Why?");
    }

    private void ItemWhy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: JunkItemModel item })
            _vm.ShowDetailsCommand.Execute(item);
    }

    private void Details_Click(object sender, RoutedEventArgs e) => _vm.ShowDetailsCommand.Execute(_vm.FocusedItem);
    private void Open_Click(object sender, RoutedEventArgs e) => _vm.OpenItemCommand.Execute(_vm.FocusedItem);
    private void Copy_Click(object sender, RoutedEventArgs e) => _vm.CopySelectedToClipboardCommand.Execute(null);
    private void Export_Click(object sender, RoutedEventArgs e) => _vm.ExportVisibleListCommand.Execute(null);
    private void Cancel_Click(object sender, RoutedEventArgs e) => _vm.CancelCommand.Execute(null);
    private void Remove_Click(object sender, RoutedEventArgs e) => _vm.AcceptAndRemoveCommand.Execute(null);
}
