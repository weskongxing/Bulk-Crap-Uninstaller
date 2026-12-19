using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Resources;
using Microsoft.UI.Xaml.Controls;

namespace BulkCrapUninstaller.WinUI.Views.Dialogs;

public sealed partial class NewsDialog : ContentDialog
{
    private readonly IProcessLauncher _processLauncher;

    public NewsDialog(IProcessLauncher processLauncher, string? customMessage = null)
    {
        _processLauncher = processLauncher;
        InitializeComponent();
        if (!string.IsNullOrWhiteSpace(customMessage))
        {
            BodyText.Text = customMessage;
        }
    }

    private void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        _processLauncher.OpenUrl(AppLinks.GithubReleasesLink);
    }
}
