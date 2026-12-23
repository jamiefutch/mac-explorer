using System;
using System.Collections.Generic;
using System.IO;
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

    /// <summary>
    /// Filter file system objects by criteria
    /// </summary>
    Task<IEnumerable<object>> FilterAsync(IEnumerable<object> items, SearchFilters filters);

    void ClearCache(string searchPath);

    /// <summary>
    /// Search using Spotlight (macOS)
    /// </summary>
    Task<IEnumerable<object>> SpotlightSearchAsync(string query);
}

public class SearchFilters
{
    public string? NameContains { get; set; }
    public string? Extension { get; set; }
    public DateTime? DateFrom { get; set; }
    public DateTime? DateTo { get; set; }
    public long? MinSize { get; set; }
    public long? MaxSize { get; set; }
    public bool? IsFolder { get; set; }
    public bool? IsFile { get; set; }
}
