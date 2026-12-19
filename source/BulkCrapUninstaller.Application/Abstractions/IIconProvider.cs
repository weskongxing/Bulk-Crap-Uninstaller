using System.Threading;
using System.Threading.Tasks;
using UninstallTools;

namespace BulkCrapUninstaller.Application.Abstractions
{
    public interface IIconProvider
    {
        Task<byte[]?> GetApplicationIconPngAsync(ApplicationUninstallerEntry entry, CancellationToken cancellationToken = default);
        Task<byte[]?> GetFileIconPngAsync(string filePath, CancellationToken cancellationToken = default);
        void ClearCache();
    }
}
