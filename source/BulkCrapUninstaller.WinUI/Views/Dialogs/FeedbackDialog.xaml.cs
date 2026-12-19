using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Resources;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BulkCrapUninstaller.WinUI.Views.Dialogs;

public sealed partial class FeedbackDialog : ContentDialog
{
    private readonly IProcessLauncher _processLauncher;

    public FeedbackDialog(IProcessLauncher processLauncher, bool isNag = false)
    {
        _processLauncher = processLauncher;
        InitializeComponent();

        if (isNag)
        {
            NagInfoBar.IsOpen = true;
            NeverShowAgainCheckBox.Visibility = Visibility.Visible;
        }
    }

    public bool NeverShowAgain => NeverShowAgainCheckBox.IsChecked == true;

    private void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        _processLauncher.OpenUrl(AppLinks.SubmitFeedbackLink);
    }

    private void ContentDialog_SecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        _processLauncher.OpenUrl(AppLinks.GithubIssuesLink);
    }
}
