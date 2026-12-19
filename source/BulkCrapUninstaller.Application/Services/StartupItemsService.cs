using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BulkCrapUninstaller.Application.Abstractions;
using BulkCrapUninstaller.Application.Models;
using UninstallTools.Startup;
using UninstallTools.Startup.Normal;

namespace BulkCrapUninstaller.Application.Services
{
    public interface IStartupItemsService
    {
        Task<IReadOnlyList<StartupEntryBase>> GetAllStartupItemsAsync(CancellationToken cancellationToken = default);
        IReadOnlyList<StartupItemModel> FilterByCategory(IEnumerable<StartupItemModel> items, StartupFilterCategory category);
        void SetDisabled(IEnumerable<StartupEntryBase> entries, bool disabled);
        void SetAllUsers(IEnumerable<StartupEntryBase> entries, bool allUsers);
        void MoveToRegistry(IEnumerable<StartupEntryBase> entries);
        void Delete(IEnumerable<StartupEntryBase> entries);
        void CreateBackup(IEnumerable<StartupEntryBase> entries, string backupDirectory);
        void OpenStartupLocations(IEnumerable<StartupEntryBase> entries);
        void OpenCommandFileLocations(IEnumerable<StartupEntryBase> entries);
        void RunCommands(IEnumerable<StartupEntryBase> entries);
    }

    public sealed class StartupItemsService : IStartupItemsService
    {
        private readonly IProcessLauncher _processLauncher;

        public StartupItemsService(IProcessLauncher processLauncher)
        {
            _processLauncher = processLauncher ?? throw new ArgumentNullException(nameof(processLauncher));
        }

        public Task<IReadOnlyList<StartupEntryBase>> GetAllStartupItemsAsync(CancellationToken cancellationToken = default)
        {
            return Task.Run<IReadOnlyList<StartupEntryBase>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var results = new List<StartupEntryBase>();
                try
                {
                    foreach (var item in StartupManager.GetAllStartupItems())
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (item != null)
                            results.Add(item);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Error enumerating startup items: " + ex);
                }

                return results;
            }, cancellationToken);
        }

        public IReadOnlyList<StartupItemModel> FilterByCategory(IEnumerable<StartupItemModel> items, StartupFilterCategory category)
        {
            return items
                .Where(item => category == StartupFilterCategory.All || item.Category == category)
                .OrderBy(item => item.ProgramName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        public void SetDisabled(IEnumerable<StartupEntryBase> entries, bool disabled)
        {
            foreach (var entry in entries)
                entry.Disabled = disabled;
        }

        public void SetAllUsers(IEnumerable<StartupEntryBase> entries, bool allUsers)
        {
            foreach (var entry in entries.OfType<StartupEntry>())
                entry.AllUsers = allUsers;
        }

        public void MoveToRegistry(IEnumerable<StartupEntryBase> entries)
        {
            foreach (var entry in entries.OfType<StartupEntry>())
                StartupEntryManager.MoveToRegistry(entry);
        }

        public void Delete(IEnumerable<StartupEntryBase> entries)
        {
            foreach (var entry in entries)
                entry.Delete();
        }

        public void CreateBackup(IEnumerable<StartupEntryBase> entries, string backupDirectory)
        {
            if (string.IsNullOrWhiteSpace(backupDirectory) || !Directory.Exists(backupDirectory))
                throw new DirectoryNotFoundException(backupDirectory);

            foreach (var entry in entries)
                entry.CreateBackup(backupDirectory);
        }

        public void OpenStartupLocations(IEnumerable<StartupEntryBase> entries)
        {
            StartupManager.OpenStartupEntryLocations(entries);
        }

        public void OpenCommandFileLocations(IEnumerable<StartupEntryBase> entries)
        {
            foreach (var entry in entries)
            {
                if (string.IsNullOrEmpty(entry.CommandFilePath))
                    throw new IOException("Invalid command path:\n" + entry.Command);

                _processLauncher.OpenExplorerFocusedOn(entry.CommandFilePath);
            }
        }

        public void RunCommands(IEnumerable<StartupEntryBase> entries)
        {
            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.Command))
                    continue;
                if (!_processLauncher.StartProcess(entry.Command, useShellExecute: true))
                    break;
            }
        }
    }
}
