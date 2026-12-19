using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UninstallTools;

namespace BulkCrapUninstaller.WinUI.Views.Dialogs;

public sealed partial class AdvancedClipboardCopyDialog : ContentDialog
{
    private readonly IReadOnlyList<ApplicationUninstallerEntry> _entries;
    private readonly IClipboardService _clipboardService;
    private bool _isInitialized;

    public AdvancedClipboardCopyDialog(
        IReadOnlyList<ApplicationUninstallerEntry> entries,
        IClipboardService clipboardService)
    {
        _entries = entries;
        _clipboardService = clipboardService;
        InitializeComponent();
        _isInitialized = true;

        TokenPickerCombo.ItemsSource = AdvancedClipboardFormatter.Tokens;
        UpdatePreview();
    }

    private void PatternBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized) return;
        UpdatePreview();
    }

    private void Unescape_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized) return;
        UpdatePreview();
    }

    private void TokenPickerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        if (TokenPickerCombo.SelectedItem is ClipboardCopyToken token)
        {
            var pos = PatternBox.SelectionStart;
            PatternBox.Text = PatternBox.Text.Insert(pos, token.Placeholder);
            PatternBox.SelectionStart = pos + token.Placeholder.Length;
            TokenPickerCombo.SelectedIndex = -1;
        }
    }

    private void UpdatePreview()
    {
        try
        {
            var unescape = UnescapeCheckBox.IsChecked == true;
            PreviewBox.Text = AdvancedClipboardFormatter.FormatEntries(PatternBox.Text, _entries, unescape);
            ErrorText.Visibility = Visibility.Collapsed;
            IsPrimaryButtonEnabled = true;
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
            IsPrimaryButtonEnabled = false;
        }
    }

    private async void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (!string.IsNullOrEmpty(PreviewBox.Text))
        {
            await _clipboardService.SetTextAsync(PreviewBox.Text);
        }
    }
}
