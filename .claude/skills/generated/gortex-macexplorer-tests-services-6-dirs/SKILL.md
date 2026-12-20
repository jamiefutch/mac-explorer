---
name: gortex-macexplorer-tests-services-6-dirs
description: "Work in the MacExplorer.Tests/Services +6 dirs area — 112 symbols across 13 files (68% cohesion)"
---

# MacExplorer.Tests/Services +6 dirs

112 symbols | 13 files | 68% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/ExplorerFixture.cs`
- `src/MacExplorer.Tests/Models/FileSystemObjectTests.cs`
- `src/MacExplorer.Tests/Services/ArchiveServiceTests.cs`
- `src/MacExplorer.Tests/Services/FileSystemServiceTests.cs`
- `src/MacExplorer.Tests/Services/GhosttyThemeTests.cs`
- `src/MacExplorer.Tests/Services/SearchServiceTests.cs`
- `src/MacExplorer.Tests/Services/SettingsServiceTests.cs`
- `src/MacExplorer.Tests/ViewModels/FileBrowserViewModelTests.cs`
- `src/MacExplorer.Tests/Views/FolderPaneViewTests.cs`
- `src/MacExplorer/Converters/ExplorerConverters.cs`
- `src/MacExplorer/Services/FileSystemService.cs`
- `src/MacExplorer/Services/IFileSystemService.cs`
- `src/MacExplorer/Services/ISearchService.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/ExplorerFixture.cs` | Folder, name, File, Dispose, TemporaryDirectory, ... |
| `src/MacExplorer.Tests/Models/FileSystemObjectTests.cs` | Fact |
| `src/MacExplorer.Tests/Services/ArchiveServiceTests.cs` | Folder, TemporaryDirectory.<init>, Path, directory, ArchiveServiceTests, ... |
| `src/MacExplorer.Tests/Services/FileSystemServiceTests.cs` | GetFileSystemObjectsAsync_HonorsCancellationBeforeEnumeration, GetFileSystemObjectsAsync_RejectsEmptyPathThroughPublicApi, CrossDeviceError, CreateFolderAsync_RejectsExistingName, errorCode, ... |
| `src/MacExplorer.Tests/Services/GhosttyThemeTests.cs` | DiscoverLocalThemesPrefersFirstDirectoryOnIdCollision |
| `src/MacExplorer.Tests/Services/SearchServiceTests.cs` | SearchHonorsCancellationTokenBeforeEnumeration, SearchAsync_ShouldReturnEmptyWhenQueryIsEmpty, SearchRecursesCaseInsensitivelyAndReturnsRealMatches, SearchReportsUnreadableDescendantButPropagatesUnreadableRoot |
| `src/MacExplorer.Tests/Services/SettingsServiceTests.cs` | LiveRefreshPicksUpNewFilesAfterDebounce, fileSystem, CopyTransferKeepsExistingDestinationAndUsesCollisionSuffix, CorruptSettingsFallBackToDefaultsAndPreserveBackup, MoveTransferMovesFileAndSkipsSameFolderNoOp, ... |
| `src/MacExplorer.Tests/ViewModels/FileBrowserViewModelTests.cs` | AncestorDeleteOrRenameRefreshRecoversWithoutStaleFiles, rename |
| `src/MacExplorer.Tests/Views/FolderPaneViewTests.cs` | IconThumbnailLoadsSupportedImagesAndIgnoresOtherFiles |
| `src/MacExplorer/Converters/ExplorerConverters.cs` | parameter, culture, value, FileThumbnailConverter, parameter, ... |
| `src/MacExplorer/Services/FileSystemService.cs` | RenameAsync, error, sourcePath, destinationPath, newName, ... |
| `src/MacExplorer/Services/IFileSystemService.cs` | folderName, permanently, path, parentPath, path, ... |
| `src/MacExplorer/Services/ISearchService.cs` | SearchAsync, cancellationToken, searchPath, query |

## Entry Points

- `src/MacExplorer.Tests/Services/FileSystemServiceTests.cs::FileSystemServiceTests.CopyAsyncRecreatesFileAndDirectorySymbolicLinksWithoutFollowingOrRecursing`
- `src/MacExplorer.Tests/Services/FileSystemServiceTests.cs::FileSystemServiceTests.FileOperationsRoundTripAgainstTemporaryFilesystem`
- `src/MacExplorer.Tests/Services/SearchServiceTests.cs::SearchServiceTests.SearchReportsUnreadableDescendantButPropagatesUnreadableRoot`
- `src/MacExplorer.Tests/Services/GhosttyThemeTests.cs::GhosttyThemeTests.DiscoverLocalThemesPrefersFirstDirectoryOnIdCollision`
- `src/MacExplorer.Tests/Services/SettingsServiceTests.cs::FileTransferTests.MoveTransferMovesFileAndSkipsSameFolderNoOp`

## Connected Communities

- **MacExplorer · FullPath** (18 cross-edges)
- **MacExplorer/Services +4 dirs · Add** (3 cross-edges)
- **MacExplorer/Services +3 dirs · PasteAsync** (1 cross-edges)
- **MacExplorer/Services +3 dirs · Parse** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-1")
explore(operation:"context", task:"understand MacExplorer.Tests/Services +6 dirs", format:"gcx")
relations(operation:"usages", target:{symbol:"src/MacExplorer.Tests/Services/FileSystemServiceTests.cs::FileSystemServiceTests.CopyAsyncRecreatesFileAndDirectorySymbolicLinksWithoutFollowingOrRecursing"}, format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
