using Microsoft.UI.Xaml.Controls;

namespace BulkCrapUninstaller.WinUI.Views.Dialogs;

public sealed partial class CustomNoteDialog : ContentDialog
{
    public CustomNoteDialog(string title, string existingNote)
    {
        InitializeComponent();
        HeaderText.Text = string.IsNullOrWhiteSpace(title)
            ? "Add or modify the custom note stored for the selected application(s)."
            : title;
        NoteBox.Text = existingNote ?? string.Empty;
        NoteBox.SelectAll();
    }

    public string NoteText => NoteBox.Text;

    private void ContentDialog_SecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        NoteBox.Text = string.Empty;
    }
}
