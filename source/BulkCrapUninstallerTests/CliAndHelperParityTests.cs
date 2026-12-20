using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace BulkCrapUninstallerTests
{
    [TestClass]
    public class CliAndHelperParityTests
    {
        [TestMethod]
        public void BcuConsole_HelpCommand_ExitsZeroAndPrintsUsage()
        {
            var exe = ResolveBuiltTool("BCU-console.exe");
            var (exitCode, stdout, stderr) = RunProcess(exe, "help", timeoutMs: 15_000, outputEncoding: System.Text.Encoding.Unicode);

            Assert.AreEqual(0, exitCode, $"BCU-console help failed. StdErr: {stderr}");
            var combined = stdout + "\n" + stderr;
            Assert.Contains("Fluent Uninstaller", combined, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("0.7.8", combined, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("list", combined, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("uninstall", combined, StringComparison.OrdinalIgnoreCase);
        }

        [TestMethod]
        public void BcuConsole_ListJson_ExitsZeroAndOutputsValidJson()
        {
            var exe = ResolveBuiltTool("BCU-console.exe");
            // Keep scan fast & deterministic by disabling slow external helpers if needed, or run standard list /F=json
            var (exitCode, stdout, stderr) = RunProcess(exe, "list /F=json", timeoutMs: 60_000);

            Assert.AreEqual(0, exitCode, $"BCU-console list /F=json failed. StdErr: {stderr}");

            // BCU-console may print a banner or directly emit JSON array; locate JSON array slice cleanly
            var trimmed = stdout.Trim();
            var startIdx = trimmed.IndexOf('[');
            var endIdx = trimmed.LastIndexOf(']');
            Assert.IsGreaterThanOrEqualTo(0, startIdx, $"Expected JSON array in BCU-console stdout, got:\n{trimmed}");
            Assert.IsGreaterThanOrEqualTo(startIdx, endIdx, $"Malformed JSON array bounds in stdout:\n{trimmed}");

            var jsonSlice = trimmed.Substring(startIdx, endIdx - startIdx + 1);
            using var doc = JsonDocument.Parse(jsonSlice);
            Assert.AreEqual(JsonValueKind.Array, doc.RootElement.ValueKind);
        }

        [TestMethod]
        public void UniversalUninstaller_QuietMode_DeletesTempDirectoryAndReturnsZero()
        {
            var exe = ResolveBuiltTool("UniversalUninstaller.exe");
            var targetDir = Path.Combine(Path.GetTempPath(), "BCU_UnivTest_" + Guid.NewGuid().ToString("N"));
            var nestedDir = Path.Combine(targetDir, "nested");
            Directory.CreateDirectory(nestedDir);

            var readOnlyFile = Path.Combine(nestedDir, "readonly.txt");
            File.WriteAllText(readOnlyFile, "locked-ro");
            File.SetAttributes(readOnlyFile, FileAttributes.ReadOnly);
            File.WriteAllText(Path.Combine(targetDir, "top.txt"), "top-file");

            try
            {
                var (exitCode, _, stderr) = RunProcess(exe, $"/Q \"{targetDir}\"", timeoutMs: 20_000);

                Assert.AreEqual(0, exitCode, $"UniversalUninstaller /Q failed. StdErr: {stderr}");
                Assert.IsFalse(Directory.Exists(targetDir), "Target directory should have been recursively deleted.");
            }
            finally
            {
                if (Directory.Exists(targetDir))
                {
                    if (File.Exists(readOnlyFile))
                        File.SetAttributes(readOnlyFile, FileAttributes.Normal);
                    Directory.Delete(targetDir, recursive: true);
                }
            }
        }

        [TestMethod]
        public void UniversalUninstaller_InvalidArguments_ReturnsExitCode11()
        {
            var exe = ResolveBuiltTool("UniversalUninstaller.exe");

            var (noArgsCode, _, _) = RunProcess(exe, string.Empty, timeoutMs: 15_000);
            Assert.AreEqual(11, noArgsCode, "UniversalUninstaller with no args must exit with code 11.");

            var (onlyFlagCode, _, _) = RunProcess(exe, "/Q", timeoutMs: 15_000);
            Assert.AreEqual(11, onlyFlagCode, "UniversalUninstaller with only /Q flag must exit with code 11.");
        }

        private static string ResolveBuiltTool(string exeName)
        {
            var binDir = ArchitectureDecouplingTests.ResolveBuiltOutputDirectory();
            Assert.IsNotNull(binDir, $"Could not locate built output directory containing {exeName}.");

            var fullPath = Path.Combine(binDir!, exeName);
            Assert.IsTrue(File.Exists(fullPath), $"Expected built tool at '{fullPath}'.");
            return fullPath;
        }

        private static (int ExitCode, string StdOut, string StdErr) RunProcess(
            string exePath,
            string arguments,
            int timeoutMs,
            System.Text.Encoding? outputEncoding = null)
        {
            var workingDir = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory;

            // Try launching the native apphost directly first; if the test host is non-elevated and the apphost
            // carries requireAdministrator (Win32 error 740), execute the sibling .NET assembly via `dotnet <dll>`.
            try
            {
                return RunProcessCore(exePath, arguments, workingDir, timeoutMs, outputEncoding);
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 740)
            {
                var dllPath = Path.ChangeExtension(exePath, ".dll");
                Assert.IsTrue(File.Exists(dllPath), $"Expected managed assembly at '{dllPath}' for non-elevated execution.");
                var dotnetArgs = string.IsNullOrEmpty(arguments)
                    ? $"\"{dllPath}\""
                    : $"\"{dllPath}\" {arguments}";
                return RunProcessCore("dotnet", dotnetArgs, workingDir, timeoutMs, outputEncoding);
            }
        }

        private static (int ExitCode, string StdOut, string StdErr) RunProcessCore(
            string fileName,
            string arguments,
            string workingDirectory,
            int timeoutMs,
            System.Text.Encoding? outputEncoding)
        {
            var psi = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = workingDirectory
            };
            if (outputEncoding != null)
            {
                psi.StandardOutputEncoding = outputEncoding;
                psi.StandardErrorEncoding = outputEncoding;
            }

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();

            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                Assert.Fail($"Process '{Path.GetFileName(fileName)} {arguments}' timed out after {timeoutMs}ms.");
            }

            return (proc.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
        }
    }
}
