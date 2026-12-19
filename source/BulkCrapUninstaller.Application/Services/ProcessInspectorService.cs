using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Models;
using Klocman.Native;
using Klocman.Tools;
using UninstallTools;
using UninstallTools.Junk.Containers;

namespace BulkCrapUninstaller.Application.Services
{
    public interface IProcessInspectorService
    {
        int[] GetRelatedProcessIds(IEnumerable<ApplicationUninstallerEntry> entries, bool doNotKillSteam);
        int[] GetRelatedProcessIds(IEnumerable<IJunkResult> junkEntries);
        int[] GetRelatedProcessIds(string[] pathFilters, bool doNotKillSteam);
        IReadOnlyList<RunningProcessItem> GetRunningProcesses(IEnumerable<int> processIds);
        IEnumerable<ApplicationUninstallerEntry> GetApplicationsFromProcess(
            IEnumerable<ApplicationUninstallerEntry> allApplications,
            string? executableFilePath);
        bool TryCloseGracefully(int processId);
        bool TryKill(int processId);
    }

    public sealed class ProcessInspectorService : IProcessInspectorService
    {
        private static readonly int CurrentProcessId = Environment.ProcessId;

        public int[] GetRelatedProcessIds(IEnumerable<ApplicationUninstallerEntry> entries, bool doNotKillSteam)
        {
            var filters = entries
                .SelectMany(e => new[] { e.InstallLocation, e.UninstallerLocation })
                .Where(s => !string.IsNullOrEmpty(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return GetRelatedProcessIds(filters, doNotKillSteam);
        }

        public int[] GetRelatedProcessIds(IEnumerable<IJunkResult> junkEntries)
        {
            var filters = junkEntries
                .OfType<FileSystemJunk>()
                .Select(x => x.Path?.FullName)
                .Where(s => !string.IsNullOrEmpty(s))
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return GetRelatedProcessIds(filters, false);
        }

        public int[] GetRelatedProcessIds(string[] pathFilters, bool doNotKillSteam)
        {
            if (pathFilters == null || pathFilters.Length == 0)
                return Array.Empty<int>();

            var normalizedFilters = pathFilters
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(f => f.TrimEnd('\\'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (normalizedFilters.Length == 0)
                return Array.Empty<int>();

            var systemPath = WindowsTools.GetEnvironmentPath(CSIDL.CSIDL_SYSTEM);
            var processes = Process.GetProcesses();
            var matchedIds = new ConcurrentBag<int>();

            try
            {
                var parallelOptions = new ParallelOptions
                {
                    MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8)
                };

                Parallel.ForEach(processes, parallelOptions, pr =>
                {
                    try
                    {
                        var pid = pr.Id;
                        // Skip Idle (0), System (4), and our own process immediately before opening process handles
                        if (pid <= 4 || pid == CurrentProcessId || pr.HasExited)
                            return;

                        if (doNotKillSteam && pr.ProcessName.Equals("steam", StringComparison.OrdinalIgnoreCase))
                            return;

                        string? mainFile;
                        try
                        {
                            mainFile = pr.MainModule?.FileName;
                        }
                        catch
                        {
                            return;
                        }

                        if (string.IsNullOrEmpty(mainFile) ||
                            (!string.IsNullOrEmpty(systemPath) && mainFile.StartsWith(systemPath, StringComparison.OrdinalIgnoreCase)))
                            return;

                        // Fast path: check MainModule first before enumerating all loaded DLL modules
                        if (MatchesAnyFilter(mainFile, normalizedFilters))
                        {
                            matchedIds.Add(pid);
                            return;
                        }

                        foreach (ProcessModule module in pr.Modules)
                        {
                            var filename = module.FileName;
                            if (MatchesAnyFilter(filename, normalizedFilters))
                            {
                                matchedIds.Add(pid);
                                return;
                            }
                        }
                    }
                    catch
                    {
                        // Ignore inaccessible or exited processes
                    }
                });
            }
            finally
            {
                foreach (var pr in processes)
                {
                    try { pr.Dispose(); } catch { }
                }
            }

            return matchedIds.Distinct().OrderBy(id => id).ToArray();
        }

        private static bool MatchesAnyFilter(string? filename, string[] filters)
        {
            if (string.IsNullOrEmpty(filename) || !Path.IsPathRooted(filename))
                return false;

            foreach (var filter in filters)
            {
                if (filename.StartsWith(filter, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public IReadOnlyList<RunningProcessItem> GetRunningProcesses(IEnumerable<int> processIds)
        {
            var result = new List<RunningProcessItem>();
            foreach (var pid in processIds.Distinct())
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    if (p.HasExited)
                        continue;

                    string? exePath = null;
                    try { exePath = p.MainModule?.FileName; } catch { }

                    result.Add(new RunningProcessItem(p.Id, p.ProcessName, p.MainWindowTitle, exePath));
                }
                catch
                {
                    // Already exited
                }
            }
            return result;
        }

        public IEnumerable<ApplicationUninstallerEntry> GetApplicationsFromProcess(
            IEnumerable<ApplicationUninstallerEntry> allApplications,
            string? executableFilePath)
        {
            if (string.IsNullOrWhiteSpace(executableFilePath))
                return Enumerable.Empty<ApplicationUninstallerEntry>();

            return allApplications.Where(app =>
                (app.IsInstallLocationValid() &&
                 executableFilePath.Contains(app.InstallLocation, StringComparison.InvariantCultureIgnoreCase)) ||
                (!string.IsNullOrEmpty(app.UninstallerLocation) &&
                 executableFilePath.Contains(app.UninstallerLocation, StringComparison.InvariantCultureIgnoreCase)));
        }

        public bool TryCloseGracefully(int processId)
        {
            try
            {
                using var p = Process.GetProcessById(processId);
                return p.CloseMainWindow();
            }
            catch
            {
                return false;
            }
        }

        public bool TryKill(int processId)
        {
            try
            {
                using var p = Process.GetProcessById(processId);
                if (!p.HasExited)
                    p.Kill(entireProcessTree: true);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
