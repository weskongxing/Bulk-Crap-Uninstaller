using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using BulkCrapUninstaller.Application.Resources;
using Klocman.Extensions;
using Klocman.Tools;
using Microsoft.Win32;
using UninstallTools;
using UninstallTools.Factory;

namespace BulkCrapUninstaller.Application.Services
{
    /// <summary>
    /// Runtime environment metadata (replaces legacy static Program class).
    /// </summary>
    public static class AppEnvironment
    {
        private static DirectoryInfo? _assemblyLocation;
        private static string? _installedRegistryKeyName;
        private static bool? _isInstalled;

        public static DirectoryInfo AssemblyLocation
        {
            get
            {
                if (_assemblyLocation == null)
                {
                    var baseDir = AppContext.BaseDirectory;
                    if (string.IsNullOrWhiteSpace(baseDir))
                    {
                        var location = Assembly.GetEntryAssembly()?.Location ?? typeof(AppEnvironment).Assembly.Location;
                        baseDir = Path.HasExtension(location) ? PathTools.GetDirectory(location) : location;
                    }
                    _assemblyLocation = new DirectoryInfo(baseDir);
                }
                return _assemblyLocation;
            }
            set => _assemblyLocation = value;
        }

        public const string ProductName = "Fluent Uninstaller";
        public const string ShortProductName = "FU";

        public static Version AssemblyVersion =>
            Assembly.GetEntryAssembly()?.GetName().Version
            ?? typeof(AppEnvironment).Assembly.GetName().Version
            ?? new Version(0, 6, 0, 0);

        public static string DisplayVersion
        {
            get
            {
                var ver = AssemblyVersion;
                return $"{ver.Major}.{ver.Minor}.{(ver.Build >= 0 ? ver.Build : 0)}";
            }
        }

        public static bool Is64BitProcess => Environment.Is64BitProcess;

        public static bool IsArm64Process => RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

        public static Uri? HomeServerUri { get; } = null;

        public static string CertificateCacheFilename =>
            Path.Combine(AssemblyLocation.FullName, "CertCache.xml");

        public static string DefaultUninstallListPath =>
            Path.Combine(AssemblyLocation.FullName, AppLinks.DefaultUninstallListFilename);

        public static string InstalledRegistryKeyName
        {
            get
            {
                _installedRegistryKeyName ??= DetectInstalledRegistryKey();
                return _installedRegistryKeyName;
            }
        }

        public static bool IsInstalled
        {
            get => _isInstalled ??= InstalledRegistryKeyName.IsNotEmpty();
            set => _isInstalled = value;
        }

        public static bool IsDebugEnabled(bool debugSetting) => Debugger.IsAttached || debugSetting;

        public static string? GetBundledFilePath(string relativeOrFileName)
        {
            var direct = Path.Combine(AssemblyLocation.FullName, relativeOrFileName);
            if (File.Exists(direct))
                return direct;

            var inAssets = Path.Combine(AssemblyLocation.FullName, "Assets", relativeOrFileName);
            if (File.Exists(inAssets))
                return inAssets;

            var inResources = Path.Combine(AssemblyLocation.FullName, "Resources", relativeOrFileName);
            if (File.Exists(inResources))
                return inResources;

            if (AssemblyLocation.Parent != null)
            {
                var inParent = Path.Combine(AssemblyLocation.Parent.FullName, relativeOrFileName);
                if (File.Exists(inParent))
                    return inParent;
            }

            return null;
        }

        public static string BuildTitleBarText(string baseTitle, bool debugSetting, string? activeListFileName = null, bool hasUnsavedChanges = false)
        {
            var result = $"{baseTitle} v{DisplayVersion}";
            if (!IsInstalled)
                result += " " + Localisable.StrIsPortable;
            if (Is64BitProcess)
                result += " " + Localisable.Str64Bit;
            if (IsArm64Process)
                result += " ARM64";
            if (IsDebugEnabled(debugSetting))
                result += " " + Localisable.StrDebug;

            if (!string.IsNullOrEmpty(activeListFileName) || hasUnsavedChanges)
            {
                var dot = hasUnsavedChanges ? "*" : string.Empty;
                result = $"{result} [{activeListFileName ?? string.Empty}{dot}]";
            }

            return result;
        }

        public static void StartLogCleaner()
        {
            try
            {
                var cleanerPath = GetBundledFilePath(AppLinks.CleanLogsScriptFilename);
                if (string.IsNullOrEmpty(cleanerPath) || !File.Exists(cleanerPath))
                    return;

                var cleanerUri = new Uri(Path.GetFullPath(cleanerPath));
                if (cleanerUri.IsUnc)
                {
                    Process.Start(new ProcessStartInfo(cleanerPath) { UseShellExecute = true });
                }
                else
                {
                    var dir = Path.GetDirectoryName(cleanerPath) ?? AssemblyLocation.FullName;
                    Process.Start(new ProcessStartInfo
                    {
                        WorkingDirectory = dir,
                        FileName = "cmd.exe",
                        Arguments = "/c start /min " + Path.GetFileName(cleanerPath),
                        UseShellExecute = true,
                        WindowStyle = ProcessWindowStyle.Minimized
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
        }

        private static string DetectInstalledRegistryKey()
        {
            const string appId = "f4fef76c-1aa9-441c-af7e-d27f58d898d1";
            const string regUninstallersKeyDirect = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

            try
            {
                using var regKey = Registry.LocalMachine.OpenSubKey(regUninstallersKeyDirect);
                if (regKey == null)
                    return string.Empty;

                var keyNames = regKey.GetSubKeyNames()
                    .Where(x => x.Contains(appId, StringComparison.InvariantCultureIgnoreCase));

                foreach (var keyName in keyNames)
                {
                    using var subKey = regKey.OpenSubKey(keyName, true);
                    var installLocation = subKey?.GetStringSafe(RegistryFactory.RegistryNameInstallLocation);
                    if (string.IsNullOrEmpty(installLocation))
                        continue;

                    if (PathTools.SubPathIsInsideBasePath(installLocation, AssemblyLocation.FullName, true, true))
                    {
                        try
                        {
                            subKey?.SetValue("DisplayVersion", AssemblyVersion.ToString(), RegistryValueKind.String);
                        }
                        catch
                        {
                            // Ignore if lacking write permission
                        }
                        return keyName;
                    }
                }
            }
            catch
            {
                // Portable fallback
            }

            return string.Empty;
        }
    }
}
