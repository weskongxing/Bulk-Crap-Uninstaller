using System;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BulkCrapUninstaller.Application.ViewModels
{
    public partial class DebugViewModel : ObservableObject
    {
        private readonly ISettingsService _settingsService;
        private readonly IDialogService _dialogService;
        private readonly IWindowService _windowService;
        private readonly CertificateVerificationService _certificateService;

        public DebugViewModel(
            ISettingsService settingsService,
            IDialogService dialogService,
            IWindowService windowService,
            CertificateVerificationService certificateService)
        {
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
            _certificateService = certificateService ?? throw new ArgumentNullException(nameof(certificateService));
        }

        public AppSettings Settings => _settingsService.Settings;
        public string SettingsFilePath => _settingsService.SettingsFilePath;
        public string AssemblyLocation => AppEnvironment.AssemblyLocation.FullName;
        public string Version => AppEnvironment.AssemblyVersion.ToString();
        public int PendingCertChecks => _certificateService.RemainingCount;

        [RelayCommand]
        public async Task TriggerTestExceptionAsync()
        {
            await _dialogService.ShowCrashReportAsync(new InvalidOperationException("Debug test exception triggered from DebugWindow.")).ConfigureAwait(false);
        }

        [RelayCommand]
        public async Task OpenFirstStartWizardAsync()
        {
            await _windowService.ShowFirstStartWizardAsync(canCancel: true).ConfigureAwait(false);
        }

        [RelayCommand]
        public async Task OpenNewsDialogAsync()
        {
            await _windowService.ShowNewsDialogAsync().ConfigureAwait(false);
        }

        [RelayCommand]
        public async Task ShowTestWalkAwayAsync()
        {
            await _dialogService.ShowCanWalkAwayInfoAsync().ConfigureAwait(false);
        }

        [RelayCommand]
        public void ForceGarbageCollect()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }
}
