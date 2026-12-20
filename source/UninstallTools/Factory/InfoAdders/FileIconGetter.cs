/*
    Copyright (c) 2017 Marcin Szeniak (https://github.com/Klocman/)
    Apache License Version 2.0
*/

using System;
using System.IO;
using System.Linq;
using Klocman.Tools;

namespace UninstallTools.Factory.InfoAdders
{
    public class FileIconGetter : IMissingInfoAdder
    {
        public string[] RequiredValueNames { get; } = {
            nameof(ApplicationUninstallerEntry.UninstallerFullFilename),
            nameof(ApplicationUninstallerEntry.SortedExecutables)
        };

        public bool RequiresAllValues { get; } = false;
        public bool AlwaysRun { get; } = false;

        public string[] CanProduceValueNames { get; } = {
            nameof(ApplicationUninstallerEntry.DisplayIcon),
            nameof(ApplicationUninstallerEntry.IconBitmap)
        };
        public InfoAdderPriority Priority { get; } = InfoAdderPriority.RunLast;

        /// <summary>
        ///     Run after DisplayIcon, DisplayName, UninstallerKind, InstallLocation, UninstallString have been initialized.
        /// </summary>
        public void AddMissingInformation(ApplicationUninstallerEntry entry)
        {
            if (entry.IconBitmap != null)
                return;

            // SdbInst uninstallers do not have any executables to check
            if (entry.UninstallerKind == UninstallerType.SdbInst)
                return;

            // 1. Try getting an icon from the app's discovered executables (never from our own helper binaries)
            if (entry.SortedExecutables != null)
            {
                foreach (var executablePath in entry.SortedExecutables)
                {
                    if (UninstallToolsGlobalConfig.IsOwnHelperBinary(executablePath, entry.InstallLocation))
                        continue;

                    var exeIcon = UninstallToolsGlobalConfig.TryExtractAssociatedIcon(executablePath);
                    if (exeIcon != null)
                    {
                        entry.DisplayIcon = executablePath;
                        entry.IconBitmap = exeIcon;
                        return;
                    }
                }
            }

            // 2. Fallback: look for top-level app executables in InstallLocation (e.g. unregistered/portable apps like VS Code)
            if (!string.IsNullOrWhiteSpace(entry.InstallLocation) &&
                Directory.Exists(entry.InstallLocation) &&
                !UninstallToolsGlobalConfig.IsSystemDirectory(entry.InstallLocation) &&
                !PathTools.PathsEqual(entry.InstallLocation, UninstallToolsGlobalConfig.AssemblyLocation))
            {
                try
                {
                    var exes = Directory.EnumerateFiles(entry.InstallLocation, "*.exe", SearchOption.TopDirectoryOnly)
                        .Where(p => !UninstallToolsGlobalConfig.IsOwnHelperBinary(p, entry.InstallLocation))
                        .OrderBy(p =>
                        {
                            var name = Path.GetFileNameWithoutExtension(p) ?? string.Empty;
                            if (name.StartsWith("unins", StringComparison.OrdinalIgnoreCase) ||
                                name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                name.StartsWith("setup", StringComparison.OrdinalIgnoreCase) ||
                                name.StartsWith("update", StringComparison.OrdinalIgnoreCase))
                                return 2;
                            if (!string.IsNullOrEmpty(entry.DisplayName) &&
                                entry.DisplayName.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                                return 0;
                            return 1;
                        })
                        .Take(6);

                    foreach (var exePath in exes)
                    {
                        var exeIcon = UninstallToolsGlobalConfig.TryExtractAssociatedIcon(exePath);
                        if (exeIcon != null)
                        {
                            entry.DisplayIcon = exePath;
                            entry.IconBitmap = exeIcon;
                            return;
                        }
                    }
                }
                catch
                {
                    // Ignore inaccessible directories
                }
            }

            // 3. Last resort: uninstaller executable, ONLY if it is NOT SimpleDelete (UniversalUninstaller.exe),
            // NOT msiexec.exe, and NOT one of Fluent Uninstaller's own helper binaries.
            if (entry.UninstallerKind != UninstallerType.SimpleDelete &&
                !string.IsNullOrWhiteSpace(entry.UninstallerFullFilename) &&
                !ApplicationEntryTools.PathPointsToMsiExec(entry.UninstallerFullFilename) &&
                !UninstallToolsGlobalConfig.IsOwnHelperBinary(entry.UninstallerFullFilename, entry.InstallLocation))
            {
                var uninsIcon = UninstallToolsGlobalConfig.TryExtractAssociatedIcon(entry.UninstallerFullFilename);
                if (uninsIcon != null)
                {
                    entry.DisplayIcon = entry.UninstallerFullFilename;
                    entry.IconBitmap = uninsIcon;
                }
            }
        }
    }
}
