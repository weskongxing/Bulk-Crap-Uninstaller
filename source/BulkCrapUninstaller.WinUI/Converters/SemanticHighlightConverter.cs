using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Models;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using UninstallTools.Junk.Confidence;
using UninstallTools.Uninstaller;
using Windows.UI;

namespace BulkCrapUninstaller.WinUI.Converters;

internal static class SemanticBrushResolver
{
    public static Brush ResolveThemedBrush(string key, Color fallbackLight, Color fallbackDark, bool isDark)
    {
        var themeKey = isDark ? "Dark" : "Light";
        var appRes = Microsoft.UI.Xaml.Application.Current?.Resources;
        if (appRes != null)
        {
            if (TryFindInDictionary(appRes, themeKey, key, out var found) && found != null)
                return found;
        }

        return new SolidColorBrush(isDark ? fallbackDark : fallbackLight);
    }

    private static bool TryFindInDictionary(ResourceDictionary dict, string themeKey, string key, out Brush? brush)
    {
        if (dict.ThemeDictionaries.TryGetValue(themeKey, out var tdObj) &&
            tdObj is ResourceDictionary td &&
            td.TryGetValue(key, out var val) &&
            val is Brush b)
        {
            brush = b;
            return true;
        }

        foreach (var merged in dict.MergedDictionaries)
        {
            if (TryFindInDictionary(merged, themeKey, key, out brush))
                return true;
        }

        if (dict.TryGetValue(key, out var rootVal) && rootVal is Brush rb)
        {
            brush = rb;
            return true;
        }

        brush = null;
        return false;
    }
}

public sealed class HighlightKindToIndicatorBrushConverter : IValueConverter
{
    public bool UseColorblind { get; set; }
    public bool IsDarkTheme { get; set; } = true;

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not ApplicationHighlightKind kind || kind == ApplicationHighlightKind.None)
            return new SolidColorBrush(Colors.Transparent);

        var prefix = UseColorblind ? "BcuCb" : "Bcu";
        var (key, light, dark) = kind switch
        {
            ApplicationHighlightKind.Verified => ($"{prefix}VerifiedIndicatorBrush", Color.FromArgb(255, 16, 124, 16), Color.FromArgb(255, 108, 203, 95)),
            ApplicationHighlightKind.Unverified => ($"{prefix}UnverifiedIndicatorBrush", Color.FromArgb(255, 202, 80, 16), Color.FromArgb(255, 252, 225, 0)),
            ApplicationHighlightKind.Invalid => ($"{prefix}InvalidIndicatorBrush", Color.FromArgb(255, 196, 43, 28), Color.FromArgb(255, 255, 153, 164)),
            ApplicationHighlightKind.Unregistered => ($"{prefix}UnregisteredIndicatorBrush", Color.FromArgb(255, 122, 117, 116), Color.FromArgb(255, 160, 160, 160)),
            ApplicationHighlightKind.WindowsFeature => ($"{prefix}WindowsFeatureIndicatorBrush", Color.FromArgb(255, 0, 103, 192), Color.FromArgb(255, 96, 205, 255)),
            ApplicationHighlightKind.WindowsStoreApp => ($"{prefix}StoreAppIndicatorBrush", Color.FromArgb(255, 136, 23, 152), Color.FromArgb(255, 209, 136, 229)),
            _ => (string.Empty, Colors.Transparent, Colors.Transparent)
        };

        return string.IsNullOrEmpty(key)
            ? new SolidColorBrush(Colors.Transparent)
            : SemanticBrushResolver.ResolveThemedBrush(key, light, dark, IsDarkTheme);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

public sealed class HighlightKindToRowTintBrushConverter : IValueConverter
{
    public bool UseColorblind { get; set; }
    public bool IsDarkTheme { get; set; } = true;

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not ApplicationHighlightKind kind || kind == ApplicationHighlightKind.None)
            return new SolidColorBrush(Colors.Transparent);

        var prefix = UseColorblind ? "BcuCb" : "Bcu";
        var (key, light, dark) = kind switch
        {
            ApplicationHighlightKind.Verified => ($"{prefix}VerifiedRowTintBrush", Color.FromArgb(0x18, 16, 124, 16), Color.FromArgb(0x22, 108, 203, 95)),
            ApplicationHighlightKind.Unverified => ($"{prefix}UnverifiedRowTintBrush", Color.FromArgb(0x18, 202, 80, 16), Color.FromArgb(0x20, 252, 225, 0)),
            ApplicationHighlightKind.Invalid => ($"{prefix}InvalidRowTintBrush", Color.FromArgb(0x1A, 196, 43, 28), Color.FromArgb(0x24, 255, 153, 164)),
            ApplicationHighlightKind.Unregistered => ($"{prefix}UnregisteredRowTintBrush", Color.FromArgb(0x18, 122, 117, 116), Color.FromArgb(0x20, 160, 160, 160)),
            ApplicationHighlightKind.WindowsFeature => ($"{prefix}WindowsFeatureRowTintBrush", Color.FromArgb(0x18, 0, 103, 192), Color.FromArgb(0x22, 96, 205, 255)),
            ApplicationHighlightKind.WindowsStoreApp => ($"{prefix}StoreAppRowTintBrush", Color.FromArgb(0x18, 136, 23, 152), Color.FromArgb(0x24, 209, 136, 229)),
            _ => (string.Empty, Colors.Transparent, Colors.Transparent)
        };

        return string.IsNullOrEmpty(key)
            ? new SolidColorBrush(Colors.Transparent)
            : SemanticBrushResolver.ResolveThemedBrush(key, light, dark, IsDarkTheme);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

public sealed class RgbColorToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is RgbColor rgb)
            return new SolidColorBrush(Color.FromArgb(255, rgb.R, rgb.G, rgb.B));
        return new SolidColorBrush(Colors.Transparent);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

public sealed class ConfidenceLevelToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not ConfidenceLevel level)
            return new SolidColorBrush(Colors.Gray);

        return level switch
        {
            ConfidenceLevel.VeryGood => new SolidColorBrush(Color.FromArgb(255, 16, 124, 16)),
            ConfidenceLevel.Good => new SolidColorBrush(Color.FromArgb(255, 0, 120, 212)),
            ConfidenceLevel.Questionable => new SolidColorBrush(Color.FromArgb(255, 202, 80, 16)),
            ConfidenceLevel.Bad => new SolidColorBrush(Color.FromArgb(255, 196, 43, 28)),
            _ => new SolidColorBrush(Colors.Gray)
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

public sealed class UninstallStatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not UninstallStatus status)
            return new SolidColorBrush(Colors.Gray);

        return status switch
        {
            UninstallStatus.Completed => new SolidColorBrush(Color.FromArgb(255, 16, 124, 16)),
            UninstallStatus.Uninstalling => new SolidColorBrush(Color.FromArgb(255, 0, 120, 212)),
            UninstallStatus.Failed or UninstallStatus.Invalid => new SolidColorBrush(Color.FromArgb(255, 196, 43, 28)),
            UninstallStatus.Skipped or UninstallStatus.Protected => new SolidColorBrush(Color.FromArgb(255, 202, 80, 16)),
            _ => new SolidColorBrush(Color.FromArgb(255, 118, 118, 118))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
