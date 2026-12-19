using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using BulkCrapUninstaller.Application.Services;
using Klocman;
using Klocman.Extensions;
using UninstallTools;

namespace BulkCrapUninstaller.Application.Configuration
{
    /// <summary>
    /// Backward-compatible portable settings service reading &amp; writing FluentUninstaller.settings XML
    /// (with one-time fallback read from legacy BCUninstaller.settings) as well as JSON, with automatic
    /// live sync to UninstallToolsGlobalConfig.
    /// </summary>
    public sealed class PortableSettingsService : ISettingsService
    {
        private const string SettingsRootName = "Settings";
        private static readonly HashSet<string> MachineLocalProperties = new(StringComparer.Ordinal)
        {
            nameof(AppSettings.WindowX),
            nameof(AppSettings.WindowY),
            nameof(AppSettings.WindowWidth),
            nameof(AppSettings.WindowHeight),
            nameof(AppSettings.WindowIsMaximized),
            nameof(AppSettings.BackupLeftoversDirectory)
        };

        private static readonly Dictionary<string, PropertyInfo> WritableProperties =
            typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.CanWrite)
                .ToDictionary(p => p.Name, StringComparer.Ordinal);

        private readonly string _localMachineName;
        private readonly Version _currentVersion;
        private bool _suppressSync;

        public PortableSettingsService(string? settingsFilePath = null, Version? currentVersion = null)
        {
            Settings = new AppSettings();
            _currentVersion = currentVersion ?? AppEnvironment.AssemblyVersion;
            SettingsFilePath = string.IsNullOrWhiteSpace(settingsFilePath)
                ? ResolveDefaultSettingsPath()
                : settingsFilePath;

            var machineName = Environment.MachineName;
            if (string.IsNullOrEmpty(machineName))
                machineName = $"{Environment.UserDomainName}-{Environment.UserName}";
            _localMachineName = XmlConvert.EncodeName(machineName);

            Settings.PropertyChanged += OnSettingsPropertyChanged;
        }

        public AppSettings Settings { get; }
        public string SettingsFilePath { get; }
        public bool IsAfterUpgrade { get; private set; }

        public event EventHandler? SettingsLoaded;
        public event EventHandler? SettingsSaved;

        public static string ResolveDefaultSettingsPath(DirectoryInfo? assemblyLocation = null)
        {
            const string exeName = "FluentUninstaller";
            const string legacyExeName = "BCUninstaller";
            var dir = assemblyLocation ?? AppEnvironment.AssemblyLocation;

            // Match launcher directory sharing behavior: win-x64 / win-arm64 sibling of launcher exe
            if (dir.Name.StartsWith("win-", StringComparison.OrdinalIgnoreCase) &&
                dir.Parent != null &&
                (File.Exists(Path.Combine(dir.Parent.FullName, exeName + ".exe")) ||
                 File.Exists(Path.Combine(dir.Parent.FullName, legacyExeName + ".exe"))))
            {
                dir = dir.Parent;
            }

            return Path.Combine(dir.FullName, exeName + ".settings");
        }

        public void Load()
        {
            IsAfterUpgrade = false;
            try
            {
                if (File.Exists(SettingsFilePath))
                {
                    var content = File.ReadAllText(SettingsFilePath);
                    LoadFromXml(content);
                }
                else
                {
                    // One-time fallback migration from legacy BCUninstaller.settings in the same directory
                    var dir = Path.GetDirectoryName(SettingsFilePath);
                    var legacyPath = string.IsNullOrEmpty(dir)
                        ? "BCUninstaller.settings"
                        : Path.Combine(dir, "BCUninstaller.settings");
                    if (!string.Equals(SettingsFilePath, legacyPath, StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(legacyPath))
                    {
                        var content = File.ReadAllText(legacyPath);
                        LoadFromXml(content);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Explicit reset marker in MiscVersion == "Reset"
                Settings.ResetToDefaults();
                TryDeleteFile(SettingsFilePath);
            }
            catch (Exception ex)
            {
                Console.WriteLine("Failed to load settings from config file: " + ex);
                Settings.ResetToDefaults();
            }

            EnsureUserId();
            SyncToUninstallToolsGlobalConfig();
            SettingsLoaded?.Invoke(this, EventArgs.Empty);
        }

        public void LoadFromXml(string xmlContent)
        {
            if (string.IsNullOrWhiteSpace(xmlContent))
                return;

            var doc = XDocument.Parse(xmlContent);
            var root = doc.Root;
            if (root == null || !string.Equals(root.Name.LocalName, SettingsRootName, StringComparison.Ordinal))
                throw new FormatException("Missing <Settings> root element.");

            var versionElement = root.Element(nameof(AppSettings.MiscVersion));
            if (versionElement != null)
            {
                if (string.Equals(versionElement.Value, "Reset", StringComparison.Ordinal))
                    throw new OperationCanceledException("Settings reset was requested.");

                if (!string.IsNullOrWhiteSpace(versionElement.Value) &&
                    Version.TryParse(versionElement.Value, out var parsedVersion) &&
                    parsedVersion < _currentVersion)
                {
                    IsAfterUpgrade = true;
                }
            }

            _suppressSync = true;
            try
            {
                Settings.ResetToDefaults();

                // Read roaming elements directly under <Settings>
                ApplyXmlElements(root);

                // Read machine-local elements under <Settings>/<MachineName>
                var machineElement = root.Element(_localMachineName);
                if (machineElement != null)
                {
                    ApplyXmlElements(machineElement);
                }
                else
                {
                    // Fallback: if migrating from another machine node, read BackupLeftoversDirectory if present
                    foreach (var child in root.Elements().Where(e => e.HasElements))
                    {
                        ApplyXmlElements(child);
                        break;
                    }
                }
            }
            finally
            {
                _suppressSync = false;
            }

            EnsureUserId();
            SyncToUninstallToolsGlobalConfig();
        }

        public void Save()
        {
            try
            {
                Settings.MiscVersion = _currentVersion.ToString();
                EnsureUserId();

                var directory = Path.GetDirectoryName(SettingsFilePath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    Directory.CreateDirectory(directory);

                var root = new XElement(SettingsRootName);
                var machineNode = new XElement(_localMachineName);

                foreach (var kvp in WritableProperties.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    var val = kvp.Value.GetValue(Settings);
                    var serialized = SerializeValue(val);
                    var elem = new XElement(kvp.Key, serialized);

                    if (MachineLocalProperties.Contains(kvp.Key))
                        machineNode.Add(elem);
                    else
                        root.Add(elem);
                }

                root.Add(machineNode);
                var doc = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
                doc.Save(SettingsFilePath);

                SettingsSaved?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Console.WriteLine("Failed to save settings: " + ex);
            }
        }

        public void SaveAsJson(string jsonFilePath)
        {
            var options = new JsonSerializerOptions { WriteIndented = true };
            var json = JsonSerializer.Serialize(Settings, options);
            var dir = Path.GetDirectoryName(jsonFilePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(jsonFilePath, json);
        }

        public void LoadFromJson(string jsonFilePath)
        {
            var json = File.ReadAllText(jsonFilePath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json);
            if (loaded != null)
            {
                _suppressSync = true;
                try
                {
                    Settings.CopyFrom(loaded);
                }
                finally
                {
                    _suppressSync = false;
                }
                SyncToUninstallToolsGlobalConfig();
                SettingsLoaded?.Invoke(this, EventArgs.Empty);
            }
        }

        public void Reset()
        {
            _suppressSync = true;
            try
            {
                Settings.ResetToDefaults();
                EnsureUserId();
            }
            finally
            {
                _suppressSync = false;
            }
            SyncToUninstallToolsGlobalConfig();
            Save();
        }

        public void SyncToUninstallToolsGlobalConfig()
        {
            var s = Settings;

            var customDirs = (s.FoldersCustomProgramDirs ?? string.Empty)
                .SplitNewlines(StringSplitOptions.RemoveEmptyEntries)
                .Select(path => path.Trim().Trim('"').Trim())
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .ToArray();

            UninstallToolsGlobalConfig.CustomProgramFiles = customDirs;
            UninstallToolsGlobalConfig.ScanSteam = s.ScanSteam;
            UninstallToolsGlobalConfig.ScanStoreApps = s.ScanStoreApps;
            UninstallToolsGlobalConfig.ScanWinFeatures = s.ScanWinFeatures;
            UninstallToolsGlobalConfig.ScanWinUpdates = s.ScanWinUpdates;
            UninstallToolsGlobalConfig.ScanDrives = s.ScanDrives;
            UninstallToolsGlobalConfig.ScanRegistry = s.ScanRegistry;
            UninstallToolsGlobalConfig.ScanPreDefined = s.ScanPreDefined;
            UninstallToolsGlobalConfig.ScanChocolatey = s.ScanChocolatey;
            UninstallToolsGlobalConfig.ScanOculus = s.ScanOculus;
            UninstallToolsGlobalConfig.ScanScoop = s.ScanScoop;

            UninstallToolsGlobalConfig.AutoDetectCustomProgramFiles = s.FoldersAutoDetect;
            UninstallToolsGlobalConfig.AutoDetectScanRemovable = s.FoldersScanRemovable;

            UninstallToolsGlobalConfig.QuietAutomatization = s.QuietAutomatization;
            UninstallToolsGlobalConfig.QuietAutomatizationKillStuck = s.QuietAutomatizationKillStuck;
            UninstallToolsGlobalConfig.UseQuietUninstallDaemon = s.QuietUseDaemon;

            UninstallToolsGlobalConfig.EnableAppInfoCache = s.CacheAppInfo;
        }

        private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_suppressSync)
                return;

            SyncToUninstallToolsGlobalConfig();
        }

        private void ApplyXmlElements(XElement container)
        {
            foreach (var elem in container.Elements())
            {
                if (elem.HasElements)
                    continue;

                var name = elem.Name.LocalName;
                var raw = elem.Value;

                // Backward compatibility mapping for the 5 legacy desktop-bound properties
                switch (name)
                {
                    case "WindowPosition":
                        if (TryParseIntPair(raw, out var x, out var y))
                        {
                            Settings.WindowX = x;
                            Settings.WindowY = y;
                        }
                        continue;

                    case "WindowSize":
                        if (TryParseIntPair(raw, out var w, out var h) && w > 0 && h > 0)
                        {
                            Settings.WindowWidth = w;
                            Settings.WindowHeight = h;
                        }
                        continue;

                    case "WindowState":
                        Settings.WindowIsMaximized = string.Equals(raw.Trim(), "Maximized", StringComparison.OrdinalIgnoreCase);
                        continue;

                    case "UninstallerListSortOrder":
                        if (Enum.TryParse<ListSortDirectionMode>(raw, ignoreCase: true, out var sortDir))
                            Settings.UninstallerListSortDirection = sortDir;
                        continue;

                    case "UninstallerListViewState":
                        // Legacy OLV binary blob is intentionally ignored cleanly
                        continue;
                }

                if (!WritableProperties.TryGetValue(name, out var prop))
                    continue;

                if (TryConvertValue(raw, prop.PropertyType, out var converted))
                {
                    if (name == nameof(AppSettings.CustomAccentColorHex))
                        converted = AccentColorPaletteGenerator.NormalizeHex(converted as string);

                    prop.SetValue(Settings, converted);
                }
            }
        }

        private static bool TryParseIntPair(string value, out int first, out int second)
        {
            first = 0;
            second = 0;
            if (string.IsNullOrWhiteSpace(value))
                return false;

            var parts = value.Split(',');
            return parts.Length == 2 &&
                   int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out first) &&
                   int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out second);
        }

        private static bool TryConvertValue(string raw, Type targetType, out object? result)
        {
            result = null;
            try
            {
                if (targetType == typeof(string))
                {
                    result = raw ?? string.Empty;
                    return true;
                }
                if (targetType == typeof(bool))
                {
                    if (bool.TryParse(raw, out var b)) { result = b; return true; }
                    return false;
                }
                if (targetType == typeof(int))
                {
                    if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) { result = i; return true; }
                    return false;
                }
                if (targetType == typeof(ulong))
                {
                    if (ulong.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ul)) { result = ul; return true; }
                    return false;
                }
                if (targetType == typeof(DateTime))
                {
                    if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ||
                        DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.None, out dt))
                    {
                        result = dt;
                        return true;
                    }
                    return false;
                }
                if (targetType.IsEnum)
                {
                    if (Enum.TryParse(targetType, raw, ignoreCase: true, out var enumVal))
                    {
                        result = enumVal;
                        return true;
                    }
                    return false;
                }
            }
            catch
            {
                return false;
            }
            return false;
        }

        private static string SerializeValue(object? value)
        {
            return value switch
            {
                null => string.Empty,
                DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? string.Empty
            };
        }

        private void EnsureUserId()
        {
            if (Settings.MiscUserId != 0)
                return;

            try
            {
                var windowsIdentity = WindowsIdentity.GetCurrent();
                string networkIdentity;
                try
                {
                    var networkInterfaces = NetworkInterface.GetAllNetworkInterfaces();
                    networkIdentity = string.Join("", networkInterfaces.Select(x => x.GetPhysicalAddress().ToString()));
                }
                catch (Exception e)
                {
                    networkIdentity = e.Message;
                }

                var idStr = windowsIdentity.User?.Value +
                            string.Join("", windowsIdentity.Claims.Select(x => x.Value)) +
                            networkIdentity;
                var hash = ComputeStableHash(idStr);
                Settings.MiscUserId = hash == 0 ? 1UL : hash;
            }
            catch
            {
                Settings.MiscUserId = 1UL;
            }
        }

        private static ulong ComputeStableHash(string? str)
        {
            if (string.IsNullOrEmpty(str))
                return 0;

            var inputBytes = Encoding.UTF8.GetBytes(str);
            var hashBytes = MD5.HashData(inputBytes);
            return BitConverter.ToUInt64(hashBytes, 0) ^ BitConverter.ToUInt64(hashBytes, 8);
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // Best effort
            }
        }
    }
}
