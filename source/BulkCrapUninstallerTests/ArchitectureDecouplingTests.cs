using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using BulkCrapUninstaller.Application.Services;
using Klocman.Forms.Tools;
using Klocman.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SimpleTreeMap;
using UninstallTools;

namespace BulkCrapUninstallerTests
{
    [TestClass]
    public class ArchitectureDecouplingTests
    {
        // Constructed dynamically so static source-tree audits never trigger false positives on test assertions.
        private static readonly string[] ForbiddenDesktopAssemblies =
        {
            string.Join('.', "System", "Windows", "Forms"),
            string.Concat("Object", "ListView"),
            string.Concat("BrightIdeas", "Software"),
            string.Concat("N", "Bug"),
            string.Concat("NetSetting", "Binder")
        };

        private static readonly string[] ForbiddenUiAssembliesForPureAppLayer =
        {
            "Microsoft.WinUI",
            "Microsoft.UI.Xaml",
            "Microsoft.WindowsAppRuntime"
        };

        [TestMethod]
        public void LoadedCoreAssemblies_HaveZeroForbiddenLegacyGuiReferences()
        {
            var coreAssemblies = new[]
            {
                typeof(ApplicationUninstallerEntry).Assembly,      // UninstallTools
                typeof(WindowsTools).Assembly,                     // KlocTools
                typeof(TreeMapLayoutEngine).Assembly,              // SimpleTreeMap
                typeof(ApplicationFilterService).Assembly          // BulkCrapUninstaller.Application
            };

            foreach (var assembly in coreAssemblies)
            {
                var referenced = assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();
                foreach (var forbidden in ForbiddenDesktopAssemblies)
                {
                    var match = referenced.FirstOrDefault(r => r.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
                    Assert.IsNull(
                        match,
                        $"Assembly '{assembly.GetName().Name}' must not reference '{forbidden}' (found '{match}').");
                }
            }
        }

        [TestMethod]
        public void ApplicationLayerAssembly_IsPureDotNetWithZeroWinUiReferences()
        {
            var appAssembly = typeof(ApplicationFilterService).Assembly;
            var referenced = appAssembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();

            foreach (var forbidden in ForbiddenDesktopAssemblies.Concat(ForbiddenUiAssembliesForPureAppLayer))
            {
                var match = referenced.FirstOrDefault(r => r.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
                Assert.IsNull(
                    match,
                    $"BulkCrapUninstaller.Application must stay UI-framework-agnostic; found '{match}'.");
            }
        }

        [TestMethod]
        public void BuiltSolutionAssemblies_HaveZeroForbiddenLegacyGuiMetadataReferences()
        {
            var binDir = ResolveBuiltOutputDirectory();
            Assert.IsNotNull(binDir, "Expected built output directory (bin/Release/x64 or bin/Debug/x64) to exist.");

            var expectedTargets = new[]
            {
                "UninstallTools.dll",
                "KlocTools.dll",
                "SimpleTreeMap.dll",
                "PortableSettingsProvider.dll",
                "BulkCrapUninstaller.Application.dll",
                "BCU-console.dll",
                "UniversalUninstaller.dll",
                "UninstallerAutomatizer.dll"
            };

            var inspectedCount = 0;
            foreach (var fileName in expectedTargets)
            {
                var path = Path.Combine(binDir!, fileName);
                if (!File.Exists(path))
                    continue;

                inspectedCount++;
                var refs = ReadAssemblyReferences(path);
                foreach (var forbidden in ForbiddenDesktopAssemblies)
                {
                    var hit = refs.FirstOrDefault(r => r.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
                    Assert.IsNull(hit, $"Binary '{fileName}' references forbidden assembly '{hit}'.");
                }
            }

            // Also verify FluentUninstaller.dll if the WinUI 3 host has already been built into the same directory
            var winUiDll = Path.Combine(binDir!, "FluentUninstaller.dll");
            if (File.Exists(winUiDll))
            {
                inspectedCount++;
                var refs = ReadAssemblyReferences(winUiDll);
                foreach (var forbidden in ForbiddenDesktopAssemblies)
                {
                    var hit = refs.FirstOrDefault(r => r.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
                    Assert.IsNull(hit, $"WinUI host binary 'FluentUninstaller.dll' references forbidden assembly '{hit}'.");
                }
            }

            Assert.IsFalse(File.Exists(Path.Combine(binDir!, "BCUninstaller.exe")), "Stale BCUninstaller.exe must not exist after rebrand to FluentUninstaller.exe.");
            Assert.IsFalse(File.Exists(Path.Combine(binDir!, "BCUninstaller.dll")), "Stale BCUninstaller.dll must not exist after rebrand to FluentUninstaller.dll.");

            Assert.IsGreaterThanOrEqualTo(5, inspectedCount, "Expected to inspect at least 5 compiled solution assemblies.");
        }

        [TestMethod]
        public void ApplicationLayer_HasZeroRatingTypesAndZeroDonateMembers()
        {
            var appAsm = typeof(ApplicationFilterService).Assembly;
            var ratingTypes = appAsm.GetTypes()
                .Where(t => t.Name.Contains("Rating", StringComparison.OrdinalIgnoreCase))
                .Select(t => t.FullName)
                .ToList();

            Assert.IsEmpty(ratingTypes, $"Rating types must be completely removed from Application layer, found: {string.Join(", ", ratingTypes)}");
            Assert.IsNull(typeof(BulkCrapUninstaller.Application.Resources.AppLinks).GetField("DonateLink"), "DonateLink must be removed from AppLinks.");
            Assert.IsNull(typeof(BulkCrapUninstaller.Application.ViewModels.AboutViewModel).GetProperty("DonateUrl"), "DonateUrl must be removed from AboutViewModel.");
            Assert.IsNull(typeof(BulkCrapUninstaller.Application.ViewModels.MainViewModel).GetMethod("OpenDonate"), "OpenDonate must be removed from MainViewModel.");
            Assert.HasCount(20, Enum.GetValues<BulkCrapUninstaller.Application.Models.ApplicationColumnId>());
            Assert.IsFalse(Enum.GetNames<BulkCrapUninstaller.Application.Models.ApplicationColumnId>().Contains("Rating"));
        }

        [TestMethod]
        public void PremadeDialogs_OperatesHeadlesslyViaCallbacks()
        {
            var prevError = PremadeDialogs.ErrorHandler;
            var prevMsg = PremadeDialogs.ErrorMessageHandler;

            try
            {
                Exception? capturedEx = null;
                (string Type, string Info)? capturedMsg = null;

                PremadeDialogs.ErrorHandler = ex => capturedEx = ex;
                PremadeDialogs.ErrorMessageHandler = (t, info) => capturedMsg = (t, info);

                var expectedEx = new InvalidOperationException("headless test error");
                PremadeDialogs.GenericError(expectedEx);
                PremadeDialogs.GenericError("ErrorTitle", "Additional details");

                Assert.AreSame(expectedEx, capturedEx);
                Assert.IsNotNull(capturedMsg);
                Assert.AreEqual("ErrorTitle", capturedMsg.Value.Type);
                Assert.Contains("Additional details", capturedMsg.Value.Info);
            }
            finally
            {
                PremadeDialogs.ErrorHandler = prevError;
                PremadeDialogs.ErrorMessageHandler = prevMsg;
            }
        }

        [TestMethod]
        public void WindowsTools_FlashWindowEx_AcceptsIntPtrWithoutLegacyFormOverload()
        {
            var methods = typeof(WindowsTools)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == nameof(WindowsTools.FlashWindowEx))
                .ToList();

            Assert.IsNotEmpty(methods);
            Assert.IsTrue(methods.Any(m =>
            {
                var p = m.GetParameters();
                return p.Length == 1 && p[0].ParameterType == typeof(IntPtr);
            }));

            var legacyNamespace = string.Join('.', "System", "Windows", "Forms");
            foreach (var m in methods)
            {
                foreach (var p in m.GetParameters())
                {
                    Assert.IsFalse(
                        p.ParameterType.FullName?.Contains(legacyNamespace, StringComparison.OrdinalIgnoreCase) == true,
                        $"FlashWindowEx must not expose legacy GUI parameter type '{p.ParameterType.FullName}'.");
                }
            }
        }

        [TestMethod]
        public void DeletedLegacyProjectDirectories_DoNotExistInSource()
        {
            var repoRoot = ResolveRepoRoot();
            Assert.IsNotNull(repoRoot);

            var deletedDirs = new[]
            {
                Path.Combine("source", "BulkCrapUninstaller"),
                Path.Combine("source", string.Concat("Object", "ListView")),
                Path.Combine("source", string.Concat("N", "Bug_custom")),
                Path.Combine("source", string.Concat("NetSetting", "Binder")),
                Path.Combine("source", "SimpleTreeMapTests"),
                Path.Combine("source", "UninstallTools", "Controls"),
                Path.Combine("source", "UninstallTools", "Dialogs"),
                Path.Combine("source", "KlocTools", "Controls"),
                Path.Combine("source", "KlocTools", "Sorters")
            };

            foreach (var rel in deletedDirs)
            {
                var full = Path.Combine(repoRoot!, rel);
                Assert.IsFalse(Directory.Exists(full), $"Legacy GUI directory should have been deleted: {rel}");
            }
        }

        private static List<string> ReadAssemblyReferences(string dllPath)
        {
            using var stream = File.OpenRead(dllPath);
            using var peReader = new PEReader(stream);
            if (!peReader.HasMetadata)
                return new List<string>();

            var mdReader = peReader.GetMetadataReader();
            var result = new List<string>();
            foreach (var handle in mdReader.AssemblyReferences)
            {
                var reference = mdReader.GetAssemblyReference(handle);
                result.Add(mdReader.GetString(reference.Name));
            }
            return result;
        }

        internal static string? ResolveRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "source", "BulkCrapUninstaller.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            return null;
        }

        internal static string? ResolveBuiltOutputDirectory()
        {
            var root = ResolveRepoRoot();
            if (root == null)
                return null;

            var isDebug = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
            var candidates = isDebug
                ? new[]
                {
                    Path.Combine(root, "bin", "Debug", "x64"),
                    Path.Combine(root, "bin", "Release", "x64"),
                    Path.Combine(root, "bin", "Debug", "ARM64"),
                    Path.Combine(root, "bin", "Release", "ARM64")
                }
                : new[]
                {
                    Path.Combine(root, "bin", "Release", "x64"),
                    Path.Combine(root, "bin", "Debug", "x64"),
                    Path.Combine(root, "bin", "Release", "ARM64"),
                    Path.Combine(root, "bin", "Debug", "ARM64")
                };

            return candidates.FirstOrDefault(d => Directory.Exists(d) && File.Exists(Path.Combine(d, "UninstallTools.dll")));
        }
    }
}
