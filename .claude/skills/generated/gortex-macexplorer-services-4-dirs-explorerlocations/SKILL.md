---
name: gortex-macexplorer-services-4-dirs-explorerlocations
description: "Work in the MacExplorer/Services +4 dirs · ExplorerLocations area — 52 symbols across 6 files (74% cohesion)"
---

# MacExplorer/Services +4 dirs · ExplorerLocations

52 symbols | 6 files | 74% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/Services/SettingsServiceTests.cs`
- `src/MacExplorer.Tests/ViewModels/MainWindowViewModelTests.cs`
- `src/MacExplorer/App.xaml.cs`
- `src/MacExplorer/Services/DualPaneService.cs`
- `src/MacExplorer/Services/ExplorerLocations.cs`
- `src/MacExplorer/ViewModels/SidebarViewModel.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/Services/SettingsServiceTests.cs` | WithFallbacksPreservesLiveRefreshSetting, SettingsServiceTests |
| `src/MacExplorer.Tests/ViewModels/MainWindowViewModelTests.cs` | SavedColumnSelectionRoundTripsThroughSettingsJson, InvalidSavedColumnSelectionFallsBackToCurrentDefaults |
| `src/MacExplorer/App.xaml.cs` | services, OnFrameworkInitializationCompleted, ConfigureServices |
| `src/MacExplorer/Services/DualPaneService.cs` | SetActivePane, _leftPath, DualPaneService, _isDualPaneEnabled, _rightPath, ... |
| `src/MacExplorer/Services/ExplorerLocations.cs` | InitialRightPath, Resolve, ThemeId, PicturesPath, HomePath, ... |
| `src/MacExplorer/ViewModels/SidebarViewModel.cs` | locations, SidebarViewModel.<init> |

## Connected Communities

- **MacExplorer.Tests/Services +6 dirs** (1 cross-edges)
- **MacExplorer/Services · TrySetApplicationIcon** (1 cross-edges)
- **MacExplorer/Services +7 dirs** (1 cross-edges)
- **MacExplorer/Services +3 dirs · Parse** (1 cross-edges)
- **MacExplorer/Services +4 dirs · Add** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-14")
explore(operation:"context", task:"understand MacExplorer/Services +4 dirs · ExplorerLocations", format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
