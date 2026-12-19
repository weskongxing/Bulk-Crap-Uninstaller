using System.Threading.Tasks;

namespace BulkCrapUninstaller.Application.Abstractions
{
    public interface IClipboardService
    {
        Task SetTextAsync(string text);
        Task<string?> GetTextAsync();
    }
}
