using System.ComponentModel;
using System.Globalization;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.ViewModels;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Views.Windows;

public sealed partial class FirstStartWindow : Window
{
    private readonly FirstStartViewModel _vm;
    private readonly ILocalizationService _localizationService;
    private string _lastAppliedLanguageCode = string.Empty;
    private bool _syncing = true;
    private bool _isClosed;

    public FirstStartViewModel ViewModel => _vm;
    public bool OpenSettingsRequested { get; private set; }

    public FirstStartWindow(FirstStartViewModel viewModel, ILocalizationService localizationService, bool canCancel)
    {
        _vm = viewModel;
        _localizationService = localizationService;
        _vm.CanCancel = canCancel;
        InitializeComponent();

        Win32Interop.ApplyAppIcon(this);
        TitleBarHelper.Configure(this, AppTitleBar, tall: false);

        var appWindow = Win32Interop.GetAppWindow(this);
        appWindow.Resize(new SizeInt32(680, 500));

        LoadControls();
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.Completed += OnCompleted;
        _localizationService.CultureChanged += OnCultureChanged;
        Closed += OnWindowClosed;

        _vm.RefreshLocalizedText();
        SyncPage();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(SyncPage);
    }

    private void OnCultureChanged(object? sender, CultureInfo culture)
    {
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosed) return;
            _vm.RefreshLocalizedText();
            RefreshLanguageComboSelection();
            UiLocalizer.ApplyToWindow(this);
            SyncPage();
        });
    }

    private void OnCompleted(object? sender, bool openSettings)
    {
        OpenSettingsRequested = openSettings;
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_isClosed) Close();
        });
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.Completed -= OnCompleted;
        _localizationService.CultureChanged -= OnCultureChanged;
        _vm.Dispose();
    }

    private void RefreshLanguageComboSelection()
    {
        _syncing = true;
        try
        {
            var selected = _vm.SelectedLanguage;
            _lastAppliedLanguageCode = selected?.Code ?? string.Empty;
            LanguageCombo.ItemsSource = _vm.AvailableLanguages;
            LanguageCombo.SelectedItem = selected;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void LoadControls()
    {
        _syncing = true;
        try
        {
            var s = _vm.Settings;
            var selected = _vm.SelectedLanguage;
            _lastAppliedLanguageCode = selected?.Code ?? string.Empty;
            LanguageCombo.ItemsSource = _vm.AvailableLanguages;
            LanguageCombo.SelectedItem = selected;

            CheckboxesToggle.IsOn = s.UninstallerListUseCheckboxes;
            GroupsToggle.IsOn = s.UninstallerListUseGroups;
            TreeMapToggle.IsOn = s.ShowTreeMap;
            HighlightToggle.IsOn = s.AdvancedHighlightSpecial;

            ShowProtectedToggle.IsOn = s.FilterShowProtected;
            ShowSystemCompToggle.IsOn = s.FilterShowSystemComponents;
            HideMicrosoftToggle.IsOn = s.FilterHideMicrosoft;

            TestCertsToggle.IsOn = s.AdvancedTestCertificates;
            TestInvalidToggle.IsOn = s.AdvancedTestInvalid;
            DisplayOrphansToggle.IsOn = s.AdvancedDisplayOrphans;
            ShowStoreAppsToggle.IsOn = s.FilterShowStoreApps;

            CheckUpdatesToggle.IsOn = s.MiscCheckForUpdates;
            SendStatsToggle.IsOn = s.MiscSendStatistics;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SyncPage()
    {
        if (_isClosed) return;

        Page0.Visibility = _vm.CurrentPage == 0 ? Visibility.Visible : Visibility.Collapsed;
        Page1.Visibility = _vm.CurrentPage == 1 ? Visibility.Visible : Visibility.Collapsed;
        Page2.Visibility = _vm.CurrentPage == 2 ? Visibility.Visible : Visibility.Collapsed;
        Page3.Visibility = _vm.CurrentPage == 3 ? Visibility.Visible : Visibility.Collapsed;
        Page4.Visibility = _vm.CurrentPage == 4 ? Visibility.Visible : Visibility.Collapsed;
        Page5.Visibility = _vm.CurrentPage == 5 ? Visibility.Visible : Visibility.Collapsed;

        ProgressBadgeText.Text = string.IsNullOrWhiteSpace(_vm.PageProgressText)
            ? _vm.ProgressText
            : _vm.PageProgressText;
        CancelButton.Visibility = _vm.CanCancel ? Visibility.Visible : Visibility.Collapsed;
        BackButton.IsEnabled = _vm.CanGoBack;
        NextOrFinishButton.Content = string.IsNullOrWhiteSpace(_vm.NextOrFinishButtonText)
            ? (_vm.IsFinalPage ? UiLocalizer.T("UI.Common.Finish", "Finish") : UiLocalizer.T("UI.Common.Next", "Next"))
            : _vm.NextOrFinishButtonText;

        PageTitleText.Text = string.IsNullOrWhiteSpace(_vm.PageTitle)
            ? UiLocalizer.T($"UI.FirstStart.Page{_vm.CurrentPage}Title", "Welcome to Fluent Uninstaller")
            : _vm.PageTitle;
        PageSubtitleText.Text = string.IsNullOrWhiteSpace(_vm.PageSubtitle)
            ? UiLocalizer.T($"UI.FirstStart.Page{_vm.CurrentPage}Subtitle", string.Empty)
            : _vm.PageSubtitle;
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (LanguageCombo.SelectedItem is LanguageOption opt)
        {
            var code = opt.Code ?? string.Empty;
            if (string.Equals(code, _lastAppliedLanguageCode, StringComparison.OrdinalIgnoreCase))
                return;

            _lastAppliedLanguageCode = code;
            _vm.ApplySelectedLanguage(opt);
            RefreshLanguageComboSelection();
            UiLocalizer.ApplyToWindow(this);
            SyncPage();
        }
    }

    private void PrefToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        var s = _vm.Settings;
        s.UninstallerListUseCheckboxes = CheckboxesToggle.IsOn;
        s.UninstallerListUseGroups = GroupsToggle.IsOn;
        s.ShowTreeMap = TreeMapToggle.IsOn;
        s.AdvancedHighlightSpecial = HighlightToggle.IsOn;
        s.FilterShowProtected = ShowProtectedToggle.IsOn;
        s.FilterShowSystemComponents = ShowSystemCompToggle.IsOn;
        s.FilterHideMicrosoft = HideMicrosoftToggle.IsOn;
        s.AdvancedTestCertificates = TestCertsToggle.IsOn;
        s.AdvancedTestInvalid = TestInvalidToggle.IsOn;
        s.AdvancedDisplayOrphans = DisplayOrphansToggle.IsOn;
        s.FilterShowStoreApps = ShowStoreAppsToggle.IsOn;
        s.MiscCheckForUpdates = CheckUpdatesToggle.IsOn;
        s.MiscSendStatistics = SendStatsToggle.IsOn;
    }

    private void OpenSettingsCheck_Click(object sender, RoutedEventArgs e)
        => _vm.OpenSettingsOnFinish = OpenSettingsCheckBox.IsChecked == true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => _vm.CancelCommand.Execute(null);
    private void Back_Click(object sender, RoutedEventArgs e) => _vm.GoPreviousCommand.Execute(null);

    private void NextOrFinish_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsFinalPage)
            _vm.FinishCommand.Execute(null);
        else
            _vm.GoNextCommand.Execute(null);
    }
}
