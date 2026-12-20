using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using BulkCrapUninstaller.Application.Abstractions;
using Microsoft.UI.Xaml.Media.Imaging;
using UninstallTools;
using Windows.Storage.Streams;

namespace BulkCrapUninstaller.WinUI.Services;

/// <summary>
/// Decodes System.Drawing.Icon / file icons into PNG byte arrays and UI-cached WinUI BitmapImages
/// asynchronously without blocking the UI thread and without any WinForms dependency.
/// Guarantees that no listed application ever falls back to Fluent Uninstaller's own executable icon
/// (uses Windows' neutral SIID_APPLICATION stock icon when an app genuinely has no icon on disk).
/// </summary>
public sealed class WinUIIconProvider : IIconProvider
{
    private const uint SIID_APPLICATION = 2;
    private const uint SHGSI_ICON = 0x000000100;
    private const uint SHGSI_SMALLICON = 0x000000001;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHSTOCKICONINFO
    {
        public uint cbSize;
        public nint hIcon;
        public int iSysImageIndex;
        public int iIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szPath;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetStockIconInfo(uint siid, uint uFlags, ref SHSTOCKICONINFO psii);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint hIcon);

    private static readonly Lazy<byte[]?> SelfExeIconPng = new(ExtractSelfExeIconPng);
    private static readonly Lazy<byte[]?> NeutralStockAppIconPng = new(ExtractNeutralStockAppIconPng);

    private readonly ConcurrentDictionary<string, byte[]?> _pngCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BitmapImage> _uiBitmapCache = new(StringComparer.OrdinalIgnoreCase);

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
                byte[]? png = null;
                var icon = entry.GetIcon();
                if (icon != null)
                {
                    var candidate = IconToPngBytes(icon);
                    if (!IsPoisonedSelfIcon(candidate, entry))
                    {
                        png = candidate;
                    }
                }

                // Fallback 1: try DisplayIcon / InstallLocation executables (skipping own helpers)
                if (png == null)
                {
                    png = TryExtractSafeFallbackIconPng(entry);
                }

                // Fallback 2: neutral Windows SIID_APPLICATION stock icon (NEVER Fluent Uninstaller's icon!)
                png ??= NeutralStockAppIconPng.Value;

                _pngCache[key] = png;
                return png;
            }
            catch
            {
                var fallback = NeutralStockAppIconPng.Value;
                _pngCache[key] = fallback;
                return fallback;
            }
        }, cancellationToken);
    }

    public Task<byte[]?> GetFileIconPngAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return Task.FromResult<byte[]?>(null);

        if (UninstallToolsGlobalConfig.IsOwnHelperBinary(filePath, null))
            return Task.FromResult(NeutralStockAppIconPng.Value);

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
                    _pngCache[key] = NeutralStockAppIconPng.Value;
                    return NeutralStockAppIconPng.Value;
                }

                using var icon = Icon.ExtractAssociatedIcon(filePath);
                if (icon == null)
                {
                    _pngCache[key] = NeutralStockAppIconPng.Value;
                    return NeutralStockAppIconPng.Value;
                }

                var png = IconToPngBytes(icon);
                _pngCache[key] = png;
                return png;
            }
            catch
            {
                _pngCache[key] = NeutralStockAppIconPng.Value;
                return NeutralStockAppIconPng.Value;
            }
        }, cancellationToken);
    }

    public void ClearCache()
    {
        _pngCache.Clear();
        _uiBitmapCache.Clear();
    }

    /// <summary>
    /// Fast UI-thread lookup so virtualized row recycling &amp; search filtering never flash blank or stale icons.
    /// </summary>
    public BitmapImage? TryGetCachedBitmapImage(ApplicationUninstallerEntry? entry)
    {
        if (entry == null) return null;
        var key = BuildCacheKey(entry);
        return _uiBitmapCache.TryGetValue(key, out var bmp) ? bmp : null;
    }

    public async Task<BitmapImage?> GetBitmapImageAsync(
        ApplicationUninstallerEntry entry,
        CancellationToken cancellationToken = default)
    {
        if (entry == null) return null;
        var key = BuildCacheKey(entry);
        if (_uiBitmapCache.TryGetValue(key, out var existing))
            return existing;

        var bytes = await GetApplicationIconPngAsync(entry, cancellationToken);
        var bmp = await DecodeBitmapImageAsync(bytes);
        if (bmp != null)
        {
            _uiBitmapCache[key] = bmp;
        }
        return bmp;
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

    private static byte[]? TryExtractSafeFallbackIconPng(ApplicationUninstallerEntry entry)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(entry.DisplayIcon))
            {
                var spec = Environment.ExpandEnvironmentVariables(entry.DisplayIcon.Trim());
                var iconIndex = 0;
                var commaIdx = spec.LastIndexOf(',');
                if (commaIdx > 0 && int.TryParse(spec[(commaIdx + 1)..].Trim(), out var parsedIdx))
                {
                    iconIndex = parsedIdx;
                    spec = spec[..commaIdx];
                }
                spec = spec.Trim().Trim('"');

                if (File.Exists(spec) && !UninstallToolsGlobalConfig.IsOwnHelperBinary(spec, entry.InstallLocation))
                {
                    using var fromSpec = iconIndex != 0
                        ? Klocman.Tools.DrawingTools.ExtractIconByIndex(spec, iconIndex)
                        : Icon.ExtractAssociatedIcon(spec);
                    if (fromSpec != null)
                    {
                        var png = IconToPngBytes(fromSpec);
                        if (!IsPoisonedSelfIcon(png, entry))
                            return png;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(entry.InstallLocation) && Directory.Exists(entry.InstallLocation))
            {
                var exes = Directory.EnumerateFiles(entry.InstallLocation, "*.exe", SearchOption.TopDirectoryOnly)
                    .Where(p => !UninstallToolsGlobalConfig.IsOwnHelperBinary(p, entry.InstallLocation))
                    .OrderBy(p =>
                    {
                        var fn = Path.GetFileNameWithoutExtension(p);
                        if (fn.Contains("unins", StringComparison.OrdinalIgnoreCase) ||
                            fn.Contains("setup", StringComparison.OrdinalIgnoreCase) ||
                            fn.Contains("update", StringComparison.OrdinalIgnoreCase))
                            return 2;
                        if (!string.IsNullOrWhiteSpace(entry.DisplayName) &&
                            entry.DisplayName.Contains(fn, StringComparison.OrdinalIgnoreCase))
                            return 0;
                        return 1;
                    })
                    .Take(4);

                foreach (var exe in exes)
                {
                    try
                    {
                        using var ico = Icon.ExtractAssociatedIcon(exe);
                        if (ico != null)
                        {
                            var png = IconToPngBytes(ico);
                            if (!IsPoisonedSelfIcon(png, entry))
                                return png;
                        }
                    }
                    catch
                    {
                        // Try next executable.
                    }
                }
            }
        }
        catch
        {
            // Fall through to neutral stock icon.
        }

        return null;
    }

    private static bool IsPoisonedSelfIcon(byte[] candidatePng, ApplicationUninstallerEntry entry)
    {
        var selfPng = SelfExeIconPng.Value;
        if (selfPng == null || candidatePng.Length != selfPng.Length)
            return false;

        // Allow Fluent Uninstaller itself (if installed) to keep its own icon.
        var name = entry.DisplayName ?? string.Empty;
        if (name.Contains("Fluent Uninstaller", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Bulk Crap Uninstaller", StringComparison.OrdinalIgnoreCase))
            return false;

        return candidatePng.AsSpan().SequenceEqual(selfPng);
    }

    private static byte[]? ExtractSelfExeIconPng()
    {
        try
        {
            var procPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(procPath) || !File.Exists(procPath))
                return null;
            using var icon = Icon.ExtractAssociatedIcon(procPath);
            return icon != null ? IconToPngBytes(icon) : null;
        }
        catch
        {
            return null;
        }
    }

    private static byte[]? ExtractNeutralStockAppIconPng()
    {
        try
        {
            var info = new SHSTOCKICONINFO
            {
                cbSize = (uint)Marshal.SizeOf<SHSTOCKICONINFO>()
            };
            if (SHGetStockIconInfo(SIID_APPLICATION, SHGSI_ICON | SHGSI_SMALLICON, ref info) == 0 && info.hIcon != 0)
            {
                try
                {
                    using var icon = Icon.FromHandle(info.hIcon);
                    return IconToPngBytes(icon);
                }
                finally
                {
                    DestroyIcon(info.hIcon);
                }
            }
        }
        catch
        {
            // Ignore stock icon failure on minimal environments.
        }

        return null;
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
        if (!string.IsNullOrEmpty(entry.DisplayIcon) &&
            !UninstallToolsGlobalConfig.IsOwnHelperBinary(entry.DisplayIcon, entry.InstallLocation))
            return "icon:" + entry.DisplayIcon;
        if (!string.IsNullOrEmpty(entry.RegistryPath))
            return "reg:" + entry.RegistryPath;
        return "app:" + (entry.DisplayName ?? string.Empty) + "|" + (entry.InstallLocation ?? string.Empty);
    }
}
