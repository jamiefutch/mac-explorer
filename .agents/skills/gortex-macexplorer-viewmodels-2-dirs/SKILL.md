---
name: gortex-macexplorer-viewmodels-2-dirs
description: "Work in the MacExplorer/ViewModels +2 dirs area — 191 symbols across 6 files (82% cohesion)"
---

# MacExplorer/ViewModels +2 dirs

191 symbols | 6 files | 82% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/Services/NavigationHistoryServiceTests.cs`
- `src/MacExplorer/Services/NavigationHistoryService.cs`
- `src/MacExplorer/Services/SearchService.cs`
- `src/MacExplorer/ViewModels/FileBrowserViewModel.cs`
- `src/MacExplorer/ViewModels/FileOperationActivityViewModel.cs`
- `src/MacExplorer/ViewModels/PaneViewModel.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/Services/NavigationHistoryServiceTests.cs` | NavigateBackAndForward_TracksLocations, NavigationHistoryServiceTests |
| `src/MacExplorer/Services/NavigationHistoryService.cs` | CanGoBack, GoBack, Current, path, NavigationHistoryService, ... |
| `src/MacExplorer/Services/SearchService.cs` | Warnings, items, warnings, SearchResults, SearchResults.<init> |
| `src/MacExplorer/ViewModels/FileBrowserViewModel.cs` | selectedPaths, _showStatusMessages, _isSearching, ShowEmptyState, query, ... |
| `src/MacExplorer/ViewModels/FileOperationActivityViewModel.cs` | CancelCommand, _canDismiss, DismissCommand, _details, _canCancel, ... |
| `src/MacExplorer/ViewModels/PaneViewModel.cs` | Browser, PaneViewModel, PaneViewModel.<init>, browser, initialPath, ... |

## Connected Communities

- **MacExplorer/Services +7 dirs** (5 cross-edges)
- **MacExplorer · FullPath** (4 cross-edges)
- **MacExplorer/Services +3 dirs · Parse** (2 cross-edges)
- **MacExplorer/Services +4 dirs · Add** (1 cross-edges)
- **MacExplorer/ViewModels · NotifyOperationFailureAsync** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-28")
explore(operation:"context", task:"understand MacExplorer/ViewModels +2 dirs", format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
