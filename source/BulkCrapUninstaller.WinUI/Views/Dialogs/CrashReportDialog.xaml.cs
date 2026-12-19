using System.Diagnostics;
using BulkCrapUninstaller.Application.Resources;
using BulkCrapUninstaller.Application.Services;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace BulkCrapUninstaller.WinUI.Views.Dialogs;

public sealed partial class CrashReportDialog : ContentDialog
{
    private readonly string _reportText;

    public CrashReportDialog(Exception exception)
    {
        InitializeComponent();

        CrashInfoBar.Message = UiLocalizer.T(
            "UI.Crash.Subtitle",
            "You can copy the diagnostic report below or open an issue on GitHub so this problem can be fixed.");
        SummaryText.Text = $"{exception.GetType().Name}: {exception.Message}";
        _reportText = CrashReportFormatter.Format(exception);
        DetailsBox.Text = _reportText;
    }

    private void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        var pkg = new DataPackage();
        pkg.SetText(_reportText);
        Clipboard.SetContent(pkg);
        Clipboard.Flush();
        PrimaryButtonText = UiLocalizer.T("UI.Crash.Copied", "Copied!");
    }

    private void ContentDialog_SecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = AppLinks.NewIssueUrl,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore browser launch failures.
        }
    }
}
