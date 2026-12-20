/*
    Copyright (c) 2017 Marcin Szeniak (https://github.com/Klocman/)
    Apache License Version 2.0
*/

namespace UninstallTools.Factory.InfoAdders
{
    public class BasicIconGetter : IMissingInfoAdder
    {
        public void AddMissingInformation(ApplicationUninstallerEntry entry)
        {
            if (entry.IconBitmap != null)
                return;

            // Reject poisoned DisplayIcon values pointing to our own app/helper binaries (e.g. UniversalUninstaller.exe)
            if (!string.IsNullOrEmpty(entry.DisplayIcon) &&
                UninstallToolsGlobalConfig.IsOwnHelperBinary(entry.DisplayIcon, entry.InstallLocation))
            {
                entry.DisplayIcon = null;
                return;
            }

            // Check for any specified icons
            if (!string.IsNullOrEmpty(entry.DisplayIcon) &&
                !ApplicationEntryTools.PathPointsToMsiExec(entry.DisplayIcon))
            {
                if (UninstallToolsGlobalConfig.TryParseIconLocation(entry.DisplayIcon, out var resultFilename, out var iconIndex) &&
                    !ApplicationEntryTools.PathPointsToMsiExec(resultFilename) &&
                    !UninstallToolsGlobalConfig.IsOwnHelperBinary(resultFilename, entry.InstallLocation))
                {
                    var icon = UninstallToolsGlobalConfig.TryExtractIcon(resultFilename, iconIndex);
                    if (icon != null)
                    {
                        entry.DisplayIcon = resultFilename;
                        entry.IconBitmap = icon;
                    }
                }
            }
        }

        public string[] RequiredValueNames { get; } = {
            nameof(ApplicationUninstallerEntry.DisplayIcon)
        };

        public bool RequiresAllValues { get; } = true;
        public bool AlwaysRun { get; } = false;

        public string[] CanProduceValueNames { get; } = {
            nameof(ApplicationUninstallerEntry.DisplayIcon),
            nameof(ApplicationUninstallerEntry.IconBitmap)
        };
        public InfoAdderPriority Priority { get; } = InfoAdderPriority.RunFirst;
    }
}
