using System.Collections.Generic;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>
/// Interface for search service
/// </summary>
public interface ISearchService
{
    /// <summary>
    /// Search for files and folders
    /// </summary>
    Task<IEnumerable<object>> SearchAsync(string query, string searchPath, System.Threading.CancellationToken cancellationToken = default);

    void ClearCache(string searchPath);
}
