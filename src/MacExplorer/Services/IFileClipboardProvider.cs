using System.Collections.Generic;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public interface IFileClipboardProvider
{
    Task SetFilesAsync(IReadOnlyCollection<string> paths);
    Task<IReadOnlyList<string>> GetFilesAsync();
}
