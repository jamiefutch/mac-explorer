using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>
/// Interface for search service
/// </summary>
public interface ISearchService
{
    /// <summary>
    /// Search for files and folders. <paramref name="found"/> receives consecutive groups of the
    /// result, on any thread, while the search is running; the last items may only be in the result.
    /// </summary>
    Task<IEnumerable<object>> SearchAsync(string query, string searchPath, System.Threading.CancellationToken cancellationToken = default,
        IProgress<IReadOnlyList<object>>? found = null);

    void ClearCache(string searchPath);
}
