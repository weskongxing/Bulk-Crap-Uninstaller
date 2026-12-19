using System.Runtime.InteropServices;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Services;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace BulkCrapUninstaller.WinUI.Views.Windows;

public sealed partial class DebugWindow : Window
{
    private readonly IDialogService _dialogService;
    private readonly IProcessLauncher _processLauncher;
    private readonly ISettingsService _settingsService;
    private readonly IAppearanceService _appearanceService;

    public DebugWindow(
        IDialogService dialogService,
        IProcessLauncher processLauncher,
        ISettingsService settingsService,
        IAppearanceService appearanceService)
    {
        _dialogService = dialogService;
        _processLauncher = processLauncher;
        _settingsService = settingsService;
        _appearanceService = appearanceService;
        InitializeComponent();

        Win32Interop.ApplyAppIcon(this);
        TitleBarHelper.Configure(this, AppTitleBar, tall: false);

        var appWindow = Win32Interop.GetAppWindow(this);
        appWindow.Resize(new SizeInt32(620, 440));

        RefreshDiagnostics();
    }

    private void RefreshDiagnostics()
    {
        DiagnosticsText.Text =
            $"Version: {AppEnvironment.AssemblyVersion}\n" +
            $"BaseDir: {AppEnvironment.AssemblyLocation.FullName}\n" +
            $"Installed: {AppEnvironment.IsInstalled}\n" +
            $"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})\n" +
            $"Runtime: {RuntimeInformation.FrameworkDescription}\n" +
            $"Settings File: {_settingsService.SettingsFilePath}\n" +
            $"Theme: {_appearanceService.CurrentThemeMode} | Accent: {_appearanceService.CurrentAccentColorMode} ({_appearanceService.GetEffectiveAccentHex()}) | Backdrop: {_appearanceService.CurrentBackdropMaterial}\n" +
            $"Simulate Mode: {_settingsService.Settings.AdvancedSimulate}\n" +
            $"Managed Heap: {GC.GetTotalMemory(false) / (1024 * 1024):N1} MB";
    }

    private async void TestCrash_Click(object sender, RoutedEventArgs e)
    {
        await _dialogService.ShowCrashReportAsync(new InvalidOperationException("Simulated diagnostic crash from DebugWindow."));
    }

    private async void TestError_Click(object sender, RoutedEventArgs e)
    {
        await _dialogService.ShowErrorAsync("Test Error", "This is a test Fluent error dialog.", "Detailed stack trace placeholder.");
    }

    private void ForceGc_Click(object sender, RoutedEventArgs e)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        RefreshDiagnostics();
    }

    private void OpenDir_Click(object sender, RoutedEventArgs e)
    {
        _processLauncher.OpenFolder(AppEnvironment.AssemblyLocation.FullName);
    }
}
