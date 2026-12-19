using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Services;
using BulkCrapUninstaller.Application.ViewModels;
using Klocman;
using Klocman.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UninstallTools;
using UninstallTools.Junk.Confidence;
using UninstallTools.Junk.Containers;
using UninstallTools.Startup;

namespace BulkCrapUninstallerTests
{
    [TestClass]
    public class JunkCleanupAndBackupTests
    {
        private string _tempDir = null!;

        [TestInitialize]
        public void TestInitialize()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "BCU_JunkTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TestCleanup()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void OrderJunkForDeletion_AlwaysOrdersRunProcessBeforeStartupBeforeRegularJunk()
        {
            var app = new ApplicationUninstallerEntry { DisplayName = "SampleApp" };
            var fileJunk = new FileSystemJunk(new FileInfo(Path.Combine(_tempDir, "a.tmp")), app, null);
            var startupJunk = new StartupJunkNode(new TestStartupEntry("SampleStartup"), app, null);
            var runProcessJunk = new RunProcessJunk(app, null, new ProcessStartCommand("cmd.exe", "/c echo hi"), "CleanupCmd");
            var genericJunk = new FakeJunkResult("HKCU\\Software\\Sample", CreateConfidence((4, "Exact match")), app);

            var service = new JunkCleanupService(new AppSettings());
            var ordered = service.OrderJunkForDeletion(new IJunkResult[] { fileJunk, genericJunk, startupJunk, runProcessJunk });

            Assert.IsInstanceOfType<RunProcessJunk>(ordered[0]);
            Assert.IsInstanceOfType<StartupJunkNode>(ordered[1]);
            Assert.HasCount(4, ordered);
        }

        [TestMethod]
        public void HasDisplayableJunk_RespectsLowConfidenceSetting()
        {
            var lowOnly = new IJunkResult[]
            {
                new FakeJunkResult("Low1", CreateConfidence((-3, "Too generic")))
            };

            var settings = new AppSettings { MessagesShowAllBadJunk = false };
            var service = new JunkCleanupService(settings);

            Assert.IsFalse(service.HasDisplayableJunk(lowOnly));

            settings.MessagesShowAllBadJunk = true;
            Assert.IsTrue(service.HasDisplayableJunk(lowOnly));
        }

        [TestMethod]
        public void GetConfidenceDetails_SeparatesPositiveAndNegativeReasons()
        {
            var confidence = CreateConfidence(
                (5, "Matches app name"),
                (2, "Inside publisher folder"),
                (-3, "Shared directory"));
            var junk = new FakeJunkResult("C:\\ProgramData\\Acme", confidence);

            var service = new JunkCleanupService(new AppSettings());
            var details = service.GetConfidenceDetails(junk);

            Assert.AreEqual(4, details.RawConfidence);
            Assert.Contains("Matches app name", details.Positives);
            Assert.Contains("Inside publisher folder", details.Positives);
            Assert.Contains("Shared directory", details.Negatives);
        }

        [TestMethod]
        public async Task DeleteJunkAsync_SimulateTrue_DoesNotDeleteRealItems()
        {
            var item1 = new FakeJunkResult("Item1", CreateConfidence((5, "VeryGood")));
            var item2 = new FakeJunkResult("Item2", CreateConfidence((3, "Good")));

            var service = new JunkCleanupService(new AppSettings());
            var progress = new FakeProgressReporter();
            var result = await service.DeleteJunkAsync(new[] { item1, item2 }, simulate: true, progress);

            Assert.AreEqual(2, result.DeletedCount);
            Assert.IsEmpty(result.Failures);
            Assert.AreEqual(0, item1.DeleteCalls);
            Assert.AreEqual(0, item2.DeleteCalls);
            Assert.IsNotEmpty(progress.PrimaryUpdates);
        }

        [TestMethod]
        public async Task DeleteJunkAsync_PartialFailure_DeletesRemainingItemsAndReportsError()
        {
            var executionOrder = new List<string>();
            var okItem1 = new FakeJunkResult("Ok1", CreateConfidence((5, "Good")), onDelete: () => executionOrder.Add("Ok1"));
            var failingItem = new FakeJunkResult("Fail", CreateConfidence((5, "Good")), onDelete: () =>
            {
                executionOrder.Add("Fail");
                throw new IOException("Access denied");
            });
            var okItem2 = new FakeJunkResult("Ok2", CreateConfidence((5, "Good")), onDelete: () => executionOrder.Add("Ok2"));

            var service = new JunkCleanupService(new AppSettings());
            var result = await service.DeleteJunkAsync(new[] { okItem1, failingItem, okItem2 }, simulate: false);

            Assert.AreEqual(2, result.DeletedCount);
            Assert.HasCount(1, result.Failures);
            Assert.AreSame(failingItem, result.Failures[0].Item);
            Assert.HasCount(3, executionOrder);
        }

        [TestMethod]
        public async Task JunkBackupService_BacksUpItemsAndHandlesPartialFailures()
        {
            var backupItems = new List<IJunkResult>
            {
                new FakeJunkResult("RegKey_Ok_1", CreateConfidence((5, "Good")), onBackup: dir =>
                {
                    File.WriteAllText(Path.Combine(dir, "ok1.reg"), "REGEDIT4");
                }),
                new FakeJunkResult("RegKey_Ok_2", CreateConfidence((5, "Good")), onBackup: dir =>
                {
                    File.WriteAllText(Path.Combine(dir, "ok2.reg"), "REGEDIT4");
                })
            };

            // Add 7 failing items to verify DisplayFailedMessages truncation (>6 -> 5 + summary line)
            for (var i = 1; i <= 7; i++)
            {
                var idx = i;
                backupItems.Add(new FakeJunkResult($"FailingItem_{idx}", CreateConfidence((4, "Good")), onBackup: _ =>
                {
                    throw new IOException($"Simulated failure {idx}");
                }));
            }

            var service = new JunkBackupService();
            var result = await service.BackupItemsAsync(_tempDir, backupItems, enableNtfsCompression: false);

            Assert.IsTrue(Directory.Exists(result.BackupDirectory));
            Assert.IsTrue(File.Exists(Path.Combine(result.BackupDirectory, "ok1.reg")));
            Assert.IsTrue(File.Exists(Path.Combine(result.BackupDirectory, "ok2.reg")));
            Assert.AreEqual(2, result.SucceededCount);
            Assert.IsTrue(result.HasFailures);
            Assert.HasCount(7, result.FailedMessages);
            Assert.HasCount(6, result.DisplayFailedMessages);
            Assert.Contains("check log", result.DisplayFailedMessages[5]);
        }

        [TestMethod]
        public async Task JunkBackupService_MissingParentDirectory_ThrowsDirectoryNotFoundException()
        {
            var service = new JunkBackupService();
            var missing = Path.Combine(_tempDir, "does_not_exist");

            await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
                service.BackupItemsAsync(missing, Array.Empty<IJunkResult>(), enableNtfsCompression: false));
        }

        [TestMethod]
        public async Task JunkRemoveViewModel_LowConfidenceFilteringAndPromptBehavior()
        {
            var settings = new AppSettings { MessagesShowAllBadJunk = false, BackupLeftovers = YesNoAsk.No };
            var dialog = new FakeDialogService { LowConfidenceResponse = false };
            var vm = new JunkRemoveViewModel(
                settings,
                new JunkCleanupService(settings),
                new JunkBackupService(),
                new FakeProcessInspectorService(),
                new ExportService(),
                dialog,
                new FakeFilePickerService(),
                new FakeWindowService(),
                new FakeClipboardService());

            var veryGood = new FakeJunkResult("VeryGood", CreateConfidence((6, "Exact")));
            var good = new FakeJunkResult("Good", CreateConfidence((3, "Match")));
            var questionable = new FakeJunkResult("Questionable", CreateConfidence((1, "Weak")));
            var bad = new FakeJunkResult("Bad", CreateConfidence((-2, "Risky")));

            vm.LoadJunk(new IJunkResult[] { veryGood, good, questionable, bad });

            // Low-confidence (raw < 0) is hidden by default; Good & VeryGood are auto-selected
            Assert.IsTrue(vm.HideLowConfidence);
            Assert.HasCount(3, vm.VisibleItems);
            Assert.IsTrue(vm.VisibleItems.Single(x => x.DisplayPath == "VeryGood").IsSelected);
            Assert.IsTrue(vm.VisibleItems.Single(x => x.DisplayPath == "Good").IsSelected);
            Assert.IsFalse(vm.VisibleItems.Single(x => x.DisplayPath == "Questionable").IsSelected);

            // Refusing low-confidence confirmation keeps Bad item hidden
            await vm.ToggleHideLowConfidenceAsync(false);
            Assert.AreEqual(1, dialog.LowConfidencePromptCount);
            Assert.IsTrue(vm.HideLowConfidence);
            Assert.HasCount(3, vm.VisibleItems);

            // Approving reveals Bad item
            dialog.LowConfidenceResponse = true;
            await vm.ToggleHideLowConfidenceAsync(false);
            Assert.IsFalse(vm.HideLowConfidence);
            Assert.HasCount(4, vm.VisibleItems);

            // Selecting up to Questionable prompts confirmation and selects Questionable
            await vm.SelectUpToConfidenceAsync(ConfidenceLevel.Questionable);
            Assert.IsTrue(vm.VisibleItems.Single(x => x.DisplayPath == "Questionable").IsSelected);
            Assert.IsFalse(vm.VisibleItems.Single(x => x.DisplayPath == "Bad").IsSelected);
        }

        [TestMethod]
        public async Task JunkRemoveViewModel_AcceptAndRemove_RunsBackupAndPromptsOnPartialFailure()
        {
            var settings = new AppSettings
            {
                BackupLeftovers = YesNoAsk.Yes,
                BackupLeftoversDirectory = _tempDir
            };
            var dialog = new FakeDialogService { ContinueAfterBackupFailuresResponse = true };
            var vm = new JunkRemoveViewModel(
                settings,
                new JunkCleanupService(settings),
                new JunkBackupService(),
                new FakeProcessInspectorService(),
                new ExportService(),
                dialog,
                new FakeFilePickerService(),
                new FakeWindowService(),
                new FakeClipboardService());

            var regItem = new FakeJunkResult("HKCU\\Software\\TestApp", CreateConfidence((5, "Exact")), onBackup: _ =>
            {
                throw new IOException("Locked key");
            });

            bool? completedFlag = null;
            vm.ReviewCompleted += (_, ok) => completedFlag = ok;
            vm.LoadJunk(new IJunkResult[] { regItem });

            await vm.AcceptAndRemoveAsync();

            Assert.AreEqual(1, dialog.BackupFailuresPromptCount);
            Assert.IsTrue(completedFlag);
            Assert.IsNotNull(vm.ConfirmedJunk);
            Assert.HasCount(1, vm.ConfirmedJunk);
        }

        [TestMethod]
        public async Task DeleteJunkAsync_ReadOnlyNestedFileSystemJunk_ClearsAttributesAndDeletesCleanly()
        {
            var targetDir = Path.Combine(_tempDir, "ProtectedLeftoverDir");
            var subDir = Path.Combine(targetDir, "Nested");
            Directory.CreateDirectory(subDir);
            var readOnlyFile = Path.Combine(subDir, "locked_attr.dat");
            File.WriteAllText(readOnlyFile, "leftover-payload");
            File.SetAttributes(readOnlyFile, FileAttributes.ReadOnly | FileAttributes.Hidden);
            File.SetAttributes(subDir, FileAttributes.ReadOnly);

            var app = new ApplicationUninstallerEntry { DisplayName = "LeftoverApp" };
            var fsJunk = new FileSystemJunk(new DirectoryInfo(targetDir), app, null);
            var service = new JunkCleanupService(new AppSettings());

            var result = await service.DeleteJunkAsync(new IJunkResult[] { fsJunk }, simulate: false);

            Assert.AreEqual(1, result.DeletedCount, "Read-only nested directory leftover must be deleted cleanly.");
            Assert.IsEmpty(result.Failures);
            Assert.IsFalse(Directory.Exists(targetDir), "Target leftover directory must no longer exist on disk.");
        }

        [TestMethod]
        public async Task JunkRemoveViewModel_LowConfidenceCountAndLabel_AccurateForZeroAndNonZero()
        {
            var settings = new AppSettings { MessagesShowAllBadJunk = false, BackupLeftovers = YesNoAsk.No };
            var dialog = new FakeDialogService { LowConfidenceResponse = false };
            var vm = new JunkRemoveViewModel(
                settings,
                new JunkCleanupService(settings),
                new JunkBackupService(),
                new FakeProcessInspectorService(),
                new ExportService(),
                dialog,
                new FakeFilePickerService(),
                new FakeWindowService(),
                new FakeClipboardService());

            // 1. Zero low-confidence items -> LowConfidenceCount == 0, HasLowConfidenceItems == false, label shows "(0)"
            vm.LoadJunk(new IJunkResult[]
            {
                new FakeJunkResult("GoodItem", CreateConfidence((4, "Exact")))
            });

            Assert.AreEqual(0, vm.LowConfidenceCount);
            Assert.IsFalse(vm.HasLowConfidenceItems);
            Assert.IsFalse(vm.CanToggleHideLowConfidence);
            Assert.Contains("(0)", vm.HideLowConfidenceLabel);

            // 2. Mixed items -> LowConfidenceCount == 2, HasLowConfidenceItems == true, label shows "(2)"
            vm.LoadJunk(new IJunkResult[]
            {
                new FakeJunkResult("GoodItem", CreateConfidence((4, "Exact"))),
                new FakeJunkResult("BadItem1", CreateConfidence((-2, "Weak1"))),
                new FakeJunkResult("BadItem2", CreateConfidence((-3, "Weak2")))
            });

            Assert.AreEqual(2, vm.LowConfidenceCount);
            Assert.IsTrue(vm.HasLowConfidenceItems);
            Assert.IsTrue(vm.CanToggleHideLowConfidence);
            Assert.Contains("(2)", vm.HideLowConfidenceLabel);

            // Cancelling low-confidence reveal fires PropertyChanged(HideLowConfidence) so UI checkbox reverts
            var hideNotifications = 0;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(JunkRemoveViewModel.HideLowConfidence))
                    hideNotifications++;
            };
            await vm.ToggleHideLowConfidenceAsync(false);
            Assert.IsTrue(vm.HideLowConfidence);
            Assert.IsGreaterThanOrEqualTo(1, hideNotifications);
        }

        private static ConfidenceCollection CreateConfidence(params (int Change, string Reason)[] records)
        {
            var col = (ConfidenceCollection)Activator.CreateInstance(typeof(ConfidenceCollection), nonPublic: true)!;
            var addMethod = typeof(ConfidenceCollection).GetMethod(
                "Add",
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                types: new[] { typeof(ConfidenceRecord) },
                modifiers: null)!;

            foreach (var (change, reason) in records)
                addMethod.Invoke(col, new object[] { new ConfidenceRecord(change, reason) });

            return col;
        }

        private sealed class TestStartupEntry : StartupEntryBase
        {
            public TestStartupEntry(string name)
            {
                ProgramName = name;
                Command = @"C:\Apps\Sample.exe";
            }

            public override bool Disabled { get; set; }
            public override void Delete() { }
            public override bool StillExists() => true;
            public override void CreateBackup(string backupPath) { }
            public override string ToString() => ProgramName ?? "TestStartup";
        }
    }
}
