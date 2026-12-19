using System;
using System.Threading;
using System.Threading.Tasks;

namespace BulkCrapUninstaller.Application.Abstractions
{
    public interface IProgressReporter
    {
        void SetTitle(string title);
        void SetPrimaryProgress(int current, int maximum, string? message = null);
        void SetPrimaryIndeterminate(string? message = null);
        void SetSecondaryVisible(bool visible);
        void SetSecondaryProgress(int current, int maximum, string? message = null);
        void SetSecondaryIndeterminate(string? message = null);
        CancellationToken CancellationToken { get; }
    }

    public interface IProgressService
    {
        Task<Exception?> RunWithProgressAsync(string title, Func<IProgressReporter, Task> work, bool canCancel = true);
    }
}
