using System;
using System.Collections.Generic;
using System.Linq;
using BulkCrapUninstaller.Application.Configuration;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UninstallTools;

namespace BulkCrapUninstaller.Application.ViewModels
{
    public partial class FilterSidebarViewModel : ObservableObject
    {
        public FilterSidebarViewModel(AppSettings settings)
        {
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public AppSettings Settings { get; }

        [ObservableProperty] private bool _hasStoreApps;
        [ObservableProperty] private bool _hasWinFeatures;
        [ObservableProperty] private bool _hasOrphans;
        [ObservableProperty] private bool _hasProtected;
        [ObservableProperty] private bool _hasSystemComponents;
        [ObservableProperty] private bool _hasUpdates;
        [ObservableProperty] private bool _hasInvalid;
        [ObservableProperty] private bool _hasTweaks;

        public event EventHandler? SwitchToAdvancedFilteringRequested;

        public void UpdateAvailableCategories(IEnumerable<ApplicationUninstallerEntry> allUninstallers)
        {
            var list = allUninstallers as IList<ApplicationUninstallerEntry> ?? allUninstallers.ToList();
            HasStoreApps = list.Any(x => x.UninstallerKind == UninstallerType.StoreApp);
            HasWinFeatures = list.Any(x => x.UninstallerKind == UninstallerType.WindowsFeature);
            HasOrphans = list.Any(x => x.IsOrphaned);
            HasProtected = list.Any(x => x.IsProtected);
            HasSystemComponents = list.Any(x => x.SystemComponent);
            HasUpdates = list.Any(x => x.IsUpdate);
            HasInvalid = list.Any(x => !x.IsValid);
            HasTweaks = list.Any(x => x.IsScriptTweak);
        }

        [RelayCommand]
        private void SwitchToAdvancedFiltering()
        {
            SwitchToAdvancedFilteringRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
