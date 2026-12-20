using System.Globalization;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.Services;
using BulkCrapUninstaller.Application.ViewModels;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UninstallTools.Lists;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Views;

public sealed partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly ISettingsService _settingsService;
    private readonly IAppearanceService _appearanceService;
    private readonly ILocalizationService _localizationService;
    private readonly Services.WindowRegistry _windowRegistry;
    private readonly MainPage _mainPage;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _searchDebounceTimer;
    private List<ComparisonMethodOption> _searchMethodOptions = new();
    private bool _isInitialized;
    private bool _isClosing;
    private bool _syncingSearchOptions;

    public MainWindow(
        MainViewModel viewModel,
        MainPage mainPage,
        ISettingsService settingsService,
        IAppearanceService appearanceService,
        ILocalizationService localizationService,
        Services.WindowRegistry windowRegistry)
    {
        _vm = viewModel;
        _mainPage = mainPage;
        _settingsService = settingsService;
        _appearanceService = appearanceService;
        _localizationService = localizationService;
        _windowRegistry = windowRegistry;

        InitializeComponent();
        _isInitialized = true;

        _searchDebounceTimer = DispatcherQueue.CreateTimer();
        _searchDebounceTimer.Interval = TimeSpan.FromMilliseconds(50);
        _searchDebounceTimer.IsRepeating = false;
        _searchDebounceTimer.Tick += (_, _) =>
        {
            if (!_isClosing)
                _vm.SearchText = GlobalSearchBox.Text;
        };

        Win32Interop.ApplyAppIcon(this);
        TitleBarHelper.Configure(
            this,
            TitleBarContainer,
            RightInsetColumn,
            LeftInsetColumn,
            tall: true,
            GlobalSearchBox,
            SearchFilterButton,
            ThemeToggleButton,
            SettingsButton);

        PageHost.Content = _mainPage;

        Win32Interop.RegisterSizeMoveCallbacks(
            this,
            onEnter: () => _mainPage.OnEnterInteractiveResize(),
            onExit: () => _mainPage.OnExitInteractiveResize());

        FlyoutBackdropHelper.Attach(SearchFilterFlyout);
        PopulateSearchMethodCombo();
        _localizationService.CultureChanged += OnCultureChanged;

        RestoreWindowGeometry();
        UpdateTitleBadges();

        _vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(MainViewModel.TitleBarText) or nameof(MainViewModel.IsDebugMode))
                DispatcherQueue.TryEnqueue(UpdateTitleBadges);
        };
        _vm.Settings.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(AppSettings.AdvancedSimulate) or nameof(AppSettings.Debug) or nameof(AppSettings.AppThemeMode))
                DispatcherQueue.TryEnqueue(UpdateTitleBadges);
        };
        _vm.FocusSearchBoxRequested += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            GlobalSearchBox.Focus(FocusState.Programmatic);
        });

        try
        {
            var appWin = Win32Interop.GetAppWindow(this);
            appWin.Closing += (_, args) =>
            {
                if (args.Cancel) return;
                BeginFullAppShutdown();
            };
        }
        catch
        {
            // Ignore AppWindow hook errors.
        }

        Closed += OnWindowClosed;
    }

    private void UpdateTitleBadges()
    {
        Title = _vm.TitleBarText;
        VersionBadge.Text = $"v{AppEnvironment.DisplayVersion}";
        ArchBadge.Text = AppEnvironment.IsArm64Process ? "ARM64" : (AppEnvironment.Is64BitProcess ? "x64" : "x86");
        PortableBadgeHost.Visibility = !AppEnvironment.IsInstalled ? Visibility.Visible : Visibility.Collapsed;
        DebugBadgeHost.Visibility = _vm.IsDebugMode ? Visibility.Visible : Visibility.Collapsed;
        SimulateBadgeHost.Visibility = _vm.Settings.AdvancedSimulate ? Visibility.Visible : Visibility.Collapsed;

        var effectiveDark = _vm.Settings.AppThemeMode == AppThemeMode.Dark ||
            (_vm.Settings.AppThemeMode == AppThemeMode.System && WindowRoot.ActualTheme == ElementTheme.Dark);
        ThemeIcon.Glyph = effectiveDark ? "\uE706" : "\uE708";
    }

    private void RestoreWindowGeometry()
    {
        var appWindow = Win32Interop.GetAppWindow(this);
        var s = _settingsService.Settings;
        var dpiScale = Math.Max(1.0, Win32Interop.GetDpiForWindow(Win32Interop.GetHwnd(this)) / 96.0);
        var defaultW = (int)Math.Round(1280 * dpiScale);
        var defaultH = (int)Math.Round(820 * dpiScale);
        var width = s.WindowWidth is >= 960 and <= 4096 ? (s.WindowWidth == 1280 && s.WindowX == 0 ? defaultW : s.WindowWidth) : defaultW;
        var height = s.WindowHeight is >= 600 and <= 2400 ? (s.WindowHeight == 820 && s.WindowY == 0 ? defaultH : s.WindowHeight) : defaultH;
        appWindow.Resize(new SizeInt32(width, height));

        if (s.WindowX > 0 && s.WindowY > 0)
        {
            appWindow.Move(new PointInt32(s.WindowX, s.WindowY));
        }

        if (s.WindowIsMaximized && appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }
    }

    private void SaveWindowGeometry()
    {
        try
        {
            var appWindow = Win32Interop.GetAppWindow(this);
            var s = _settingsService.Settings;
            if (appWindow.Presenter is OverlappedPresenter presenter)
            {
                s.WindowIsMaximized = presenter.State == OverlappedPresenterState.Maximized;
            }

            if (!s.WindowIsMaximized)
            {
                s.WindowX = appWindow.Position.X;
                s.WindowY = appWindow.Position.Y;
                s.WindowWidth = appWindow.Size.Width;
                s.WindowHeight = appWindow.Size.Height;
            }
        }
        catch
        {
            // Ignore geometry query errors during shutdown.
        }
    }

    private void GlobalSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (!_isInitialized || _isClosing) return;

        // Apply immediately when cleared; debounce rapid typing (160ms) to keep typing silky smooth.
        if (string.IsNullOrEmpty(sender.Text))
        {
            _searchDebounceTimer.Stop();
            _vm.SearchText = string.Empty;
        }
        else
        {
            _searchDebounceTimer.Stop();
            _searchDebounceTimer.Start();
        }
    }

    private void GlobalSearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (!_isInitialized || _isClosing) return;
        _searchDebounceTimer.Stop();
        _vm.SearchText = sender.Text ?? string.Empty;
    }

    private void OnCultureChanged(object? sender, CultureInfo culture)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            PopulateSearchMethodCombo();
            UpdateTitleBadges();
        });
    }

    private void PopulateSearchMethodCombo()
    {
        _syncingSearchOptions = true;
        try
        {
            var selectedMethod = _vm.SearchComparisonMethod;
            _searchMethodOptions = Enum.GetValues<ComparisonMethod>()
                .Select(m => new ComparisonMethodOption(m, _localizationService.GetComparisonMethodName(m)))
                .ToList();
            SearchMethodCombo.ItemsSource = _searchMethodOptions;
            SearchMethodCombo.SelectedItem = _searchMethodOptions.FirstOrDefault(o => o.Value == selectedMethod)
                ?? _searchMethodOptions.FirstOrDefault();
        }
        finally
        {
            _syncingSearchOptions = false;
        }
    }

    private void SearchOptions_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _syncingSearchOptions) return;
        if (SearchMethodCombo?.SelectedItem is ComparisonMethodOption option)
            _vm.SearchComparisonMethod = option.Value;
        if (SearchColumnCombo?.SelectedItem is ComboBoxItem cbi)
        {
            var tag = cbi.Tag?.ToString();
            _vm.SearchTargetPropertyId = string.IsNullOrWhiteSpace(tag) ? null : tag;
        }
    }

    private void SearchInvert_Click(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized) return;
        _vm.SearchInvertResults = SearchInvertCheck.IsChecked == true;
    }

    private void CycleTheme_Click(object sender, RoutedEventArgs e)
    {
        var currentlyDark = _vm.Settings.AppThemeMode == AppThemeMode.Dark ||
            (_vm.Settings.AppThemeMode == AppThemeMode.System && WindowRoot.ActualTheme == ElementTheme.Dark);
        var next = currentlyDark ? AppThemeMode.Light : AppThemeMode.Dark;
        _vm.Settings.AppThemeMode = next;
        _appearanceService.ApplyTheme(next);
        _settingsService.Save();
        UpdateTitleBadges();
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
        => _vm.OpenSettingsCommand.Execute(null);

    private void BeginFullAppShutdown()
    {
        if (_isClosing) return;
        _isClosing = true;
        _searchDebounceTimer.Stop();
        _localizationService.CultureChanged -= OnCultureChanged;

        try
        {
            SaveWindowGeometry();
            _settingsService.Save();
        }
        catch
        {
            // Ignore settings save errors during shutdown.
        }

        // Immediately close EVERY open secondary window (Settings, Properties, Startup, Wizard, etc.)
        _windowRegistry.CloseAllSecondaryWindows(this);

        // Start a brief daemon watchdog so no lingering WinRT/COM background thread can stall exit.
        var watchdog = new Thread(() =>
        {
            Thread.Sleep(1500);
            Environment.Exit(0);
        })
        {
            IsBackground = true,
            Name = "FU-ShutdownWatchdog"
        };
        watchdog.Start();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        BeginFullAppShutdown();

        try { _vm.Dispose(); } catch { }
        try { Microsoft.UI.Xaml.Application.Current?.Exit(); } catch { }
    }
}
