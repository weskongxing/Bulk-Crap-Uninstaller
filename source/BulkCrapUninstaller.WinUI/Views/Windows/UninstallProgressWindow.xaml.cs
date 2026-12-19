using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.ViewModels;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UninstallTools.Uninstaller;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Views.Windows;

public sealed class UninstallProgressRowSnapshot
{
    public UninstallProgressRowSnapshot(BulkUninstallItemModel source)
    {
        Source = source;
        DisplayName = source.DisplayName;
        ErrorMessage = source.ErrorMessage;
        IsSilentText = source.IsSilentText;
        Status = source.Status;
        StatusText = source.StatusText;
    }

    public BulkUninstallItemModel Source { get; }
    public string DisplayName { get; }
    public string? ErrorMessage { get; }
    public string IsSilentText { get; }
    public UninstallStatus Status { get; }
    public string StatusText { get; }
}

public sealed partial class UninstallProgressWindow : Window
{
    private readonly UninstallProgressViewModel _vm;
    private bool _isInitialized;
    private bool _isClosed;
    private bool _allowDirectClose;
    private bool _syncingSelection;

    public UninstallProgressViewModel ViewModel => _vm;

    public UninstallProgressWindow(UninstallProgressViewModel viewModel)
    {
        _vm = viewModel;
        InitializeComponent();
        _isInitialized = true;

        Win32Interop.ApplyAppIcon(this);
        TitleBarHelper.Configure(this, AppTitleBar, tall: false);

        var appWindow = Win32Interop.GetAppWindow(this);
        appWindow.Resize(new SizeInt32(760, 560));
        appWindow.Closing += OnAppWindowClosing;

        _vm.SetUiDispatcher(action =>
        {
            if (_isClosed) return;
            if (DispatcherQueue.HasThreadAccess)
                action();
            else
                DispatcherQueue.TryEnqueue(() => { if (!_isClosed) action(); });
        });
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.CloseRequested += OnCloseRequested;

        Closed += OnWindowClosed;
        SyncUi();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(SyncUi);
    }

    private void OnCloseRequested(object? sender, EventArgs e)
    {
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosed) return;
            _allowDirectClose = true;
            Close();
        });
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.CloseRequested -= OnCloseRequested;
        _vm.Dispose();
    }

    private void SyncUi()
    {
        if (_isClosed) return;

        // Bind immutable UI-thread row snapshots so background BulkUninstallTask status updates
        // never raise INotifyPropertyChanged onto WinUI bindings from a worker thread (0x8001010E).
        _syncingSelection = true;
        try
        {
            var selectedModels = new HashSet<BulkUninstallItemModel>(_vm.SelectedItems);
            var snapshots = _vm.Items.ToList().Select(m => new UninstallProgressRowSnapshot(m)).ToList();
            QueueListView.ItemsSource = snapshots;
            if (selectedModels.Count > 0)
            {
                foreach (var row in snapshots)
                {
                    if (selectedModels.Contains(row.Source))
                        QueueListView.SelectedItems.Add(row);
                }
            }
        }
        finally
        {
            _syncingSelection = false;
        }

        StatusSummaryText.Text = string.IsNullOrWhiteSpace(_vm.StatusText)
            ? UiLocalizer.T("UI.Progress.Starting", "Starting...")
            : _vm.StatusText;
        OverallProgressBar.Maximum = Math.Max(1, _vm.ProgressMaximum);
        OverallProgressBar.Value = Math.Clamp(_vm.ProgressValue, 0, Math.Max(1, _vm.ProgressMaximum));
        ProgressCountText.Text = $"{_vm.ProgressValue} / {_vm.ProgressMaximum}";

        PreventSleepCheckBox.IsChecked = _vm.PreventSleepOrShutdown;
        SleepWhenDoneCheckBox.IsChecked = _vm.SleepWhenFinished;
        SleepWhenDoneCheckBox.IsEnabled = _vm.CanToggleSleepWhenFinished;

        WalkAwayBar.IsOpen = _vm.CanWalkAway && !_vm.IsFinished;

        var showSleepCountdown = _vm.IsFinished && _vm.SleepWhenFinished && !_vm.IsAborted;
        SleepCountdownBar.IsOpen = showSleepCountdown;
        if (showSleepCountdown)
        {
            SleepCountdownBar.Message = $"{UiLocalizer.T("UI.Progress.SleepCountdownTitle", "Putting PC to sleep soon")} ({_vm.SleepCountdownRemaining}s)";
        }

        ForceLoudBtn.IsEnabled = _vm.CanForceRunLoud;
        SkipBtn.IsEnabled = _vm.CanSkip;
        TerminateBtn.IsEnabled = _vm.CanTerminate;
        ManualBtn.IsEnabled = _vm.CanManualUninstall;
        OpenFolderBtn.IsEnabled = _vm.CanOpenFolder;
        PropertiesBtn.IsEnabled = _vm.CanViewProperties;

        CloseOrAbortButton.IsEnabled = _vm.CanClose;
        CloseOrAbortButton.Content = _vm.IsFinished || _vm.IsAborted
            ? UiLocalizer.T("UI.Common.Close", "Close")
            : UiLocalizer.T("UI.Common.Abort", "Abort");
    }

    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowDirectClose || _vm.IsFinished || _vm.IsAborted)
            return;

        args.Cancel = true;
        if (await _vm.CanCloseWindowAsync())
        {
            _allowDirectClose = true;
            DispatcherQueue.TryEnqueue(Close);
        }
    }

    private void SyncCommandButtons()
    {
        ForceLoudBtn.IsEnabled = _vm.CanForceRunLoud;
        SkipBtn.IsEnabled = _vm.CanSkip;
        TerminateBtn.IsEnabled = _vm.CanTerminate;
        ManualBtn.IsEnabled = _vm.CanManualUninstall;
        OpenFolderBtn.IsEnabled = _vm.CanOpenFolder;
        PropertiesBtn.IsEnabled = _vm.CanViewProperties;

        CloseOrAbortButton.IsEnabled = _vm.CanClose;
        CloseOrAbortButton.Content = _vm.IsFinished || _vm.IsAborted
            ? UiLocalizer.T("UI.Common.Close", "Close")
            : UiLocalizer.T("UI.Common.Abort", "Abort");
    }

    private void QueueListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _syncingSelection) return;
        var selected = QueueListView.SelectedItems
            .OfType<UninstallProgressRowSnapshot>()
            .Select(r => r.Source)
            .ToList();
        _vm.UpdateSelection(selected);
        SyncCommandButtons();
    }

    private void ForceLoud_Click(object sender, RoutedEventArgs e) => _vm.ForceRunLoudCommand.Execute(null);
    private void Skip_Click(object sender, RoutedEventArgs e) => _vm.SkipSelectedCommand.Execute(null);
    private void Terminate_Click(object sender, RoutedEventArgs e) => _vm.TerminateSelectedCommand.Execute(null);
    private void Manual_Click(object sender, RoutedEventArgs e) => _vm.ManualUninstallSelectedCommand.Execute(null);
    private void OpenFolder_Click(object sender, RoutedEventArgs e) => _vm.OpenInstallFoldersCommand.Execute(null);
    private void Properties_Click(object sender, RoutedEventArgs e) => _vm.OpenPropertiesCommand.Execute(null);
    private void ConcurrencySettings_Click(object sender, RoutedEventArgs e) => _vm.OpenConcurrencySettingsCommand.Execute(null);

    private void PreventSleep_Click(object sender, RoutedEventArgs e)
        => _vm.PreventSleepOrShutdown = PreventSleepCheckBox.IsChecked == true;

    private void SleepWhenDone_Click(object sender, RoutedEventArgs e)
        => _vm.SleepWhenFinished = SleepWhenDoneCheckBox.IsChecked == true;

    private void CancelSleep_Click(object sender, RoutedEventArgs e)
    {
        _vm.SleepWhenFinished = false;
        SyncUi();
    }

    private void CloseOrAbort_Click(object sender, RoutedEventArgs e)
        => _vm.RequestCloseOrCancelCommand.Execute(null);
}
