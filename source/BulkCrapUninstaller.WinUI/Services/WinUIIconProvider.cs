using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using BulkCrapUninstaller.Application.Abstractions;
using Microsoft.UI.Xaml.Media.Imaging;
using UninstallTools;
using Windows.Storage.Streams;

namespace BulkCrapUninstaller.WinUI.Services;

/// <summary>
/// Decodes System.Drawing.Icon / file icons into PNG byte arrays and cached WinUI BitmapImages
/// asynchronously without blocking the UI thread and without any WinForms dependency.
/// </summary>
public sealed class WinUIIconProvider : IIconProvider
{
    private readonly ConcurrentDictionary<string, byte[]?> _pngCache = new(StringComparer.OrdinalIgnoreCase);

    public Task<byte[]?> GetApplicationIconPngAsync(
        ApplicationUninstallerEntry entry,
        CancellationToken cancellationToken = default)
    {
        if (entry == null)
            return Task.FromResult<byte[]?>(null);

        var key = BuildCacheKey(entry);
        if (_pngCache.TryGetValue(key, out var cached))
            return Task.FromResult(cached);

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var icon = entry.GetIcon();
                if (icon == null)
                {
                    _pngCache[key] = null;
                    return null;
                }

                var png = IconToPngBytes(icon);
                _pngCache[key] = png;
                return png;
            }
            catch
            {
                _pngCache[key] = null;
                return null;
            }
        }, cancellationToken);
    }

    public Task<byte[]?> GetFileIconPngAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return Task.FromResult<byte[]?>(null);

        var key = "file:" + filePath;
        if (_pngCache.TryGetValue(key, out var cached))
            return Task.FromResult(cached);

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!File.Exists(filePath))
                {
                    _pngCache[key] = null;
                    return null;
                }

                using var icon = Icon.ExtractAssociatedIcon(filePath);
                if (icon == null)
                {
                    _pngCache[key] = null;
                    return null;
                }

                var png = IconToPngBytes(icon);
                _pngCache[key] = png;
                return png;
            }
            catch
            {
                _pngCache[key] = null;
                return null;
            }
        }, cancellationToken);
    }

    public void ClearCache()
    {
        _pngCache.Clear();
    }

    public async Task<BitmapImage?> GetBitmapImageAsync(
        ApplicationUninstallerEntry entry,
        CancellationToken cancellationToken = default)
    {
        var bytes = await GetApplicationIconPngAsync(entry, cancellationToken);
        return await DecodeBitmapImageAsync(bytes);
    }

    public static async Task<BitmapImage?> DecodeBitmapImageAsync(byte[]? pngBytes)
    {
        if (pngBytes == null || pngBytes.Length == 0)
            return null;

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(pngBytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }

            stream.Seek(0);
            var bitmap = new BitmapImage
            {
                DecodePixelWidth = 24,
                DecodePixelHeight = 24
            };
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private static byte[] IconToPngBytes(Icon icon)
    {
        using var bmp = icon.ToBitmap();
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static string BuildCacheKey(ApplicationUninstallerEntry entry)
    {
        if (!string.IsNullOrEmpty(entry.DisplayIcon))
            return "icon:" + entry.DisplayIcon;
        if (!string.IsNullOrEmpty(entry.RegistryPath))
            return "reg:" + entry.RegistryPath;
        return "app:" + (entry.DisplayName ?? string.Empty) + "|" + (entry.InstallLocation ?? string.Empty);
    }
}
