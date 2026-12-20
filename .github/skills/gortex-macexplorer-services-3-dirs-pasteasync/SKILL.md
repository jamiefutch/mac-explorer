---
name: gortex-macexplorer-services-3-dirs-pasteasync
description: "Work in the MacExplorer/Services +3 dirs · PasteAsync area — 147 symbols across 10 files (81% cohesion)"
---

# MacExplorer/Services +3 dirs · PasteAsync

147 symbols | 10 files | 81% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/ExplorerFixture.cs`
- `src/MacExplorer.Tests/Services/ClipboardServiceTests.cs`
- `src/MacExplorer/Services/AvaloniaFileClipboardProvider.cs`
- `src/MacExplorer/Services/ClipboardService.cs`
- `src/MacExplorer/Services/FileSystemService.cs`
- `src/MacExplorer/Services/IClipboardService.cs`
- `src/MacExplorer/Services/IFileClipboardProvider.cs`
- `src/MacExplorer/Services/IUndoRedoService.cs`
- `src/MacExplorer/Services/PasteResult.cs`
- `src/MacExplorer/ViewModels/FileBrowserViewModel.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/ExplorerFixture.cs` | ExplorerFixture.<init>, paths, operation, SetClipboard |
| `src/MacExplorer.Tests/Services/ClipboardServiceTests.cs` | MemoryFileClipboardProvider, RecordingProgress, CutFolderOntoItselfIsANoopNotADescendantMove, PartialCutConsumesOnlySuccessfulEntriesAndFailedEntryCanBeRetried, value, ... |
| `src/MacExplorer/Services/AvaloniaFileClipboardProvider.cs` | GetMainWindow, SetFilesAsync, paths, AvaloniaFileClipboardProvider, GetFilesAsync |
| `src/MacExplorer/Services/ClipboardService.cs` | right, left, UniquePath, parent, GetPasteSnapshotAsync, ... |
| `src/MacExplorer/Services/FileSystemService.cs` | Canonical, s_canonicalCache, Comparer, parent, path, ... |
| `src/MacExplorer/Services/IClipboardService.cs` | destinationPath, CopyAsync, None, Copy, ClipboardOperation, ... |
| `src/MacExplorer/Services/IFileClipboardProvider.cs` | paths, GetFilesAsync, SetFilesAsync, IFileClipboardProvider |
| `src/MacExplorer/Services/IUndoRedoService.cs` | operation, RecordOperationAsync |
| `src/MacExplorer/Services/PasteResult.cs` | SourcePath, IsCancelled, PasteResult.<init>, clipboardSyncError, PasteItemResult, ... |
| `src/MacExplorer/ViewModels/FileBrowserViewModel.cs` | total, PasteAsync, details, activity, UpdateClipboardAsync, ... |

## Entry Points

- `src/MacExplorer.Tests/Services/ClipboardServiceTests.cs::ClipboardServiceTests.PartialCutConsumesOnlySuccessfulEntriesAndFailedEntryCanBeRetried`
- `src/MacExplorer.Tests/Services/ClipboardServiceTests.cs::ClipboardServiceTests.CollisionResultReportsActualDestinationAndCopyPersistsAcrossPastes`
- `src/MacExplorer.Tests/Services/ClipboardServiceTests.cs::ClipboardServiceTests.CutOperationIsPreservedWhenSystemClipboardReturnsSymlinkResolvedOrTrailingSeparatorPaths`
- `src/MacExplorer.Tests/Services/ClipboardServiceTests.cs::ClipboardServiceTests.SystemClipboardChangesReplaceStaleInternalFileClipboard`
- `src/MacExplorer.Tests/ExplorerFixture.cs::ExplorerFixture.<init>`

## Connected Communities

- **MacExplorer.Tests/Services +6 dirs** (27 cross-edges)
- **MacExplorer · FullPath** (11 cross-edges)
- **MacExplorer/Services +3 dirs · Parse** (9 cross-edges)
- **MacExplorer/ViewModels +2 dirs** (3 cross-edges)
- **MacExplorer/Services +4 dirs · Add** (2 cross-edges)
- **MacExplorer/ViewModels · NotifyOperationFailureAsync** (2 cross-edges)
- **MacExplorer/Services +7 dirs** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-13")
explore(operation:"context", task:"understand MacExplorer/Services +3 dirs · PasteAsync", format:"gcx")
relations(operation:"usages", target:{symbol:"src/MacExplorer.Tests/Services/ClipboardServiceTests.cs::ClipboardServiceTests.PartialCutConsumesOnlySuccessfulEntriesAndFailedEntryCanBeRetried"}, format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
