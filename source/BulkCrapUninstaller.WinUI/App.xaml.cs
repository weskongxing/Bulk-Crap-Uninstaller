using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Localization;
using BulkCrapUninstaller.Application.Services;
using BulkCrapUninstaller.Application.ViewModels;
using BulkCrapUninstaller.WinUI.Services;
using BulkCrapUninstaller.WinUI.Views;
using BulkCrapUninstaller.WinUI.Views.Windows;
using Klocman.Forms.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;

namespace BulkCrapUninstaller.WinUI;

public partial class App : Microsoft.UI.Xaml.Application
{
    private readonly HostLaunchMode _launchMode;
    private readonly string? _launchTarget;
    private readonly string[] _rawArgs;

    public IServiceProvider Services { get; }
    public int ExitCode { get; private set; }

    public App(HostLaunchMode launchMode, string? launchTarget, string[] rawArgs)
    {
        _launchMode = launchMode;
        _launchTarget = launchTarget;
        _rawArgs = rawArgs;

        Services = ConfigureServices();

        // Set Application.RequestedTheme before InitializeComponent / Window creation so
        // PopupRoot / ContentDialog SmokeLayer / MenuFlyouts resolve the exact saved theme on frame 0.
        var savedTheme = Services.GetRequiredService<ISettingsService>().Settings.AppThemeMode;
        if (savedTheme == AppThemeMode.Dark)
            RequestedTheme = ApplicationTheme.Dark;
        else if (savedTheme == AppThemeMode.Light)
            RequestedTheme = ApplicationTheme.Light;

        InitializeComponent();
        WireGlobalExceptionHandlers();
    }

    private static IServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        // Configuration & Localization
        var settingsService = new PortableSettingsService();
        settingsService.Load();
        services.AddSingleton<ISettingsService>(settingsService);
        services.AddSingleton(settingsService.Settings);
        services.AddSingleton<ILocalizationService, LocalizationService>();

        // WinUI Platform Services
        services.AddSingleton<WindowRegistry>();
        services.AddSingleton<AppearanceService>();
        services.AddSingleton<IAppearanceService>(sp => sp.GetRequiredService<AppearanceService>());
        services.AddSingleton<IDialogService, WinUIDialogService>();
        services.AddSingleton<IProgressService, WinUIProgressService>();
        services.AddSingleton<IFilePickerService, WinUIFilePickerService>();
        services.AddSingleton<IClipboardService, WinUIClipboardService>();
        services.AddSingleton<ISystemPowerService, WinUISystemPowerService>();
        services.AddSingleton<IProcessLauncher, WinUIProcessLauncher>();
        services.AddSingleton<IWindowPickerService, WinUIWindowPickerService>();
        services.AddSingleton<IIconProvider, WinUIIconProvider>();
        services.AddSingleton<IWindowService, WinUIWindowService>();

        // Application Domain Services
        services.AddSingleton<IAppDiscoveryService, AppDiscoveryService>();
        services.AddSingleton<ApplicationFilterService>();
        services.AddSingleton<ApplicationPresentationMapper>();
        services.AddSingleton(_ => new CertificateCache(AppEnvironment.CertificateCacheFilename));
        services.AddSingleton<CertificateVerificationService>();
        services.AddSingleton<IProcessInspectorService, ProcessInspectorService>();
        services.AddSingleton<IJunkCleanupService, JunkCleanupService>();
        services.AddSingleton<IJunkBackupService, JunkBackupService>();
        services.AddSingleton<IUninstallWorkflowService, UninstallWorkflowService>();
        services.AddSingleton<IAppPropertiesService, AppPropertiesService>();
        services.AddSingleton<IUpdateCheckService>(_ => new UpdateCheckService());
        services.AddSingleton<IExportService, ExportService>();
        services.AddSingleton<IStartupItemsService, StartupItemsService>();
        services.AddSingleton<IUsageTrackingService>(sp => new UsageTrackingService(sp.GetRequiredService<AppSettings>()));

        // ViewModels
        services.AddSingleton<FilterSidebarViewModel>();
        services.AddSingleton<AdvancedFilterEditorViewModel>();
        services.AddSingleton<TreeMapViewModel>();
        services.AddSingleton<MainViewModel>();

        services.AddTransient<UninstallWizardViewModel>();
        services.AddTransient<UninstallProgressViewModel>();
        services.AddTransient<JunkRemoveViewModel>();
        services.AddTransient<StartupManagerViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<FirstStartViewModel>();

        // Views
        services.AddSingleton<MainPage>();
        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider();
    }

    private void WireGlobalExceptionHandlers()
    {
        var dialogService = Services.GetRequiredService<IDialogService>();

        // Inject headless PremadeDialogs callbacks (keeps UninstallTools 100% upstream-clean!)
        PremadeDialogs.ErrorHandler = ex =>
        {
            if (ex != null)
                _ = dialogService.ShowExceptionAsync(ex);
        };
        PremadeDialogs.ErrorMessageHandler = (title, message) =>
        {
            _ = dialogService.ShowErrorAsync(title, message);
        };

        UnhandledException += (_, args) =>
        {
            Console.Error.WriteLine("[WinUI UnhandledException] " + args.Message);
            Console.Error.WriteLine(args.Exception);
            args.Handled = true;
            _ = dialogService.ShowCrashReportAsync(args.Exception);
        };

        DebugSettings.BindingFailed += (_, args) =>
        {
            Console.Error.WriteLine("[WinUI BindingFailed] " + args.Message);
        };

        DebugSettings.XamlResourceReferenceFailed += (_, args) =>
        {
            Console.Error.WriteLine("[WinUI ResourceFailed] " + args.Message);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                Console.Error.WriteLine(ex);
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Console.Error.WriteLine(args.Exception);
            args.SetObserved();
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var localization = Services.GetRequiredService<ILocalizationService>();
            localization.InitializeFromSettings();

            var settings = Services.GetRequiredService<ISettingsService>().Settings;
            var registry = Services.GetRequiredService<WindowRegistry>();
            var appearance = Services.GetRequiredService<AppearanceService>();
            Helpers.UiLocalizer.Initialize(localization, registry);
            Helpers.ContentDialogHelper.Initialize(appearance);
            Helpers.FlyoutBackdropHelper.Initialize(appearance);
            registry.WindowRegistered += w =>
            {
                if (w.Content is FrameworkElement fe)
                {
                    fe.Loaded += (_, _) =>
                    {
                        Helpers.FlyoutBackdropHelper.AttachToTree(fe);
                        Helpers.AutoHideScrollBarHelper.AttachToTree(fe);
                    };
                }
            };

            Window rootWindow;
            switch (_launchMode)
            {
                case HostLaunchMode.UniversalUninstaller:
                {
                    var win = new UniversalUninstallerWindow(_launchTarget ?? string.Empty);
                    win.Closed += (_, _) => ExitCode = win.ExitCode;
                    rootWindow = win;
                    break;
                }
                case HostLaunchMode.AutomatizerUi:
                {
                    rootWindow = new AutomatizerStatusWindow(_launchTarget ?? string.Empty);
                    break;
                }
                case HostLaunchMode.StartupManager:
                {
                    var vm = Services.GetRequiredService<StartupManagerViewModel>();
                    rootWindow = new StartupManagerWindow(vm);
                    break;
                }
                default:
                {
                    rootWindow = Services.GetRequiredService<MainWindow>();
                    break;
                }
            }

            appearance.InitializeDispatcher(rootWindow.DispatcherQueue);
            registry.Register(rootWindow, isMain: true);
            appearance.ApplyAll(
                settings.AppThemeMode,
                settings.AccentColorMode,
                settings.CustomAccentColorHex,
                settings.WindowBackdropMaterial);

            if (_launchMode != HostLaunchMode.Main)
            {
                Helpers.WindowPositionHelper.CenterOverParent(rootWindow, null);
            }

            Helpers.Win32Interop.ActivateSmoothly(rootWindow);

            if (_launchMode == HostLaunchMode.Main)
            {
                var mainVm = Services.GetRequiredService<MainViewModel>();
                _ = mainVm.InitializeAsync(_rawArgs);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[WinUI OnLaunched Fatal] " + ex);
            throw;
        }
    }
}
