using System;
using System.IO;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Resources;
using BulkCrapUninstaller.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BulkCrapUninstaller.Application.ViewModels
{
    public partial class AboutViewModel : ObservableObject
    {
        private readonly IProcessLauncher _processLauncher;

        public AboutViewModel(IProcessLauncher processLauncher)
        {
            _processLauncher = processLauncher ?? throw new ArgumentNullException(nameof(processLauncher));
        }

        public string ProductName => AppEnvironment.ProductName;
        public string VersionString => AppEnvironment.DisplayVersion;
        public string Architecture => AppEnvironment.IsArm64Process ? "ARM64" : (AppEnvironment.Is64BitProcess ? "x64" : "x86");
        public string DeploymentMode => AppEnvironment.IsInstalled ? "Installed" : "Portable";
        public string Copyright => "Copyright Apache-2.0 © Fluent Uninstaller Contributors";
        public string HomepageUrl => AppLinks.HomepageUrl;
        public string GithubUrl => AppLinks.GithubLink;
        public string TranslateUrl => AppLinks.TranslateLink;

        public string ReadBundledDocument(string filename)
        {
            var path = AppEnvironment.GetBundledFilePath(filename);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                try { return File.ReadAllText(path); } catch { }
            }
            return string.Empty;
        }

        [RelayCommand]
        public void OpenHomepage() => _processLauncher.OpenUrl(AppLinks.HomepageUrl);

        [RelayCommand]
        public void OpenGithub() => _processLauncher.OpenUrl(AppLinks.GithubLink);

        [RelayCommand]
        public void OpenTranslate() => _processLauncher.OpenUrl(AppLinks.TranslateLink);

        [RelayCommand]
        public void OpenFeedback() => _processLauncher.OpenUrl(AppLinks.SubmitFeedbackLink);

        [RelayCommand]
        public void OpenLicenseFile()
        {
            var path = AppEnvironment.GetBundledFilePath(AppLinks.LicenceFilename);
            if (!string.IsNullOrEmpty(path))
                _processLauncher.StartProcess(path, useShellExecute: true);
        }

        [RelayCommand]
        public void OpenPrivacyPolicyFile()
        {
            var path = AppEnvironment.GetBundledFilePath(AppLinks.PrivacyPolicyFilename);
            if (!string.IsNullOrEmpty(path))
                _processLauncher.StartProcess(path, useShellExecute: true);
        }
    }
}
