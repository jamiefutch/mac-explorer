---
name: gortex-macexplorer-dialogs-3-dirs
description: "Work in the MacExplorer/Dialogs +3 dirs area — 66 symbols across 7 files (77% cohesion)"
---

# MacExplorer/Dialogs +3 dirs

66 symbols | 7 files | 77% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/Views/ExplorerDialogServiceTests.cs`
- `src/MacExplorer/Dialogs/ExplorerDialogService.cs`
- `src/MacExplorer/Dialogs/IExplorerDialogService.cs`
- `src/MacExplorer/Services/ArchiveService.cs`
- `src/MacExplorer/Services/IArchiveService.cs`
- `src/MacExplorer/ViewModels/FileBrowserViewModel.cs`
- `src/MacExplorer/ViewModels/MainWindowViewModel.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/Views/ExplorerDialogServiceTests.cs` | NameValidationAcceptsSingleNameWithSpacesAndExtension |
| `src/MacExplorer/Dialogs/ExplorerDialogService.cs` | paths, PromptArchiveCreationAsync, title, title, archive, ... |
| `src/MacExplorer/Dialogs/IExplorerDialogService.cs` | acceptLabel, initialName, Format, title, PromptArchiveDestinationAsync, ... |
| `src/MacExplorer/Services/ArchiveService.cs` | ParseListing, output |
| `src/MacExplorer/Services/IArchiveService.cs` | ArchiveEntry, IsDirectory, Modified, Path, IsEncrypted, ... |
| `src/MacExplorer/ViewModels/FileBrowserViewModel.cs` | dialogs, ConfigureDialogs |
| `src/MacExplorer/ViewModels/MainWindowViewModel.cs` | ConfigureDialogs, dialogs |

## Entry Points

- `src/MacExplorer/Dialogs/ExplorerDialogService.cs::ExplorerDialogService.ShowArchiveAsync`

## Connected Communities

- **MacExplorer/Services +4 dirs · Add** (14 cross-edges)
- **MacExplorer/Services +3 dirs · Parse** (2 cross-edges)
- **MacExplorer/Services +7 dirs** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-30")
explore(operation:"context", task:"understand MacExplorer/Dialogs +3 dirs", format:"gcx")
relations(operation:"usages", target:{symbol:"src/MacExplorer/Dialogs/ExplorerDialogService.cs::ExplorerDialogService.ShowArchiveAsync"}, format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
