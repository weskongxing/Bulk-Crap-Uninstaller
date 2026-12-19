using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Resources;
using Klocman.Extensions;
using UninstallTools;
using UninstallTools.Junk;
using UninstallTools.Junk.Containers;

namespace BulkCrapUninstaller.Application.Services
{
    public sealed record JunkConfidenceDetails(int RawConfidence, string Positives, string Negatives);

    public sealed record JunkDeletionResult(
        int DeletedCount,
        IReadOnlyList<(IJunkResult Item, Exception Error)> Failures,
        IReadOnlyList<string>? ScheduledForReboot = null)
    {
        public IReadOnlyList<string> ScheduledForRebootPaths => ScheduledForReboot ?? Array.Empty<string>();
    }

    public interface IJunkCleanupService
    {
        Task<IReadOnlyList<IJunkResult>> FindJunkAsync(
            IEnumerable<ApplicationUninstallerEntry> targetUninstallers,
            IEnumerable<ApplicationUninstallerEntry> allUninstallers,
            IProgressReporter? progress = null);

        Task<IReadOnlyList<IJunkResult>> FindProgramFilesJunkAsync(
            IEnumerable<ApplicationUninstallerEntry> allUninstallers);

        IReadOnlyList<IJunkResult> OrderJunkForDeletion(IEnumerable<IJunkResult> items);

        Task<JunkDeletionResult> DeleteJunkAsync(
            IEnumerable<IJunkResult> selectedJunk,
            bool simulate,
            IProgressReporter? progress = null,
            CancellationToken cancellationToken = default);

        JunkConfidenceDetails GetConfidenceDetails(IJunkResult item);

        bool HasDisplayableJunk(IEnumerable<IJunkResult> junkItems);
    }

    public sealed class JunkCleanupService : IJunkCleanupService
    {
        private readonly AppSettings _settings;

        public JunkCleanupService(AppSettings settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public Task<IReadOnlyList<IJunkResult>> FindJunkAsync(
            IEnumerable<ApplicationUninstallerEntry> targetUninstallers,
            IEnumerable<ApplicationUninstallerEntry> allUninstallers,
            IProgressReporter? progress = null)
        {
            var targets = targetUninstallers.ToList();
            var all = allUninstallers.ToList();

            return Task.Run<IReadOnlyList<IJunkResult>>(() =>
            {
                var allValidUninstallers = all.Where(y => y.RegKeyStillExists()).ToList();
                progress?.SetSecondaryVisible(true);

                var found = JunkManager.FindJunk(targets, allValidUninstallers, report =>
                {
                    if (progress != null)
                    {
                        if (report.TotalCount <= 1)
                        {
                            progress.SetPrimaryIndeterminate();
                        }
                        else
                        {
                            progress.SetPrimaryProgress(report.CurrentCount, report.TotalCount, report.Message);
                        }

                        var inner = report.Inner;
                        if (inner != null)
                        {
                            progress.SetSecondaryProgress(inner.CurrentCount, inner.TotalCount, inner.Message);
                        }
                        else
                        {
                            progress.SetSecondaryIndeterminate(string.Empty);
                        }

                        progress.CancellationToken.ThrowIfCancellationRequested();
                    }
                });

                return found.ToList();
            });
        }

        public Task<IReadOnlyList<IJunkResult>> FindProgramFilesJunkAsync(
            IEnumerable<ApplicationUninstallerEntry> allUninstallers)
        {
            var all = allUninstallers.ToList();
            return Task.Run<IReadOnlyList<IJunkResult>>(() =>
            {
                var valid = all.Where(y => y.RegKeyStillExists()).ToList();
                return JunkManager.FindProgramFilesJunk(valid).ToList();
            });
        }

        /// <summary>
        /// Dependency-ordered deletion preserving exact original BCU order:
        /// 1. RunProcessJunk (commands before deleting files/reg keys)
        /// 2. StartupJunkNode (stop/unregister services/startup before deleting executables)
        /// 3. Remaining file/registry junk items
        /// </summary>
        public IReadOnlyList<IJunkResult> OrderJunkForDeletion(IEnumerable<IJunkResult> items)
        {
            return items
                .OrderByDescending(item => item is RunProcessJunk)
                .ThenByDescending(item => item is StartupJunkNode)
                .ToList();
        }

        public async Task<JunkDeletionResult> DeleteJunkAsync(
            IEnumerable<IJunkResult> selectedJunk,
            bool simulate,
            IProgressReporter? progress = null,
            CancellationToken cancellationToken = default)
        {
            var ordered = OrderJunkForDeletion(selectedJunk);
            var failures = new List<(IJunkResult Item, Exception Error)>();
            var scheduledForReboot = new List<string>();
            var deletedCount = 0;

            await Task.Run(() =>
            {
                var total = ordered.Count;
                for (var i = 0; i < total; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.CancellationToken.ThrowIfCancellationRequested();

                    var junkNode = ordered[i];
                    progress?.SetPrimaryProgress(i, total, junkNode.GetDisplayName());

                    if (simulate)
                    {
                        Thread.Sleep(50);
                        deletedCount++;
                    }
                    else
                    {
                        try
                        {
                            if (junkNode is FileSystemJunk fsJunk)
                            {
                                var outcome = DeleteFileSystemJunkSafely(fsJunk);
                                if (outcome == FileSystemDeleteOutcome.ScheduledForReboot)
                                {
                                    scheduledForReboot.Add(fsJunk.Path.FullName);
                                }
                                else
                                {
                                    deletedCount++;
                                }
                            }
                            else
                            {
                                junkNode.Delete();
                                deletedCount++;
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine("Exception while removing junk: " + ex);
                            failures.Add((junkNode, ex));
                        }
                    }
                }

                progress?.SetPrimaryProgress(total, total);
            }, cancellationToken).ConfigureAwait(false);

            return new JunkDeletionResult(deletedCount, failures, scheduledForReboot);
        }

        private enum FileSystemDeleteOutcome
        {
            Deleted,
            ScheduledForReboot
        }

        private const string BuiltinAdministratorsSidString = "S-1-5-32-544";
        private const string EveryoneSidString = "S-1-1-0";
        private const uint MoveFileDelayUntilReboot = 0x00000004;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileExW(string lpExistingFileName, string? lpNewFileName, uint dwFlags);

        private static FileSystemDeleteOutcome DeleteFileSystemJunkSafely(FileSystemJunk fsJunk)
        {
            var fullPath = fsJunk.Path?.FullName;
            if (string.IsNullOrWhiteSpace(fullPath))
            {
                fsJunk.Delete();
                return FileSystemDeleteOutcome.Deleted;
            }

            // Never attempt ownership takeover or recursive deletion on a drive root
            var normalized = fullPath.TrimEnd('\\');
            var root = Path.GetPathRoot(fullPath)?.TrimEnd('\\');
            if (string.IsNullOrEmpty(normalized) || string.Equals(normalized, root, StringComparison.OrdinalIgnoreCase))
            {
                fsJunk.Delete();
                return FileSystemDeleteOutcome.Deleted;
            }

            if (!PathExists(normalized, out var isDirectory))
                return FileSystemDeleteOutcome.Deleted;

            var ownershipTaken = false;
            if (NeedsOwnershipOrAclFix(normalized, isDirectory))
            {
                TryTakeOwnershipAndGrantFullControl(normalized, isDirectory);
                ClearRestrictiveAttributes(normalized, isDirectory);
                ownershipTaken = true;
            }

            Exception? deleteException = null;
            try
            {
                fsJunk.Delete();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or OperationCanceledException)
            {
                deleteException = ex;
            }

            if (!PathExists(normalized, out isDirectory))
                return FileSystemDeleteOutcome.Deleted;

            // FileSystemJunk.Delete() uses UIOption.OnlyErrorDialogs + UICancelOption.DoNothing,
            // so access-denied or shell cancellation can either throw or return while leaving the path behind.
            if (!ownershipTaken)
            {
                TryTakeOwnershipAndGrantFullControl(normalized, isDirectory);
                ClearRestrictiveAttributes(normalized, isDirectory);
            }

            try
            {
                DeletePathDirect(normalized, isDirectory);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                deleteException = ex;
            }

            if (!PathExists(normalized, out isDirectory))
                return FileSystemDeleteOutcome.Deleted;

            // Path is genuinely locked by an active process/driver; schedule removal on next Windows restart.
            if (TryScheduleDeleteOnReboot(normalized, isDirectory))
                return FileSystemDeleteOutcome.ScheduledForReboot;

            throw deleteException ?? new UnauthorizedAccessException($"Access denied deleting '{normalized}'.");
        }

        private static bool PathExists(string path, out bool isDirectory)
        {
            if (Directory.Exists(path))
            {
                isDirectory = true;
                return true;
            }
            if (File.Exists(path))
            {
                isDirectory = false;
                return true;
            }
            isDirectory = false;
            return false;
        }

        private static bool NeedsOwnershipOrAclFix(string path, bool isDirectory)
        {
            try
            {
                var attrs = File.GetAttributes(path);
                if ((attrs & (FileAttributes.ReadOnly | FileAttributes.System)) != 0)
                    return true;

                if (HasRestrictedSecurityDescriptor(path, isDirectory))
                    return true;

                if (isDirectory && (attrs & FileAttributes.ReparsePoint) == 0)
                {
                    // Spot-check immediate children for SYSTEM/TrustedInstaller ownership or ReadOnly/System attributes
                    foreach (var entry in Directory.EnumerateFileSystemEntries(path))
                    {
                        var childAttrs = File.GetAttributes(entry);
                        if ((childAttrs & (FileAttributes.ReadOnly | FileAttributes.System)) != 0)
                            return true;

                        var childIsDir = (childAttrs & FileAttributes.Directory) != 0;
                        if (HasRestrictedSecurityDescriptor(entry, childIsDir))
                            return true;
                    }
                }

                return false;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or PrivilegeNotHeldException or IOException)
            {
                return true;
            }
        }

        private static bool HasRestrictedSecurityDescriptor(string path, bool isDirectory)
        {
            FileSystemSecurity security = isDirectory
                ? new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access)
                : new FileInfo(path).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);

            var ownerSid = security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            if (ownerSid != null)
            {
                if (ownerSid.IsWellKnown(WellKnownSidType.LocalSystemSid) ||
                    ownerSid.IsWellKnown(WellKnownSidType.LocalServiceSid) ||
                    ownerSid.IsWellKnown(WellKnownSidType.NetworkServiceSid) ||
                    ownerSid.Value.StartsWith("S-1-5-80-", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            var adminSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var everyoneSid = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
            SecurityIdentifier? currentUserSid = null;
            try { currentUserSid = WindowsIdentity.GetCurrent().User; } catch { }

            var hasAdminOrUserDelete = false;
            var requiredRights = isDirectory
                ? FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
                : FileSystemRights.Delete;

            var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier));
            foreach (FileSystemAccessRule rule in rules)
            {
                if (rule.IdentityReference is not SecurityIdentifier sid)
                    continue;

                var appliesToAdminsOrUser = sid.Equals(adminSid) ||
                                            sid.Equals(everyoneSid) ||
                                            (currentUserSid != null && sid.Equals(currentUserSid));
                if (!appliesToAdminsOrUser)
                    continue;

                if (rule.AccessControlType == AccessControlType.Deny)
                    return true;

                if (rule.AccessControlType == AccessControlType.Allow &&
                    ((rule.FileSystemRights & FileSystemRights.FullControl) == FileSystemRights.FullControl ||
                     (rule.FileSystemRights & requiredRights) == requiredRights))
                {
                    hasAdminOrUserDelete = true;
                }
            }

            return !hasAdminOrUserDelete;
        }

        private static void TryTakeOwnershipAndGrantFullControl(string path, bool isDirectory)
        {
            var systemDir = Environment.SystemDirectory;
            var takeownPath = Path.Combine(systemDir, "takeown.exe");
            var icaclsPath = Path.Combine(systemDir, "icacls.exe");

            if (isDirectory)
            {
                var takeownExit = RunHiddenProcess(takeownPath, $"/F \"{path}\" /A /R /SKIPSL /D Y");
                if (takeownExit != 0)
                {
                    // On some non-English Windows builds /D expects a localized confirmation character; retry without /D
                    RunHiddenProcess(takeownPath, $"/F \"{path}\" /A /R /SKIPSL");
                }

                RunHiddenProcess(icaclsPath, $"\"{path}\" /setowner *{BuiltinAdministratorsSidString} /T /C /L /Q");
                RunHiddenProcess(icaclsPath, $"\"{path}\" /remove:d *{BuiltinAdministratorsSidString} /T /C /L /Q");
                RunHiddenProcess(icaclsPath, $"\"{path}\" /remove:d *{EveryoneSidString} /T /C /L /Q");
                RunHiddenProcess(icaclsPath, $"\"{path}\" /grant *{BuiltinAdministratorsSidString}:(OI)(CI)F /T /C /L /Q");
            }
            else
            {
                RunHiddenProcess(takeownPath, $"/F \"{path}\" /A");
                RunHiddenProcess(icaclsPath, $"\"{path}\" /setowner *{BuiltinAdministratorsSidString} /C /L /Q");
                RunHiddenProcess(icaclsPath, $"\"{path}\" /remove:d *{BuiltinAdministratorsSidString} /C /L /Q");
                RunHiddenProcess(icaclsPath, $"\"{path}\" /remove:d *{EveryoneSidString} /C /L /Q");
                RunHiddenProcess(icaclsPath, $"\"{path}\" /grant *{BuiltinAdministratorsSidString}:F /C /L /Q");
            }
        }

        private static int RunHiddenProcess(string executable, string arguments, int timeoutMs = 20000)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = executable,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = true
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                    return -1;

                proc.OutputDataReceived += (_, _) => { };
                proc.ErrorDataReceived += (_, _) => { };
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                try { proc.StandardInput.Close(); } catch { }

                if (!proc.WaitForExit(timeoutMs))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    return -1;
                }

                proc.WaitForExit();
                return proc.ExitCode;
            }
            catch
            {
                return -1;
            }
        }

        private static void ClearRestrictiveAttributes(string path, bool isDirectory)
        {
            try
            {
                var attrs = File.GetAttributes(path);
                var cleaned = attrs & ~(FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System);
                if (cleaned != attrs)
                    File.SetAttributes(path, cleaned == 0 ? FileAttributes.Normal : cleaned);

                if (!isDirectory || (attrs & FileAttributes.ReparsePoint) != 0)
                    return;

                foreach (var file in Directory.EnumerateFiles(path))
                {
                    try
                    {
                        var fa = File.GetAttributes(file);
                        var fc = fa & ~(FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System);
                        if (fc != fa)
                            File.SetAttributes(file, fc == 0 ? FileAttributes.Normal : fc);
                    }
                    catch { }
                }

                foreach (var dir in Directory.EnumerateDirectories(path))
                {
                    ClearRestrictiveAttributes(dir, isDirectory: true);
                }
            }
            catch { }
        }

        private static void DeletePathDirect(string path, bool isDirectory)
        {
            if (!isDirectory)
            {
                if (!File.Exists(path)) return;
                ClearRestrictiveAttributes(path, isDirectory: false);
                File.Delete(path);
                return;
            }

            if (!Directory.Exists(path)) return;

            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
            {
                ClearRestrictiveAttributes(path, isDirectory: true);
                Directory.Delete(path, recursive: false);
                return;
            }

            Exception? firstError = null;
            foreach (var file in Directory.EnumerateFiles(path))
            {
                try
                {
                    ClearRestrictiveAttributes(file, isDirectory: false);
                    File.Delete(file);
                }
                catch (Exception ex)
                {
                    firstError ??= ex;
                }
            }

            foreach (var dir in Directory.EnumerateDirectories(path))
            {
                try
                {
                    DeletePathDirect(dir, isDirectory: true);
                }
                catch (Exception ex)
                {
                    firstError ??= ex;
                }
            }

            try
            {
                ClearRestrictiveAttributes(path, isDirectory: true);
                Directory.Delete(path, recursive: false);
            }
            catch (Exception ex)
            {
                firstError ??= ex;
            }

            if (firstError != null && Directory.Exists(path))
                throw firstError;
        }

        private static bool TryScheduleDeleteOnReboot(string path, bool isDirectory)
        {
            var allScheduled = true;
            if (isDirectory && Directory.Exists(path))
            {
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) == 0)
                {
                    try
                    {
                        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                        {
                            if (!MoveFileExW(file, null, MoveFileDelayUntilReboot))
                                allScheduled = false;
                        }

                        var subDirs = Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories)
                            .OrderByDescending(d => d.Length)
                            .ToList();
                        foreach (var subDir in subDirs)
                        {
                            if (!MoveFileExW(subDir, null, MoveFileDelayUntilReboot))
                                allScheduled = false;
                        }
                    }
                    catch
                    {
                        // Best-effort enumeration; still schedule root directory below
                    }
                }
            }

            if (!MoveFileExW(path, null, MoveFileDelayUntilReboot))
                allScheduled = false;

            return allScheduled;
        }

        public JunkConfidenceDetails GetConfidenceDetails(IJunkResult item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));

            var parts = item.Confidence?.ConfidenceParts ?? Enumerable.Empty<UninstallTools.Junk.Confidence.ConfidenceRecord>();
            var groups = parts.GroupBy(part => part.Change > 0).ToList();

            var positives = Localisable.Empty;
            var posGroup = groups.FirstOrDefault(x => x.Key);
            if (posGroup != null)
            {
                var posReasons = posGroup.Where(x => x.Reason.IsNotEmpty()).Select(x => x.Reason).ToArray();
                if (posReasons.Length > 0)
                    positives = string.Join("\n", posReasons);
            }

            var negatives = Localisable.Empty;
            var negGroup = groups.FirstOrDefault(x => !x.Key);
            if (negGroup != null)
            {
                var negReasons = negGroup.Where(x => x.Reason.IsNotEmpty()).Select(x => x.Reason).ToArray();
                if (negReasons.Length > 0)
                    negatives = string.Join("\n", negReasons);
            }

            return new JunkConfidenceDetails(item.Confidence?.GetRawConfidence() ?? 0, positives, negatives);
        }

        public bool HasDisplayableJunk(IEnumerable<IJunkResult> junkItems)
        {
            return junkItems.Any(x => _settings.MessagesShowAllBadJunk || (x.Confidence?.GetRawConfidence() ?? 0) >= 0);
        }
    }
}
