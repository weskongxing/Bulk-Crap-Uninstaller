using System;

namespace BulkCrapUninstaller.Application.Configuration
{
    public interface ISettingsService
    {
        AppSettings Settings { get; }
        string SettingsFilePath { get; }
        bool IsAfterUpgrade { get; }

        void Load();
        void LoadFromXml(string xmlContent);
        void Save();
        void SaveAsJson(string jsonFilePath);
        void LoadFromJson(string jsonFilePath);
        void Reset();
        void SyncToUninstallToolsGlobalConfig();

        event EventHandler? SettingsLoaded;
        event EventHandler? SettingsSaved;
    }
}
