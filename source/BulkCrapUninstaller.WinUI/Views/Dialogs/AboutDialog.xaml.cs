using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BulkCrapUninstaller.WinUI.Views.Dialogs;

public sealed partial class AboutDialog : ContentDialog
{
    private readonly IProcessLauncher _processLauncher;

    public AboutDialog(IProcessLauncher processLauncher)
    {
        _processLauncher = processLauncher;
        InitializeComponent();

        var versionLabel = Helpers.UiLocalizer.T("UI.Column.DisplayVersion", "Version");
        VersionText.Text = $"{versionLabel} {AppEnvironment.DisplayVersion}";
        ArchBadge.Text = AppEnvironment.IsArm64Process ? "ARM64" : (AppEnvironment.Is64BitProcess ? "64-bit (x64)" : "32-bit");
        InstallModeBadge.Text = AppEnvironment.IsInstalled
            ? Helpers.UiLocalizer.T("UI.Common.Yes", "Installed")
            : Helpers.UiLocalizer.T("UI.Common.Portable", "Portable");
    }

    private void OpenLicence_Click(object sender, RoutedEventArgs e)
    {
        var path = AppEnvironment.GetBundledFilePath("Licence.txt");
        if (!string.IsNullOrEmpty(path))
            _processLauncher.StartProcess(path);
    }
}
