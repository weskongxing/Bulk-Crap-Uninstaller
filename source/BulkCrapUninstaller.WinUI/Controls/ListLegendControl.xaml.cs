using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.WinUI.Helpers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace BulkCrapUninstaller.WinUI.Controls;

public sealed partial class ListLegendControl : UserControl
{
    private bool _colorblind;

    public ListLegendControl()
    {
        InitializeComponent();
        UpdatePalette(false);
    }

    public void UpdatePalette(bool colorblind)
    {
        _colorblind = colorblind;
        var palette = colorblind ? ApplicationHighlightPalette.ColorBlind : ApplicationHighlightPalette.Normal;
        RefreshLocalizedText();

        SwatchVerified.Background = ToBrush(palette.Verified);
        SwatchUnverified.Background = ToBrush(palette.Unverified);
        SwatchInvalid.Background = ToBrush(palette.Invalid);
        SwatchUnregistered.Background = ToBrush(palette.Unregistered);
        SwatchWinFeature.Background = ToBrush(palette.WindowsFeature);
        SwatchStoreApp.Background = ToBrush(palette.WindowsStoreApp);
    }

    public void RefreshLocalizedText()
    {
        ModeHintText.Text = _colorblind
            ? UiLocalizer.T("UI.Legend.SubtitleColorblind", "Colorblind-friendly semantic palette")
            : UiLocalizer.T("UI.Legend.SubtitleStandard", "Standard Fluent semantic palette");
    }

    private static SolidColorBrush ToBrush(BulkCrapUninstaller.Application.Configuration.RgbColor c)
        => new(Color.FromArgb(255, c.R, c.G, c.B));
}
