using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MacExplorer.Models;

namespace MacExplorer.Services;

/// <summary>
/// Implementation of search service
/// </summary>
public sealed class SearchResults : List<object>
{
    public IReadOnlyList<string> Warnings { get; }
    public SearchResults(IEnumerable<object> items, IEnumerable<string> warnings) : base(items)
        => Warnings = Array.AsReadOnly(warnings.ToArray());
}

public class SearchService : ISearchService
{
    /// <summary>Upper bound on returned matches so a broad query cannot exhaust memory.</summary>
    public const int MaxResults = 10_000;
    private readonly IFileSystemService _fileSystemService;

    public SearchService(IFileSystemService fileSystemService)
    {
        _fileSystemService = fileSystemService;
    }

    public Task<IEnumerable<object>> SearchAsync(string query, string searchPath, System.Threading.CancellationToken cancellationToken = default)
        => Task.Run<IEnumerable<object>>(async () =>
    {
        if (string.IsNullOrWhiteSpace(query)) return Array.Empty<object>();
        var root = PathSafety.FullPath(searchPath);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        var results = new List<object>();
        var warnings = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        var limitReached = false;
        while (pending.Count > 0 && !limitReached)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = pending.Pop();
            try
            {
                // Materialize inside the guarded block: iterator errors are read failures too.
                var items = (await _fileSystemService.GetFileSystemObjectsAsync(path, cancellationToken))
                    .OfType<FileSystemObject>().ToArray();
                foreach (var item in items)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (item.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add(item);
                        if (results.Count >= MaxResults)
                        {
                            warnings.Add($"Showing the first {MaxResults} results; refine the search to narrow it down.");
                            limitReached = true;
                            break;
                        }
                    }
                    if (item.IsFolder && (item.Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(item.Path);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                if (PathSafety.Comparer.Equals(path, root)) throw;
                warnings.Add($"{path}: {ex.Message}");
            }
        }
        return new SearchResults(results, warnings);
    }, cancellationToken);

    public async Task<IEnumerable<object>> FilterAsync(IEnumerable<object> items, SearchFilters filters)
    {
        if (items == null)
            return Enumerable.Empty<object>();

        var filtered = items.AsEnumerable();

        if (!string.IsNullOrEmpty(filters.NameContains))
        {
            filtered = filtered.Where(item =>
            {
                var name = item switch
                {
                    FileItem f => f.Name,
                    DirectoryItem d => d.Name,
                    _ => ""
                };
                return name.Contains(filters.NameContains!, StringComparison.OrdinalIgnoreCase);
            });
        }

        if (!string.IsNullOrEmpty(filters.Extension))
        {
            filtered = filtered.Where(item =>
            {
                return item switch
                {
                    FileItem f => f.Extension.Equals(filters.Extension!, StringComparison.OrdinalIgnoreCase),
                    _ => false
                };
            });
        }

        if (filters.DateFrom.HasValue)
        {
            filtered = filtered.Where(item =>
            {
                var dateModified = item switch
                {
                    FileItem f => f.DateModified,
                    DirectoryItem d => d.DateModified,
                    _ => DateTime.MinValue
                };
                return dateModified >= filters.DateFrom.Value;
            });
        }

        if (filters.DateTo.HasValue)
        {
            filtered = filtered.Where(item =>
            {
                var dateModified = item switch
                {
                    FileItem f => f.DateModified,
                    DirectoryItem d => d.DateModified,
                    _ => DateTime.MaxValue
                };
                return dateModified <= filters.DateTo.Value;
            });
        }

        if (filters.MinSize.HasValue)
        {
            filtered = filtered.Where(item =>
            {
                var size = item switch
                {
                    FileItem f => f.Size,
                    DirectoryItem d => d.Size,
                    _ => 0
                };
                return size >= filters.MinSize.Value;
            });
        }

        if (filters.MaxSize.HasValue)
        {
            filtered = filtered.Where(item =>
            {
                var size = item switch
                {
                    FileItem f => f.Size,
                    DirectoryItem d => d.Size,
                    _ => long.MaxValue
                };
                return size <= filters.MaxSize.Value;
            });
        }

        if (filters.IsFolder.HasValue)
        {
            filtered = filtered.Where(item =>
            {
                return item switch
                {
                    DirectoryItem d => filters.IsFolder.Value,
                    FileItem f => !filters.IsFolder.Value,
                    _ => false
                };
            });
        }

        if (filters.IsFile.HasValue)
        {
            filtered = filtered.Where(item =>
            {
                return item switch
                {
                    FileItem f => filters.IsFile.Value,
                    DirectoryItem d => !filters.IsFile.Value,
                    _ => false
                };
            });
        }

        return await Task.FromResult(filtered.Cast<object>());
    }

    public async Task<IEnumerable<object>> SpotlightSearchAsync(string query)
    {
        // macOS Spotlight search implementation
        // This would use the mdls command or Core Spotlight API via native interop
        // For now, fall back to regular search
        throw new NotSupportedException("Spotlight integration is not available. Search within an explicit folder instead.");
    }
}
