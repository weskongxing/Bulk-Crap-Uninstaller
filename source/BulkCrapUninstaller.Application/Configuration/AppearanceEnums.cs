using BulkCrapUninstaller.Application.Resources;
using Klocman.Localising;

namespace BulkCrapUninstaller.Application.Configuration
{
    public enum AppThemeMode
    {
        System = 0,
        Light = 1,
        Dark = 2
    }

    public enum AccentColorMode
    {
        System = 0,
        Custom = 1
    }

    public enum WindowBackdropMaterial
    {
        Mica = 0,
        MicaAlt = 1,
        Acrylic = 2,
        ThinAcrylic = 3
    }

    public enum ListSortDirectionMode
    {
        None = 0,
        Ascending = 1,
        Descending = 2
    }

    public enum UninstallerListDoubleClickAction
    {
        [LocalisedName(typeof(Localisable), nameof(Localisable.UninstallerListDoubleClickAction_DoNothing))]
        DoNothing = 0,

        [LocalisedName(typeof(Localisable), nameof(Localisable.UninstallerListDoubleClickAction_Properties))]
        OpenProperties = 1,

        [LocalisedName(typeof(Localisable), nameof(Localisable.UninstallerListDoubleClickAction_Uninstall))]
        Uninstall = 2
    }
}
