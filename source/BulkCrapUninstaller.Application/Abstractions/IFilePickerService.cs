using System.Collections.Generic;
using System.Threading.Tasks;

namespace BulkCrapUninstaller.Application.Abstractions
{
    public sealed record FileTypeFilter(string DisplayName, params string[] Extensions);

    public interface IFilePickerService
    {
        Task<string?> PickOpenFileAsync(string title, IReadOnlyList<FileTypeFilter> filters, string? initialDirectory = null);
        Task<string?> PickSaveFileAsync(string title, string suggestedFileName, IReadOnlyList<FileTypeFilter> filters, string? initialDirectory = null);
        Task<string?> PickFolderAsync(string title, string? initialDirectory = null);
    }
}
