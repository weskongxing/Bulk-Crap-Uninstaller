using BulkCrapUninstaller.Application.Abstractions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BulkCrapUninstaller.WinUI.Views.Dialogs;

public sealed partial class ProgressOverlayDialog : ContentDialog, IProgressReporter
{
    private readonly CancellationTokenSource _cts;
    private readonly DispatcherQueue _dispatcher;

    public ProgressOverlayDialog(string title, bool canCancel, CancellationTokenSource cts, DispatcherQueue dispatcher)
    {
        _cts = cts;
        _dispatcher = dispatcher;
        InitializeComponent();

        Title = title;
        CloseButtonText = canCancel ? "Cancel" : string.Empty;
        IsPrimaryButtonEnabled = false;
        IsSecondaryButtonEnabled = false;
    }

    public CancellationToken CancellationToken => _cts.Token;

    public void SetTitle(string title)
    {
        Enqueue(() => Title = title);
    }

    public void SetPrimaryProgress(int current, int maximum, string? message = null)
    {
        Enqueue(() =>
        {
            PrimaryProgressBar.IsIndeterminate = maximum <= 0;
            if (maximum > 0)
            {
                PrimaryProgressBar.Maximum = maximum;
                PrimaryProgressBar.Value = Math.Clamp(current, 0, maximum);
            }

            if (message != null)
            {
                PrimaryMessageText.Text = message;
            }
        });
    }

    public void SetPrimaryIndeterminate(string? message = null)
    {
        Enqueue(() =>
        {
            PrimaryProgressBar.IsIndeterminate = true;
            if (message != null)
            {
                PrimaryMessageText.Text = message;
            }
        });
    }

    public void SetSecondaryVisible(bool visible)
    {
        Enqueue(() => SecondaryPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed);
    }

    public void SetSecondaryProgress(int current, int maximum, string? message = null)
    {
        Enqueue(() =>
        {
            SecondaryPanel.Visibility = Visibility.Visible;
            SecondaryProgressBar.IsIndeterminate = maximum <= 0;
            if (maximum > 0)
            {
                SecondaryProgressBar.Maximum = maximum;
                SecondaryProgressBar.Value = Math.Clamp(current, 0, maximum);
            }

            if (message != null)
            {
                SecondaryMessageText.Text = message;
            }
        });
    }

    public void SetSecondaryIndeterminate(string? message = null)
    {
        Enqueue(() =>
        {
            SecondaryPanel.Visibility = Visibility.Visible;
            SecondaryProgressBar.IsIndeterminate = true;
            if (message != null)
            {
                SecondaryMessageText.Text = message;
            }
        });
    }

    private void ContentDialog_CloseButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (!_cts.IsCancellationRequested)
        {
            args.Cancel = true;
            CloseButtonText = "Cancelling...";
            _cts.Cancel();
        }
    }

    private void Enqueue(Action action)
    {
        if (_dispatcher.HasThreadAccess)
            action();
        else
            _dispatcher.TryEnqueue(() => action());
    }
}
