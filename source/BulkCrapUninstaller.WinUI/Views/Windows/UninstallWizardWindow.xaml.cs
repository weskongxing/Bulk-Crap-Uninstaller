using System.ComponentModel;
using System.Globalization;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.ViewModels;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Views.Windows;

public sealed partial class UninstallWizardWindow : Window
{
    private readonly UninstallWizardViewModel _vm;
    private readonly ILocalizationService? _localizationService;
    private bool _syncingControls = true;
    private bool _isClosed;

    public UninstallWizardViewModel ViewModel => _vm;

    public UninstallWizardWindow(UninstallWizardViewModel viewModel, ILocalizationService? localizationService = null)
    {
        _vm = viewModel;
        _localizationService = localizationService;
        InitializeComponent();

        Win32Interop.ApplyAppIcon(this);
        TitleBarHelper.Configure(this, AppTitleBar, tall: false);

        var appWindow = Win32Interop.GetAppWindow(this);
        appWindow.Resize(new SizeInt32(780, 620));

        RelatedAppsList.ItemsSource = _vm.RelatedApps;
        QueueList.ItemsSource = _vm.TaskEntries;
        ProcessesList.ItemsSource = _vm.RunningProcesses;

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.WizardFinished += OnWizardFinished;
        if (_localizationService != null)
            _localizationService.CultureChanged += OnCultureChanged;
        Closed += OnWindowClosed;

        LoadSettingsControls();
        SyncStepView();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(SyncStepView);
    }

    private void OnWizardFinished(object? sender, bool completed)
    {
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_isClosed)
                Close();
        });
    }

    private void OnCultureChanged(object? sender, CultureInfo culture)
    {
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosed) return;
            _vm.RefreshLocalizedText();
            SyncStepView();
        });
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.WizardFinished -= OnWizardFinished;
        if (_localizationService != null)
            _localizationService.CultureChanged -= OnCultureChanged;
    }

    private void LoadSettingsControls()
    {
        _syncingControls = true;
        try
        {
            var s = _vm.Settings;
            ConcurrencyToggle.IsOn = s.UninstallConcurrency;
            MaxConcurrentBox.Value = Math.Clamp(s.UninstallConcurrentMaxCount, 1, 16);
            OneLoudToggle.IsOn = s.UninstallConcurrentOneLoud;
            PreventShutdownToggle.IsOn = s.UninstallPreventShutdown;
            QuietRetryToggle.IsOn = s.QuietRetryFailedOnce;
            QuietAutomatizationToggle.IsOn = s.QuietAutomatization;
            SimulateToggle.IsOn = s.AdvancedSimulate;
        }
        finally
        {
            _syncingControls = false;
        }
    }

    private void SyncStepView()
    {
        if (_isClosed) return;

        Step0Panel.Visibility = _vm.CurrentStep == 0 ? Visibility.Visible : Visibility.Collapsed;
        Step1Panel.Visibility = _vm.CurrentStep == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step2Panel.Visibility = _vm.CurrentStep == 2 ? Visibility.Visible : Visibility.Collapsed;
        Step3Panel.Visibility = _vm.CurrentStep == 3 ? Visibility.Visible : Visibility.Collapsed;
        Step4Panel.Visibility = _vm.CurrentStep == 4 ? Visibility.Visible : Visibility.Collapsed;

        StepBadgeText.Text = string.IsNullOrWhiteSpace(_vm.StepBadgeText)
            ? string.Format(UiLocalizer.T("UI.Wizard.StepBadgeFormat", "Step {0} / {1}"), _vm.CurrentStep + 1, UninstallWizardViewModel.TotalSteps)
            : _vm.StepBadgeText;

        StepTitleText.Text = string.IsNullOrWhiteSpace(_vm.StepTitle)
            ? UiLocalizer.T($"UI.Wizard.Step{_vm.CurrentStep}Title", "Confirm Applications")
            : _vm.StepTitle;

        StepSubtitleText.Text = string.IsNullOrWhiteSpace(_vm.StepSubtitle)
            ? UiLocalizer.T($"UI.Wizard.Step{_vm.CurrentStep}Subtitle", string.Empty)
            : _vm.StepSubtitle;

        BusyPanel.Visibility = _vm.IsBusy ? Visibility.Visible : Visibility.Collapsed;
        BusyRing.IsActive = _vm.IsBusy;
        BusyText.Text = string.IsNullOrWhiteSpace(_vm.BusyMessage)
            ? UiLocalizer.T("UI.Common.PleaseWait", "Please wait...")
            : _vm.BusyMessage;

        BackButton.IsEnabled = _vm.CanGoBack && !_vm.IsBusy;
        NextOrBeginButton.IsEnabled = _vm.CanProceed;
        NextOrBeginButton.Content = string.IsNullOrWhiteSpace(_vm.NextOrBeginButtonText)
            ? (_vm.IsFinalStep
                ? UiLocalizer.T("UI.Wizard.BeginUninstall", "Begin Uninstallation")
                : UiLocalizer.T("UI.Common.Next", "Next"))
            : _vm.NextOrBeginButtonText;

        // Step 0 empty state vs list
        RelatedFoundInfoBar.Visibility = _vm.HasRelatedApps ? Visibility.Visible : Visibility.Collapsed;
        RelatedAppsList.Visibility = _vm.HasRelatedApps ? Visibility.Visible : Visibility.Collapsed;
        NoRelatedInfoBar.Visibility = _vm.HasRelatedApps ? Visibility.Collapsed : Visibility.Visible;
        NoRelatedInfoBar.Message = _vm.NoRelatedAppsMessage;

        // Step 2 empty state vs list
        ProcessesFoundInfoBar.Visibility = _vm.HasRunningProcesses ? Visibility.Visible : Visibility.Collapsed;
        ProcessesList.Visibility = _vm.HasRunningProcesses ? Visibility.Visible : Visibility.Collapsed;
        NoProcessesInfoBar.Visibility = _vm.HasRunningProcesses ? Visibility.Collapsed : Visibility.Visible;
        NoProcessesInfoBar.Message = _vm.NoRunningProcessesMessage;

        if (_vm.CurrentStep == 4)
        {
            SumApps.Text = _vm.SummaryAppNames;
            SumSize.Text = _vm.SummaryTotalSize;
            SumQuiet.Text = _vm.SummaryWillBeSilent;
            SumConcurrent.Text = _vm.SummaryConcurrentEnabled;
            SumInUse.Text = _vm.SummaryFilesStillUsed;
            SumRestore.Text = _vm.SummaryRestorePoint;
            SumOther.Text = _vm.SummaryOther;
            SimulateWarningBar.IsOpen = _vm.Settings.AdvancedSimulate;
        }
    }

    private void SettingsToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        var s = _vm.Settings;
        s.UninstallConcurrency = ConcurrencyToggle.IsOn;
        s.UninstallConcurrentOneLoud = OneLoudToggle.IsOn;
        s.UninstallPreventShutdown = PreventShutdownToggle.IsOn;
        s.QuietRetryFailedOnce = QuietRetryToggle.IsOn;
        s.QuietAutomatization = QuietAutomatizationToggle.IsOn;
        s.AdvancedSimulate = SimulateToggle.IsOn;
    }

    private void MaxConcurrentBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_syncingControls || double.IsNaN(args.NewValue)) return;
        _vm.Settings.UninstallConcurrentMaxCount = Math.Clamp((int)args.NewValue, 1, 16);
    }

    private void CloseProcButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn)
            btn.Content = UiLocalizer.T("UI.RunningProc.Close", "Close");
    }

    private void KillProcButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn)
            btn.Content = UiLocalizer.T("UI.RunningProc.Kill", "Kill");
    }

    private void CloseProc_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: RunningProcessItem proc })
            _vm.CloseProcessCommand.Execute(proc);
    }

    private void KillProc_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: RunningProcessItem proc })
            _vm.KillProcessCommand.Execute(proc);
    }

    private void QueueCheckBox_Click(object sender, RoutedEventArgs e) => _vm.NotifyTaskSelectionChanged();
    private void RefreshProcs_Click(object sender, RoutedEventArgs e) => _vm.RefreshRunningProcessesCommand.Execute(null);
    private void Back_Click(object sender, RoutedEventArgs e) => _vm.GoPreviousCommand.Execute(null);
    private void Cancel_Click(object sender, RoutedEventArgs e) => _vm.CancelCommand.Execute(null);

    private void NextOrBegin_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsFinalStep)
            _vm.BeginUninstallCommand.Execute(null);
        else
            _vm.GoNextCommand.Execute(null);
    }
}
