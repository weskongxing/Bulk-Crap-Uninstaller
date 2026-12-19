using System.Threading;
using System.Threading.Tasks;

namespace BulkCrapUninstaller.Application.Abstractions
{
    public interface IProcessLauncher
    {
        bool StartProcess(string fileName, string? arguments = null, bool useShellExecute = true, string? workingDirectory = null);
        Task<int> StartAndWaitAsync(string fileName, string? arguments = null, string? workingDirectory = null, CancellationToken cancellationToken = default);
        bool OpenUrl(string url);
        bool OpenFolder(string path);
        bool OpenExplorerFocusedOn(string fileOrFolderPath);
        bool OpenRegeditAt(string registryPath);
        bool OpenControlPanelApplet(string canonicalName);
        bool TakeOwnershipOfDirectory(string directoryPath);
        bool IsNetworkAvailable();
    }
}
