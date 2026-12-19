using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using UniversalUninstaller.Properties;

namespace UniversalUninstaller
{
    public static class Program
    {
        private static bool _quietMode;
        private static readonly TimeSpan WaitForDirEmptyTimeout = TimeSpan.FromSeconds(5);

        /// <summary>
        /// The main entry point for the application.
        /// args:
        /// UniversalUninstaller.exe [/q] DirPath
        /// /q - quiet
        /// return codes:
        /// 0 - ok
        /// 1 - Installation aborted by user (cancel button)
        /// 11 - invalid arguments
        /// 161 - failed to delete
        /// </summary>
        [STAThread]
        private static int Main()
        {
            Klocman.Tools.SatelliteAssemblyResolver.Install();

            var args = Environment.GetCommandLineArgs().Skip(1).ToList();

            if (args.Any(x => x.Equals("/q", StringComparison.OrdinalIgnoreCase)))
                _quietMode = true;

            if (args.Count > 2 || args.Count < 1)
            {
                ReportInvalidArgs();
                return 11;
            }

            var strings = args.Where(x => !x.StartsWith("/", StringComparison.Ordinal)).ToList();
            if (strings.Count != 1)
            {
                ReportInvalidArgs();
                return 11;
            }

            DirectoryInfo dir;
            try
            {
                var rawPath = strings.Single().Trim(' ', '"');
                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    ReportInvalidArgs();
                    return 11;
                }
                dir = new DirectoryInfo(rawPath);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                ReportInvalidArgs();
                return 11;
            }

            if (!_quietMode)
            {
                return LaunchInteractiveUiHost(dir);
            }

            try
            {
                DeleteItems(new[] { dir });
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                Klocman.LogWriter.WriteMessageToLog(exception.ToString());
                return 161;
            }

            return 0;
        }

        private static int LaunchInteractiveUiHost(DirectoryInfo dir)
        {
            try
            {
                var baseDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
                var hostExe = Path.Combine(baseDir, "FluentUninstaller.exe");
                if (!File.Exists(hostExe))
                {
                    var msg = $"Interactive UI host not found: {hostExe}";
                    Console.Error.WriteLine(msg);
                    Klocman.LogWriter.WriteMessageToLog(msg);
                    return 161;
                }

                var psi = new ProcessStartInfo(hostExe)
                {
                    UseShellExecute = false
                };
                psi.ArgumentList.Add("--universal-uninstaller");
                psi.ArgumentList.Add(dir.FullName);

                using var proc = Process.Start(psi);
                if (proc == null)
                    return 161;

                proc.WaitForExit();
                return proc.ExitCode;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Klocman.LogWriter.WriteMessageToLog(ex.ToString());
                return 161;
            }
        }

        public static void DeleteItems(IEnumerable<FileSystemInfo> it)
        {
            foreach (var fileSystemInfo in it)
            {
                if (fileSystemInfo is DirectoryInfo di)
                {
                    RecursiveDelete(di);
                }
                else
                {
                    if (!fileSystemInfo.Exists)
                        continue;
                    ClearReadOnlyFlag(fileSystemInfo);
                    fileSystemInfo.Delete();
                }
            }
        }

        public static void RecursiveDelete(DirectoryInfo baseDir)
        {
            if (!baseDir.Exists)
                return;

            foreach (var info in baseDir.GetFileSystemInfos())
            {
                ClearReadOnlyFlag(info);

                if (info is DirectoryInfo dir)
                    RecursiveDelete(dir);
                else
                    info.Delete();
            }

            ClearReadOnlyFlag(baseDir);
            WaitForDirEmpty(baseDir, WaitForDirEmptyTimeout);
            baseDir.Delete();
        }

        /// <summary>
        /// FileSystemInfo.Delete is non-blocking, so we wait until the directory finishes draining
        /// before deleting the owning directory to prevent dir-not-empty exceptions, bounded by a safety timeout.
        /// </summary>
        private static void WaitForDirEmpty(DirectoryInfo baseDir, TimeSpan timeout)
        {
            var sw = Stopwatch.StartNew();
            while (baseDir.Exists && baseDir.GetFileSystemInfos().Any())
            {
                if (sw.Elapsed >= timeout)
                    break;
                Thread.Sleep(50);
            }
        }

        /// <summary>
        /// FileSystemInfo.Delete throws access denied if file or dir is read only.
        /// </summary>
        private static void ClearReadOnlyFlag(FileSystemInfo info)
        {
            info.Attributes &= ~FileAttributes.ReadOnly;
        }

        private static void ReportInvalidArgs()
        {
            if (_quietMode) return;
            Console.Error.WriteLine($"{Localisation.Program_ShowInvalidArgsBox_Title}: {Localisation.Program_ShowInvalidArgsBox_Message}");
        }
    }
}
