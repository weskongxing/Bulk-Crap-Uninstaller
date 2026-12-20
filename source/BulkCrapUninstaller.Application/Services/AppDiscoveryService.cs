using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UninstallTools;
using UninstallTools.Factory;
using UninstallTools.Startup;

namespace BulkCrapUninstaller.Application.Services
{
    public sealed record AppDiscoveryProgress(
        int CurrentCount,
        int TotalCount,
        string? Message,
        int InnerCurrentCount = 0,
        int InnerTotalCount = 0,
        string? InnerMessage = null);

    public interface IAppDiscoveryService
    {
        Task<IReadOnlyList<ApplicationUninstallerEntry>> DiscoverApplicationsAsync(
            IProgress<AppDiscoveryProgress>? progress = null,
            CancellationToken cancellationToken = default);

        void ReassignStartupEntries(
            IEnumerable<ApplicationUninstallerEntry> applications,
            IEnumerable<StartupEntryBase>? startupEntries = null);
    }

    public sealed class AppDiscoveryService : IAppDiscoveryService
    {
        public Task<IReadOnlyList<ApplicationUninstallerEntry>> DiscoverApplicationsAsync(
            IProgress<AppDiscoveryProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var discoveryTask = Task.Run<IReadOnlyList<ApplicationUninstallerEntry>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                var results = ApplicationUninstallerFactory.GetUninstallerEntries(report =>
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    progress?.Report(new AppDiscoveryProgress(
                        report.CurrentCount,
                        report.TotalCount,
                        report.Message,
                        report.Inner?.CurrentCount ?? 0,
                        report.Inner?.TotalCount ?? 0,
                        report.Inner?.Message));
                });

                return results.ToList();
            }, cancellationToken);

            return AwaitWithCancellationAsync(discoveryTask, cancellationToken);
        }

        private static async Task<IReadOnlyList<ApplicationUninstallerEntry>> AwaitWithCancellationAsync(
            Task<IReadOnlyList<ApplicationUninstallerEntry>> discoveryTask,
            CancellationToken cancellationToken)
        {
            try
            {
                return await discoveryTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Observe any fault that occurs if the underlying synchronous factory finishes after cancel.
                _ = discoveryTask.ContinueWith(
                    static t => _ = t.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                throw;
            }
        }

        public void ReassignStartupEntries(
            IEnumerable<ApplicationUninstallerEntry> applications,
            IEnumerable<StartupEntryBase>? startupEntries = null)
        {
            var appList = applications as IList<ApplicationUninstallerEntry> ?? applications.ToList();
            if (appList.Count == 0)
                return;

            var entries = startupEntries?.ToList() ?? StartupManager.GetAllStartupItems().ToList();
            StartupManager.AssignStartupEntries(appList, entries);
        }
    }
}
