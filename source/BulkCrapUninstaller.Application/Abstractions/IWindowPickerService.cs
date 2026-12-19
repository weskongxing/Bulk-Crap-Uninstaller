using System.Threading;
using System.Threading.Tasks;

namespace BulkCrapUninstaller.Application.Abstractions
{
    public sealed record WindowPickResult(
        nint WindowHandle,
        int ProcessId,
        string? WindowTitle,
        string? ProcessName,
        string? ExecutablePath,
        string? DirectoryPath);

    public interface IWindowPickerService
    {
        Task<WindowPickResult?> PickWindowAsync(CancellationToken cancellationToken = default);
    }
}
