# Issue 13: Slow Search — Implementation Report

## Problem

Typing in the search box triggered a full recursive scan for every debounced keystroke. Each directory was enumerated through `IFileSystemService.GetFileSystemObjectsAsync`, which for every entry:

- constructed a full `FileItem` or `DirectoryItem` (multiple `stat` calls per entry),
- sorted the directory listing,
- ran in its own `Task.Run`,
- and was then discarded unless the entry matched the query.

The scan also restarted from scratch on each keystroke because the query cancellation token was passed into the traversal.

## Root Cause Measurements

Baseline on `/usr/share` (20,154 entries, 2,915 directories):

| Query | Before |
|---|---|
| `a` | 2,361 ms |
| `ab` | 2,020 ms |
| `abc` | 1,892 ms |
| `conf` | 1,859 ms |
| `config` | 1,798 ms |

Raw parallel directory enumeration of the same tree took ~53 ms, showing that model construction, sorting, and repeated rescans dominated the cost.

## Changes

### Fast directory enumeration

- Added `FileSystemEntry` (`Services/FileSystemEntry.cs`): a lightweight value type holding directory path, name, directory flag, and reparse-point flag.
- Added `IFileSystemService.EnumerateEntries(path, cancellationToken)` and implemented it in `FileSystemService` using `System.IO.Enumeration.FileSystemEnumerable<T>`.
  - Avoids constructing `FileItem`/`DirectoryItem` for non-matching entries.
  - Avoids sorting.
  - Reads names and directory flags directly from the directory enumeration.
  - Detects directory symlinks with `FileInfo.LinkTarget`, which is far cheaper on macOS than reading `FileAttributes` per entry (~2 µs vs ~40–60 µs in local measurements).
  - Preserves cancellation checks per entry and surfaces read failures to callers.

### Shared streaming search index

- Reworked `SearchService.SearchAsync` around a per-root `SearchIndex`:
  - Traversal runs in parallel with bounded workers (2–8) over a `Channel<string>` work queue.
  - Entries are appended to a compact index (`IndexEntry`: directory index, name, directory flag) and streamed to waiting queries.
  - A query scans the index incrementally and returns as soon as it reaches `MaxResults` (with the existing truncation warning) or the build completes.
  - Query cancellation only stops that query's wait; the shared index build continues so subsequent keystrokes reuse it instead of rescanning.
  - Completed indexes are reused with a 15-second sliding lifetime, capped at 4,000,000 entries, with up to four roots cached (dual-pane friendly) and least-recently-used eviction.
  - Indexes expire automatically via a timer so large trees do not retain memory indefinitely.
  - `ClearCache(searchPath)` was added to `ISearchService`; `FileBrowserViewModel` calls it when search is cancelled/cleared, when navigating, and on refresh.
  - Only matching entries are materialized as `FileItem`/`DirectoryItem`, preserving the existing result contract and warnings.

### Tests

- Updated `SearchServiceTests` for the new enumeration seam.
- Added coverage for:
  - index reuse across queries for the same root,
  - cache clearing forcing a rescan,
  - symlinked directory skipping,
  - `MaxResults` truncation and warning,
  - cancelled query not cancelling the shared index build,
  - unreadable descendant warnings and root failure propagation.
- Added `FileSystemServiceTests` coverage for `EnumerateEntries` (names/kinds/symlinks, hidden entries, cancellation, missing directory).

## Results

Same machine, same `/usr/share` tree, cold service per run:

| Query | Before | After |
|---|---|---|
| `config` (cold, 148 results) | 1,798 ms | 55–72 ms |
| `conf` (warm, 258 results) | 1,859 ms | 19–28 ms |
| `abc` (warm, 3 results) | 1,892 ms | 1 ms |
| `ab` (warm, 289 results) | 2,020 ms | 15–35 ms |
| `a` (10,000 results) | 2,361 ms | 521–592 ms |

Larger trees:

- `/usr/local` (154,560 entries): cold scan 465 ms; 10,000-result query ~706 ms.
- `~/projects` (2.15M entries): cold scan ~3.4 s once; subsequent queries 66–138 ms.
- Home directory (~3.97M entries): cold scan ~12 s once; subsequent 10,000-result query ~500 ms.

The remaining cost for broad queries is dominated by materializing `FileItem`/`DirectoryItem` metadata for up to 10,000 matches.

## Verification

- `dotnet test src/MacExplorer.Tests/MacExplorer.Tests.csproj`: 238 passed, 0 failed.
- `dotnet build src/MacExplorer/MacExplorer.csproj`: succeeded with 0 warnings and 0 errors.

## Files Changed

- `src/MacExplorer/Services/FileSystemEntry.cs` (new)
- `src/MacExplorer/Services/IFileSystemService.cs`
- `src/MacExplorer/Services/FileSystemService.cs`
- `src/MacExplorer/Services/ISearchService.cs`
- `src/MacExplorer/Services/SearchService.cs`
- `src/MacExplorer/ViewModels/FileBrowserViewModel.cs`
- `src/MacExplorer.Tests/Services/SearchServiceTests.cs`
- `src/MacExplorer.Tests/Services/FileSystemServiceTests.cs`
