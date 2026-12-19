using System.ComponentModel;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.ViewModels;
using BulkCrapUninstaller.WinUI.Helpers;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Views.Windows;

public sealed partial class StartupManagerWindow : Window
{
    private readonly StartupManagerViewModel _vm;
    private readonly CancellationTokenSource _loadCts = new();
    private bool _isInitialized;
    private bool _isClosed;
    private int _itemsSyncQueued;
    private int _stateSyncQueued;

    public StartupManagerViewModel ViewModel => _vm;

    public StartupManagerWindow(StartupManagerViewModel viewModel)
    {
        _vm = viewModel;
        InitializeComponent();
        _isInitialized = true;

        Win32Interop.ApplyAppIcon(this);
        TitleBarHelper.Configure(this, AppTitleBar, tall: false);

        var appWindow = Win32Interop.GetAppWindow(this);
        appWindow.Resize(new SizeInt32(1020, 660));

        _vm.FilteredItemsChanged += OnFilteredItemsChanged;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        Closed += OnWindowClosed;

        SyncState();
        _ = _vm.LoadItemsAsync(_loadCts.Token);
    }

    private void OnFilteredItemsChanged(object? sender, EventArgs e)
    {
        if (_isClosed) return;
        if (Interlocked.Exchange(ref _itemsSyncQueued, 1) == 0)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                Interlocked.Exchange(ref _itemsSyncQueued, 0);
                SyncItems();
            });
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isClosed) return;
        if (Interlocked.Exchange(ref _stateSyncQueued, 1) == 0)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                Interlocked.Exchange(ref _stateSyncQueued, 0);
                SyncState();
            });
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _vm.FilteredItemsChanged -= OnFilteredItemsChanged;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        try
        {
            _loadCts.Cancel();
            _loadCts.Dispose();
        }
        catch
        {
            // Ignore cancellation race on shutdown.
        }
    }

    private void SyncItems()
    {
        if (_isClosed) return;
        var prevSelectedEntries = new HashSet<object>(_vm.SelectedItems.Select(x => (object)x.Entry));
        var snapshot = _vm.CurrentFilteredSnapshot;
        StartupListView.ItemsSource = snapshot;

        if (prevSelectedEntries.Count > 0)
        {
            foreach (var item in snapshot)
            {
                if (prevSelectedEntries.Contains(item.Entry))
                    StartupListView.SelectedItems.Add(item);
            }
        }

        StatusText.Text = string.IsNullOrWhiteSpace(_vm.StatusText)
            ? string.Format(UiLocalizer.T("UI.Startup.StatusCountFormat", "{0} startup item(s) displayed"), snapshot.Count)
            : _vm.StatusText;
    }

    private void SyncState()
    {
        if (_isClosed) return;
        LoadingRing.IsActive = _vm.IsLoading;
        LoadingRing.Visibility = _vm.IsLoading ? Visibility.Visible : Visibility.Collapsed;

        if (!string.IsNullOrWhiteSpace(_vm.StatusText))
        {
            StatusText.Text = _vm.StatusText;
        }

        var hasSel = _vm.HasSelection;
        EnableBtn.IsEnabled = hasSel;
        DisableBtn.IsEnabled = hasSel;
        AllUsersBtn.IsEnabled = _vm.CanToggleAllUsers;
        MoveToRegBtn.IsEnabled = _vm.CanMoveToRegistry;
        RunBtn.IsEnabled = hasSel;
        OpenFileBtn.IsEnabled = hasSel;
        OpenLinkBtn.IsEnabled = hasSel;
        DeleteBtn.IsEnabled = hasSel;
        BackupBtn.IsEnabled = hasSel;
        CopyBtn.IsEnabled = hasSel;
        ExportBtn.IsEnabled = hasSel;
    }

    private void CategorySegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _isClosed) return;
        if (CategorySegmented?.SelectedItem is SegmentedItem { Tag: string tag } &&
            Enum.TryParse<StartupFilterCategory>(tag, out var cat))
        {
            _vm.SelectedCategory = cat;
        }
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (!_isInitialized || _isClosed) return;
        _vm.SearchQuery = sender.Text;
    }

    private void StartupListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _isClosed) return;
        var selected = StartupListView.SelectedItems.OfType<StartupItemModel>().ToList();
        _vm.UpdateSelection(selected);
        SyncState();
    }

    private void Enable_Click(object sender, RoutedEventArgs e) => _vm.EnableSelectedCommand.Execute(null);
    private void Disable_Click(object sender, RoutedEventArgs e) => _vm.DisableSelectedCommand.Execute(null);
    private void AllUsers_Click(object sender, RoutedEventArgs e)
    {
        var target = !_vm.SelectedItems.All(x => x.AllUsers);
        _vm.ToggleAllUsersCommand.Execute(target);
    }
    private void MoveToReg_Click(object sender, RoutedEventArgs e) => _vm.MoveToRegistryCommand.Execute(null);
    private void Run_Click(object sender, RoutedEventArgs e) => _vm.RunCommandCommand.Execute(null);
    private void OpenFile_Click(object sender, RoutedEventArgs e) => _vm.OpenFileLocationCommand.Execute(null);
    private void OpenLink_Click(object sender, RoutedEventArgs e) => _vm.OpenLinkLocationCommand.Execute(null);
    private void Delete_Click(object sender, RoutedEventArgs e) => _vm.DeleteSelectedCommand.Execute(null);
    private void Backup_Click(object sender, RoutedEventArgs e) => _vm.CreateBackupCommand.Execute(null);
    private void Copy_Click(object sender, RoutedEventArgs e) => _vm.CopySelectedCommand.Execute(null);
    private void Export_Click(object sender, RoutedEventArgs e) => _vm.ExportSelectedCommand.Execute(null);
    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = _vm.LoadItemsAsync(_loadCts.Token);
}
