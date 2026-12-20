---
name: gortex-macexplorer-fullpath
description: "Work in the MacExplorer · FullPath area — 64 symbols across 4 files (57% cohesion)"
---

# MacExplorer · FullPath

64 symbols | 4 files | 57% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer/Services/FileSystemService.cs`
- `src/MacExplorer/ViewModels/FileBrowserViewModel.cs`
- `src/MacExplorer/ViewModels/MainWindowViewModel.cs`
- `src/MacExplorer/Views/FolderPaneView.axaml.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer/Services/FileSystemService.cs` | path, ClearCanonicalCache, DeleteAsync, ValidateName, path, ... |
| `src/MacExplorer/ViewModels/FileBrowserViewModel.cs` | name, parent, CreateFolderAsync, MutateAsync, name, ... |
| `src/MacExplorer/ViewModels/MainWindowViewModel.cs` | leftPath, dualPane, CanRename, rightPath, SetInitialPaths |
| `src/MacExplorer/Views/FolderPaneView.axaml.cs` | sender, OnDrop, e |

## Connected Communities

- **MacExplorer/Services +3 dirs · PasteAsync** (4 cross-edges)
- **MacExplorer/ViewModels +2 dirs** (3 cross-edges)
- **MacExplorer/Services +3 dirs · Parse** (3 cross-edges)
- **MacExplorer/Services +7 dirs** (2 cross-edges)
- **MacExplorer/ViewModels · NotifyOperationFailureAsync** (2 cross-edges)
- **MacExplorer/Dialogs +3 dirs** (2 cross-edges)
- **MacExplorer/Views · OnDragOver** (2 cross-edges)
- **MacExplorer/Views +3 dirs** (1 cross-edges)
- **MacExplorer/Services · MoveToMacTrash** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-16")
explore(operation:"context", task:"understand MacExplorer · FullPath", format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
