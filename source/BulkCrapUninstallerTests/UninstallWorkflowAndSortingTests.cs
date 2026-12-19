using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Models;
using BulkCrapUninstaller.Application.Services;
using BulkCrapUninstaller.Application.ViewModels;
using Klocman;
using Klocman.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UninstallTools;
using UninstallTools.Uninstaller;

namespace BulkCrapUninstallerTests
{
    [TestClass]
    public class UninstallWorkflowAndSortingTests
    {
        [TestMethod]
        public void SortIntelligently_RunsSimpleDeleteLastAndLoudBeforeSilent()
        {
            var simpleDelete = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "Simple", UninstallerKind = UninstallerType.SimpleDelete, EstimatedSize = FileSize.FromKilobytes(500_000) },
                isSilentPossible: false, UninstallStatus.Waiting);

            var silentLarge = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "SilentLarge", UninstallerKind = UninstallerType.Nsis, EstimatedSize = FileSize.FromKilobytes(500_000) },
                isSilentPossible: true, UninstallStatus.Waiting);

            var loudSmall = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "LoudSmall", UninstallerKind = UninstallerType.Nsis, EstimatedSize = FileSize.FromKilobytes(50) },
                isSilentPossible: false, UninstallStatus.Waiting);

            var sorted = UninstallWorkflowService.SortIntelligently(new[] { simpleDelete, silentLarge, loudSmall }).ToList();

            Assert.AreEqual("LoudSmall", sorted[0].UninstallerEntry.DisplayName);
            Assert.AreEqual("SilentLarge", sorted[1].UninstallerEntry.DisplayName);
            Assert.AreEqual("Simple", sorted[2].UninstallerEntry.DisplayName);
        }

        [TestMethod]
        public void SortIntelligently_OrdersRegularBeforeUpdatesSystemComponentsAndProtected()
        {
            var prot = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "Protected", IsProtected = true, UninstallerKind = UninstallerType.Msiexec },
                isSilentPossible: true, UninstallStatus.Waiting);
            var sys = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "SysComp", SystemComponent = true, UninstallerKind = UninstallerType.Msiexec },
                isSilentPossible: true, UninstallStatus.Waiting);
            var upd = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "Update", IsUpdate = true, UninstallerKind = UninstallerType.Msiexec },
                isSilentPossible: true, UninstallStatus.Waiting);
            var regular = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "Regular", UninstallerKind = UninstallerType.Nsis },
                isSilentPossible: true, UninstallStatus.Waiting);

            var sorted = UninstallWorkflowService.SortIntelligently(new[] { upd, prot, sys, regular }).ToList();

            Assert.AreEqual("Regular", sorted[0].UninstallerEntry.DisplayName);
            Assert.AreEqual("Protected", sorted[1].UninstallerEntry.DisplayName);
            Assert.AreEqual("SysComp", sorted[2].UninstallerEntry.DisplayName);
            Assert.AreEqual("Update", sorted[3].UninstallerEntry.DisplayName);
        }

        [TestMethod]
        public void SortIntelligently_PrioritizesMsiWithinSameSizeBucketAndLargerSizesFirst()
        {
            // Both ~200 KB -> Log10(200)+1 = 3.3 -> Floor=3 -> Round(3/4)=1 bucket
            var nsis = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "NSIS_250KB", UninstallerKind = UninstallerType.Nsis, EstimatedSize = FileSize.FromKilobytes(250) },
                isSilentPossible: true, UninstallStatus.Waiting);
            var msi = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "MSI_150KB", UninstallerKind = UninstallerType.Msiexec, EstimatedSize = FileSize.FromKilobytes(150) },
                isSilentPossible: true, UninstallStatus.Waiting);
            // ~500 MB -> Log10(500000)+1 = 6.7 -> Floor=6 -> Round(6/4)=2 bucket
            var huge = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "Huge_500MB", UninstallerKind = UninstallerType.Nsis, EstimatedSize = FileSize.FromKilobytes(500_000) },
                isSilentPossible: true, UninstallStatus.Waiting);

            var sorted = UninstallWorkflowService.SortIntelligently(new[] { nsis, msi, huge }).ToList();

            Assert.AreEqual("Huge_500MB", sorted[0].UninstallerEntry.DisplayName);
            Assert.AreEqual("MSI_150KB", sorted[1].UninstallerEntry.DisplayName);
            Assert.AreEqual("NSIS_250KB", sorted[2].UninstallerEntry.DisplayName);
        }

        [TestMethod]
        public async Task RunBulkUninstallAsync_ProtectedItems_CancelAbortsAndContinueStripsProtected()
        {
            var settings = new AppSettings
            {
                AdvancedDisableProtection = false,
                AdvancedSimulate = true,
                MessagesRestorePoints = YesNoAsk.No,
                MessagesRemoveJunk = YesNoAsk.No
            };

            var dialog = new FakeDialogService { ProtectedItemsResponse = DialogResultChoice.Cancel };
            var progress = new FakeProgressService();
            var window = new FakeWindowService();
            var launcher = new FakeProcessLauncher();
            var workflow = new UninstallWorkflowService(
                settings, dialog, progress, window, new FakeFilePickerService(),
                launcher, new FakeProcessInspectorService(), new JunkCleanupService(settings));

            var protectedApp = new ApplicationUninstallerEntry { DisplayName = "ProtectedApp", IsProtected = true, IsValid = true, UninstallString = "uninst.exe" };
            var normalApp = new ApplicationUninstallerEntry { DisplayName = "NormalApp", IsProtected = false, IsValid = true, UninstallString = "uninst.exe" };

            // 1. Cancel aborts completely
            var cancelled = await workflow.RunBulkUninstallAsync(new[] { protectedApp, normalApp }, new[] { protectedApp, normalApp }, quiet: false);
            Assert.IsFalse(cancelled);
            Assert.AreEqual(1, dialog.ProtectedWarningCallCount);

            // 2. Continue strips protectedApp and passes only normalApp to wizard
            dialog.ProtectedItemsResponse = DialogResultChoice.Yes;
            IReadOnlyList<ApplicationUninstallerEntry>? wizardReceived = null;
            window.WizardHandler = (selected, _, _) =>
            {
                wizardReceived = selected;
                return selected.Select(s => new BulkUninstallEntry(s, false, UninstallStatus.Waiting)).ToList();
            };

            var ok = await workflow.RunBulkUninstallAsync(new[] { protectedApp, normalApp }, new[] { protectedApp, normalApp }, quiet: false);
            Assert.IsTrue(ok);
            Assert.IsNotNull(wizardReceived);
            Assert.HasCount(1, wizardReceived);
            Assert.AreEqual("NormalApp", wizardReceived[0].DisplayName);
        }

        [TestMethod]
        public async Task RunBulkUninstallAsync_SimulateTrue_RunsPreAndPostCommandsAndRefreshesList()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "BCU_PrePost_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var preScript = Path.Combine(tempDir, "pre.bat");
            var postScript = Path.Combine(tempDir, "post.bat");
            File.WriteAllText(preScript, "@echo pre");
            File.WriteAllText(postScript, "@echo post");

            try
            {
                var settings = new AppSettings
                {
                    AdvancedSimulate = true,
                    MessagesRestorePoints = YesNoAsk.No,
                    MessagesRemoveJunk = YesNoAsk.No,
                    ExternalEnable = true,
                    ExternalPreCommands = $"\"{preScript}\" --arg1",
                    ExternalPostCommands = $"\"{postScript}\" --arg2"
                };

                var dialog = new FakeDialogService();
                var progress = new FakeProgressService();
                var window = new FakeWindowService();
                var launcher = new FakeProcessLauncher();
                var workflow = new UninstallWorkflowService(
                    settings, dialog, progress, window, new FakeFilePickerService(),
                    launcher, new FakeProcessInspectorService(), new JunkCleanupService(settings));

                var refreshCount = 0;
                workflow.ListRefreshRequested += (_, _) => refreshCount++;

                var app = new ApplicationUninstallerEntry
                {
                    DisplayName = "SimulatedApp",
                    IsValid = true,
                    UninstallString = "fake_uninstaller.exe",
                    QuietUninstallString = "fake_uninstaller.exe /S"
                };

                var result = await workflow.RunBulkUninstallAsync(new[] { app }, new[] { app }, quiet: true);

                Assert.IsTrue(result);
                Assert.AreEqual(1, refreshCount);
                Assert.IsTrue(window.MainWindowVisible);
                CollectionAssert.Contains(window.VisibilityHistory, false);
                Assert.HasCount(2, launcher.ExecutedCommands);
                Assert.AreEqual(preScript, launcher.ExecutedCommands[0].FileName);
                Assert.AreEqual(postScript, launcher.ExecutedCommands[1].FileName);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public async Task RunExternalCommandsAsync_MissingFile_ReportsErrorWithoutThrowing()
        {
            var settings = new AppSettings();
            var dialog = new FakeDialogService();
            var launcher = new FakeProcessLauncher();
            var workflow = new UninstallWorkflowService(
                settings, dialog, new FakeProgressService(), new FakeWindowService(),
                new FakeFilePickerService(), launcher, new FakeProcessInspectorService(), new JunkCleanupService(settings));

            await workflow.RunExternalCommandsAsync(@"C:\NonExistent_BCU_Path\missing_tool.exe /silent");

            Assert.IsEmpty(launcher.ExecutedCommands);
            Assert.HasCount(1, dialog.ErrorMessages);
        }

        [TestMethod]
        public async Task UninstallWizardViewModel_AllFiveStepsNavigableAndFinalBeginUninstallEnabled()
        {
            var settings = new AppSettings
            {
                AdvancedSimulate = true,
                MessagesRestorePoints = YesNoAsk.No,
                MessagesRemoveJunk = YesNoAsk.No
            };
            var inspector = new FakeProcessInspectorService { RelatedPids = Array.Empty<int>() };
            var wizard = new UninstallWizardViewModel(settings, inspector);

            var app = new ApplicationUninstallerEntry
            {
                DisplayName = "StandaloneApp",
                Publisher = "SoloDev",
                IsValid = true,
                EstimatedSize = FileSize.FromKilobytes(4096),
                UninstallString = "uninst.exe"
            };

            wizard.Initialize(new[] { app }, new[] { app }, quiet: false);

            // Step 0 (1/5): Always starts at Step 0 even when there are no related apps (never silently skips)
            Assert.IsFalse(wizard.HasRelatedApps);
            Assert.AreEqual(0, wizard.CurrentStep);
            Assert.IsFalse(wizard.CanGoBack);
            Assert.IsTrue(wizard.CanGoNext);
            Assert.IsFalse(string.IsNullOrWhiteSpace(wizard.NoRelatedAppsMessage));
            Assert.HasCount(1, wizard.TaskEntries);

            // Step 0 -> Step 1 (Confirmation)
            wizard.GoNext();
            Assert.AreEqual(1, wizard.CurrentStep);
            Assert.IsTrue(wizard.CanGoBack);
            Assert.IsTrue(wizard.CanGoNext);

            // Step 1 -> Step 2 (Running processes: never silently skips even when empty)
            wizard.GoNext();
            Assert.AreEqual(2, wizard.CurrentStep);
            Assert.IsFalse(wizard.HasRunningProcesses);
            Assert.IsFalse(string.IsNullOrWhiteSpace(wizard.NoRunningProcessesMessage));

            // Step 2 -> Step 3 (Settings) -> Step 4 (Final Summary)
            wizard.GoNext();
            Assert.AreEqual(3, wizard.CurrentStep);
            wizard.GoNext();
            Assert.AreEqual(4, wizard.CurrentStep);
            Assert.IsTrue(wizard.IsFinalStep);
            Assert.IsTrue(wizard.HasConfirmedItems);
            Assert.IsTrue(wizard.CanBeginUninstall);
            Assert.IsTrue(wizard.CanProceed);
            Assert.Contains("StandaloneApp", wizard.SummaryAppNames);
            Assert.AreEqual(BulkCrapUninstaller.Application.Resources.UiStrings.GetString("UI.Wizard.Simulating", "Simulating"), wizard.SummaryOther);

            // Stepping backward visits all steps 4 -> 3 -> 2 -> 1 -> 0 without skipping
            wizard.GoPrevious();
            Assert.AreEqual(3, wizard.CurrentStep);
            wizard.GoPrevious();
            Assert.AreEqual(2, wizard.CurrentStep);
            wizard.GoPrevious();
            Assert.AreEqual(1, wizard.CurrentStep);
            wizard.GoPrevious();
            Assert.AreEqual(0, wizard.CurrentStep);

            // Return to Step 4 and verify unchecking all items disables BeginUninstall, re-checking re-enables it
            wizard.GoNext();
            wizard.GoNext();
            wizard.GoNext();
            wizard.GoNext();
            Assert.AreEqual(4, wizard.CurrentStep);

            wizard.TaskEntries[0].IsSelected = false;
            wizard.NotifyTaskSelectionChanged();
            Assert.IsFalse(wizard.HasConfirmedItems);
            Assert.IsFalse(wizard.CanBeginUninstall);
            Assert.IsFalse(wizard.CanProceed);

            wizard.TaskEntries[0].IsSelected = true;
            wizard.NotifyTaskSelectionChanged();
            Assert.IsTrue(wizard.HasConfirmedItems);
            Assert.IsTrue(wizard.CanBeginUninstall);
            Assert.IsTrue(wizard.CanProceed);

            wizard.BeginUninstall();
            Assert.IsTrue(wizard.IsCompleted);
            Assert.IsNotNull(wizard.ConfirmedResults);
            Assert.IsNotNull(wizard.ResultEntries);
            Assert.HasCount(1, wizard.ConfirmedResults);
            Assert.HasCount(1, wizard.ResultEntries);

            // End-to-end simulated bulk uninstall using wizard's ConfirmedResults
            var window = new FakeWindowService
            {
                WizardHandler = (_, _, _) => wizard.ConfirmedResults
            };
            var workflow = new UninstallWorkflowService(
                settings,
                new FakeDialogService(),
                new FakeProgressService(),
                window,
                new FakeFilePickerService(),
                new FakeProcessLauncher(),
                inspector,
                new JunkCleanupService(settings));

            var ranOk = await workflow.RunBulkUninstallAsync(new[] { app }, new[] { app }, quiet: false);
            Assert.IsTrue(ranOk, "Simulated bulk uninstall with wizard results must succeed end-to-end.");
        }

        [TestMethod]
        public void UninstallWizardViewModel_StopsAtStep2WhenRunningProcessesDetected()
        {
            var settings = new AppSettings();
            var inspector = new FakeProcessInspectorService
            {
                RelatedPids = new[] { 4242 },
                Processes = new List<RunningProcessItem> { new(4242, "TargetApp", "TargetApp Window", @"C:\Apps\TargetApp.exe") }
            };
            var wizard = new UninstallWizardViewModel(settings, inspector);

            var app = new ApplicationUninstallerEntry { DisplayName = "TargetApp", IsValid = true, UninstallString = "uninst.exe" };
            wizard.Initialize(new[] { app }, new[] { app }, quiet: false);

            Assert.AreEqual(0, wizard.CurrentStep);
            wizard.GoNext();
            Assert.AreEqual(1, wizard.CurrentStep);
            wizard.GoNext();

            Assert.AreEqual(2, wizard.CurrentStep);
            Assert.IsTrue(wizard.HasRunningProcesses);
            Assert.HasCount(1, wizard.RunningProcesses);
            Assert.AreEqual(4242, wizard.RunningProcesses[0].ProcessId);
        }

        [TestMethod]
        public void UninstallProgressViewModel_ShouldShowWalkAway_DetectsLoudFinishedWithSilentRemaining()
        {
            var loudDone = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "LoudDone" },
                isSilentPossible: false, UninstallStatus.Completed);
            var silentWaiting = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "SilentWaiting" },
                isSilentPossible: true, UninstallStatus.Waiting);
            var loudStillRunning = new BulkUninstallEntry(
                new ApplicationUninstallerEntry { DisplayName = "LoudRunning" },
                isSilentPossible: false, UninstallStatus.Uninstalling);

            Assert.IsTrue(UninstallProgressViewModel.ShouldShowWalkAway(new[] { loudDone, silentWaiting }));
            Assert.IsFalse(UninstallProgressViewModel.ShouldShowWalkAway(new[] { loudDone, loudStillRunning, silentWaiting }));
            Assert.IsFalse(UninstallProgressViewModel.ShouldShowWalkAway(new[] { silentWaiting }));
        }

        [TestMethod]
        public async Task UninstallProgressViewModel_FailedSilentEntry_PromptsAndRetriesAsLoud()
        {
            var settings = new AppSettings { AdvancedSimulate = true, UninstallPreventShutdown = true };
            var dialog = new FakeDialogService { RetryFailedQuietAsLoudResponse = true };
            var window = new FakeWindowService();
            var power = new FakeSystemPowerService();
            var launcher = new FakeProcessLauncher();

            var failedSilentEntry = new BulkUninstallEntry(
                new ApplicationUninstallerEntry
                {
                    DisplayName = "SilentFailApp",
                    IsValid = true,
                    UninstallString = "uninst.exe",
                    QuietUninstallString = "uninst.exe /S"
                },
                isSilentPossible: true,
                UninstallStatus.Failed);

            var config = new BulkUninstallConfiguration(
                false,
                true,
                true,
                false,
                false);

            var task = UninstallManager.CreateBulkUninstallTask(new List<BulkUninstallEntry> { failedSilentEntry }, config);

            // Verify GetFailedSilentEntries identifies the failed quiet item
            var detected = UninstallProgressViewModel.GetFailedSilentEntries(task);
            Assert.HasCount(1, detected);

            using var vm = new UninstallProgressViewModel(settings, dialog, window, power, launcher);
            vm.AttachTask(task, _ => Task.FromResult(false));
            task.Start();

            // Allow async HandleFinishedAsync retry flow (simulate=true) to run and finish
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while ((!vm.IsFinished || failedSilentEntry.IsSilentPossible) && DateTime.UtcNow < deadline)
                await Task.Delay(50);

            Assert.AreEqual(1, dialog.RetryFailedQuietPromptCount);
            Assert.IsFalse(failedSilentEntry.IsSilentPossible, "Failed silent entry should be switched to loud mode on retry.");
            Assert.AreEqual(UninstallStatus.Completed, failedSilentEntry.CurrentStatus);
            Assert.IsGreaterThanOrEqualTo(1, power.PreventSleepCount);
            Assert.IsGreaterThanOrEqualTo(1, power.FlashCount);
            Assert.IsGreaterThanOrEqualTo(1, power.SoundCount);
        }

        [TestMethod]
        public void UninstallProgressViewModel_ApplyLiveConcurrencySettings_UpdatesTask()
        {
            var settings = new AppSettings
            {
                UninstallConcurrency = true,
                UninstallConcurrentMaxCount = 5,
                UninstallConcurrentOneLoud = false
            };

            var entry = new BulkUninstallEntry(new ApplicationUninstallerEntry { DisplayName = "App" }, true, UninstallStatus.Waiting);
            var task = UninstallManager.CreateBulkUninstallTask(
                new List<BulkUninstallEntry> { entry },
                new BulkUninstallConfiguration(false, true, true, false, false));

            using var vm = new UninstallProgressViewModel(
                settings, new FakeDialogService(), new FakeWindowService(), new FakeSystemPowerService(), new FakeProcessLauncher());
            vm.AttachTask(task, _ => Task.FromResult(false));

            vm.ApplyLiveConcurrencySettings();
            Assert.AreEqual(5, task.ConcurrentUninstallerCount);
            Assert.IsFalse(task.OneLoudLimit);

            settings.UninstallConcurrency = false;
            vm.ApplyLiveConcurrencySettings();
            Assert.AreEqual(1, task.ConcurrentUninstallerCount);
        }

        [TestMethod]
        public async Task UninstallWizardViewModel_AsyncNavigation_CachesProcessScanForFastBackNext()
        {
            var settings = new AppSettings { AdvancedSimulate = true };
            var inspector = new FakeProcessInspectorService
            {
                RelatedPids = new[] { 9001 },
                Processes = new List<RunningProcessItem> { new(9001, "FastApp", "FastApp Window", @"C:\Apps\FastApp.exe") }
            };
            var wizard = new UninstallWizardViewModel(settings, inspector);
            var app = new ApplicationUninstallerEntry
            {
                DisplayName = "FastApp",
                InstallLocation = @"C:\Apps\FastApp",
                IsValid = true,
                UninstallString = "uninst.exe"
            };

            await wizard.InitializeAsync(new[] { app }, new[] { app }, quiet: false);
            Assert.AreEqual(0, wizard.CurrentStep);

            // Step 0 -> Step 1 -> Step 2 (scans processes once, or uses pre-warmed cache)
            await wizard.GoNextAsync();
            Assert.AreEqual(1, wizard.CurrentStep);
            await wizard.GoNextAsync();
            Assert.AreEqual(2, wizard.CurrentStep);
            Assert.HasCount(1, wizard.RunningProcesses);

            var callsAfterFirstScan = inspector.GetRelatedProcessIdsCallCount;
            Assert.IsGreaterThanOrEqualTo(1, callsAfterFirstScan);

            // Navigating Step 2 -> Step 3 -> Step 2 -> Step 1 -> Step 2 must hit cache (0 additional scans)
            await wizard.GoNextAsync();
            Assert.AreEqual(3, wizard.CurrentStep);
            await wizard.GoPreviousAsync();
            Assert.AreEqual(2, wizard.CurrentStep);
            await wizard.GoPreviousAsync();
            Assert.AreEqual(1, wizard.CurrentStep);
            await wizard.GoNextAsync();
            Assert.AreEqual(2, wizard.CurrentStep);

            Assert.AreEqual(callsAfterFirstScan, inspector.GetRelatedProcessIdsCallCount, "Repeated Back/Next transitions must reuse cached process scan results.");

            // Explicit manual refresh bypasses cache and rescans
            await wizard.RefreshRunningProcessesAsync();
            Assert.AreEqual(callsAfterFirstScan + 1, inspector.GetRelatedProcessIdsCallCount);
        }

        [TestMethod]
        public async Task StartupManagerViewModel_LoadItemsAsync_RaisesSingleFilteredItemsChangedWithSnapshot()
        {
            var entries = Enumerable.Range(1, 150)
                .Select(i => (UninstallTools.Startup.StartupEntryBase)new DummyStartupEntry($"StartupApp_{i:D3}"))
                .ToList();

            var startupSvc = new FakeStartupItemsService { Items = entries };
            var vm = new StartupManagerViewModel(
                startupSvc,
                new ExportService(),
                new FakeDialogService(),
                new FakeFilePickerService(),
                new FakeClipboardService(),
                new FakeProcessLauncher());

            var snapshotEvents = 0;
            vm.FilteredItemsChanged += (_, _) => snapshotEvents++;

            await vm.LoadItemsAsync();

            Assert.AreEqual(1, snapshotEvents, "Loading 150 startup entries must fire FilteredItemsChanged exactly once (preventing DispatcherQueue storm).");
            Assert.HasCount(150, vm.CurrentFilteredSnapshot);
            Assert.IsFalse(vm.IsLoading);
            Assert.IsFalse(string.IsNullOrWhiteSpace(vm.StatusText));

            // Search filtering fires exactly one more notification
            vm.SearchQuery = "StartupApp_042";
            Assert.AreEqual(2, snapshotEvents);
            Assert.HasCount(1, vm.CurrentFilteredSnapshot);
            Assert.AreEqual("StartupApp_042", vm.CurrentFilteredSnapshot[0].ProgramName);
        }

        [TestMethod]
        public async Task StartupManagerViewModel_EnableAndDisable_MutatesEntryAndRefreshesLocalizedStatus()
        {
            var entry = new DummyStartupEntry("AutoStartTool") { Disabled = false };
            var startupSvc = new FakeStartupItemsService { Items = new UninstallTools.Startup.StartupEntryBase[] { entry } };
            var vm = new StartupManagerViewModel(
                startupSvc,
                new ExportService(),
                new FakeDialogService(),
                new FakeFilePickerService(),
                new FakeClipboardService(),
                new FakeProcessLauncher());

            var snapshotEvents = 0;
            vm.FilteredItemsChanged += (_, _) => snapshotEvents++;

            await vm.LoadItemsAsync();
            Assert.HasCount(1, vm.CurrentFilteredSnapshot);
            var model = vm.CurrentFilteredSnapshot[0];
            Assert.IsTrue(model.IsEnabled);
            var enabledText = model.StatusText;
            Assert.IsFalse(string.IsNullOrWhiteSpace(enabledText));

            vm.UpdateSelection(new[] { model });
            Assert.IsTrue(vm.HasSelection);

            // Disable
            await vm.DisableSelectedCommand.ExecuteAsync(null);
            Assert.IsTrue(entry.Disabled, "DisableSelectedCommand must set StartupEntryBase.Disabled = true.");
            Assert.IsFalse(model.IsEnabled, "Model.IsEnabled must reflect disabled state after Refresh().");
            Assert.AreNotEqual(enabledText, model.StatusText, "Localized StatusText must update when disabled.");
            Assert.IsGreaterThanOrEqualTo(2, snapshotEvents);

            // Re-enable
            await vm.EnableSelectedCommand.ExecuteAsync(null);
            Assert.IsFalse(entry.Disabled, "EnableSelectedCommand must set StartupEntryBase.Disabled = false.");
            Assert.IsTrue(model.IsEnabled, "Model.IsEnabled must reflect enabled state after Refresh().");
            Assert.AreEqual(enabledText, model.StatusText, "Localized StatusText must return to enabled string.");
            Assert.IsGreaterThanOrEqualTo(3, snapshotEvents);
        }

        [TestMethod]
        public void MainViewModel_ToolsCommands_InvokeProgramsAndFeaturesAndSystemRestoreWithFallbacks()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "BCU_MainVmTools_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var settingsSvc = new PortableSettingsService(Path.Combine(tempDir, "tools.settings"));
                var locSvc = new BulkCrapUninstaller.Application.Localization.LocalizationService(settingsSvc);
                var launcher = new FakeProcessLauncher();
                var dialog = new FakeDialogService();
                var picker = new FakeFilePickerService();
                var mapper = new ApplicationPresentationMapper(settingsSvc.Settings);
                var workflow = new UninstallWorkflowService(
                    settingsSvc.Settings,
                    dialog,
                    new FakeProgressService(),
                    new FakeWindowService(),
                    picker,
                    launcher,
                    new FakeProcessInspectorService(),
                    new JunkCleanupService(settingsSvc.Settings));

                using var mainVm = new MainViewModel(
                    settingsSvc,
                    new FakeAppearanceService(),
                    locSvc,
                    new FakeAppDiscoveryService(),
                    new ApplicationFilterService(settingsSvc.Settings),
                    mapper,
                    new CertificateVerificationService(settingsSvc.Settings, new CertificateCache(Path.Combine(tempDir, "certs.cache"))),
                    workflow,
                    new FakeUpdateCheckService(),
                    new ExportService(),
                    new FakeUsageTrackingService(),
                    dialog,
                    new FakeProgressService(),
                    picker,
                    new FakeWindowService(),
                    new FakeClipboardService(),
                    launcher,
                    new FilterSidebarViewModel(settingsSvc.Settings),
                    new AdvancedFilterEditorViewModel(picker, dialog),
                    new TreeMapViewModel(mapper));

                // Primary paths succeed
                mainVm.OpenProgramsAndFeaturesCommand.Execute(null);
                Assert.HasCount(1, launcher.OpenedControlPanelApplets);
                Assert.AreEqual("Microsoft.ProgramsAndFeatures", launcher.OpenedControlPanelApplets[0]);

                mainVm.OpenSystemRestoreUiCommand.Execute(null);
                Assert.HasCount(1, launcher.ExecutedCommands);
                Assert.AreEqual("rstrui.exe", launcher.ExecutedCommands[0].FileName);

                // Verify fallback paths when primary fails
                launcher.OpenedControlPanelApplets.Clear();
                launcher.ExecutedCommands.Clear();
                launcher.OpenControlPanelAppletResultOverride = _ => false;
                launcher.StartProcessResultOverride = name => name != "rstrui.exe";

                mainVm.OpenProgramsAndFeaturesCommand.Execute(null);
                Assert.AreEqual("Microsoft.ProgramsAndFeatures", launcher.OpenedControlPanelApplets[0]);
                Assert.AreEqual("appwiz.cpl", launcher.ExecutedCommands[0].FileName);

                launcher.ExecutedCommands.Clear();
                mainVm.OpenSystemRestoreUiCommand.Execute(null);
                Assert.AreEqual("rstrui.exe", launcher.ExecutedCommands[0].FileName);
                Assert.AreEqual("SystemPropertiesProtection.exe", launcher.ExecutedCommands[1].FileName);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
