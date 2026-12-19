using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Klocman.Tools;
using UninstallTools.Junk.Containers;

namespace BulkCrapUninstaller.Application.Services
{
    public sealed record JunkBackupResult(
        string BackupDirectory,
        int SucceededCount,
        IReadOnlyList<string> FailedMessages,
        IReadOnlyList<string> DisplayFailedMessages)
    {
        public bool HasFailures => FailedMessages.Count > 0;
    }

    public interface IJunkBackupService
    {
        string GetUniqueBackupFolderName(DateTime? timestamp = null);

        Task<JunkBackupResult> BackupItemsAsync(
            string parentBackupDirectory,
            IEnumerable<IJunkResult> junkItems,
            bool enableNtfsCompression = true,
            CancellationToken cancellationToken = default);
    }

    public sealed class JunkBackupService : IJunkBackupService
    {
        private static readonly string BackupDateFormat =
            new CultureInfo("en-US", false).DateTimeFormat.SortableDateTimePattern
                .Replace(':', '-')
                .Replace('T', '_');

        public string GetUniqueBackupFolderName(DateTime? timestamp = null)
        {
            var dt = timestamp ?? DateTime.Now;
            return "FU Backup " + dt.ToString(BackupDateFormat, CultureInfo.InvariantCulture);
        }

        public async Task<JunkBackupResult> BackupItemsAsync(
            string parentBackupDirectory,
            IEnumerable<IJunkResult> junkItems,
            bool enableNtfsCompression = true,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(parentBackupDirectory) || !Directory.Exists(parentBackupDirectory))
                throw new DirectoryNotFoundException($"The parent backup directory does not exist: {parentBackupDirectory}");

            var targetDir = Path.Combine(parentBackupDirectory, GetUniqueBackupFolderName());
            Directory.CreateDirectory(targetDir);

            if (enableNtfsCompression)
            {
                try
                {
                    FilesystemTools.CompressDirectory(targetDir, TimeSpan.FromMinutes(2));
                }
                catch
                {
                    // Compression is optional (non-NTFS volumes or restricted environments)
                }
            }

            var items = junkItems.ToList();
            var failed = new List<string>();
            var succeeded = 0;

            await Task.Run(() =>
            {
                foreach (var junkNode in items)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        junkNode.Backup(targetDir);
                        succeeded++;
                    }
                    catch (Exception ex)
                    {
                        var displayName = junkNode.GetDisplayName();
                        failed.Add(ex.Message + " - " + displayName);
                        Console.WriteLine($"Backup failed for item {displayName} with exception: {ex}");
                    }
                }
            }, cancellationToken).ConfigureAwait(false);

            failed.Sort(StringComparer.OrdinalIgnoreCase);

            var displayFailed = failed.Count > 6
                ? failed.Take(5).Concat(new[] { "... (check log for the full list)" }).ToList()
                : failed.ToList();

            return new JunkBackupResult(targetDir, succeeded, failed, displayFailed);
        }
    }
}
