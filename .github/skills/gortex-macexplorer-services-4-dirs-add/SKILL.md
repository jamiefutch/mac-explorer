---
name: gortex-macexplorer-services-4-dirs-add
description: "Work in the MacExplorer/Services +4 dirs · Add area — 76 symbols across 9 files (73% cohesion)"
---

# MacExplorer/Services +4 dirs · Add

76 symbols | 9 files | 73% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/Services/AppVersionTests.cs`
- `src/MacExplorer/App.xaml.cs`
- `src/MacExplorer/Services/GhosttyThemes.cs`
- `src/MacExplorer/Services/RexControlResources.cs`
- `src/MacExplorer/Services/SearchService.cs`
- `src/MacExplorer/Services/WindowRegistryService.cs`
- `src/MacExplorer/ViewModels/SidebarViewModel.cs`
- `src/MacExplorer/Views/FolderPaneView.axaml.cs`
- `src/MacExplorer/Views/MainWindow.xaml.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/Services/AppVersionTests.cs` | GetDisplayVersionReturnsCurrentVersionWithoutBuildMetadata, AppVersionTests, FormatAboutMessageIncludesVersionAndDescription |
| `src/MacExplorer/App.xaml.cs` | sender, Windows, Themes, FormatAboutMessage, GetDisplayVersion, ... |
| `src/MacExplorer/Services/GhosttyThemes.cs` | DiscoverLocalThemes, GhosttyThemeSource, Id, Name, DefaultSearchDirectories, ... |
| `src/MacExplorer/Services/RexControlResources.cs` | Add, RexControlResources, theme, resources |
| `src/MacExplorer/Services/SearchService.cs` | SearchAsync, cancellationToken, searchPath, query |
| `src/MacExplorer/Services/WindowRegistryService.cs` | region, MoveAndResize, window |
| `src/MacExplorer/ViewModels/SidebarViewModel.cs` | SidebarItem, IsSelected, Icon, Group, Name, ... |
| `src/MacExplorer/Views/FolderPaneView.axaml.cs` | action, MenuItem, iconKey, availability, CreateContextMenu, ... |
| `src/MacExplorer/Views/MainWindow.xaml.cs` | CreateNativeMenus, ActionMenu, label, RebuildWindowListMenu, label, ... |

## Entry Points

- `src/MacExplorer/Views/MainWindow.xaml.cs::MainWindow.CreateNativeMenus`

## Connected Communities

- **MacExplorer/Services · ArrangeTwoWindows** (12 cross-edges)
- **MacExplorer/Services +7 dirs** (7 cross-edges)
- **MacExplorer.Tests/Services +4 dirs** (3 cross-edges)
- **MacExplorer/Views +3 dirs** (3 cross-edges)
- **MacExplorer.Tests/Services +1 dirs · WindowRegistryService** (3 cross-edges)
- **MacExplorer/Services +1 dirs · MacWindowFrameHelperComputesBot…** (2 cross-edges)
- **MacExplorer/Services +3 dirs · Parse** (2 cross-edges)
- **MacExplorer/Services · FindMenuItemByTitle** (2 cross-edges)
- **MacExplorer · MainWindow** (2 cross-edges)
- **MacExplorer/Services · Map** (1 cross-edges)
- **MacExplorer · FullPath** (1 cross-edges)
- **MacExplorer/Views · RunGuardedAsync** (1 cross-edges)
- **MacExplorer/Services · TryGetNSWindow** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-49")
explore(operation:"context", task:"understand MacExplorer/Services +4 dirs · Add", format:"gcx")
relations(operation:"usages", target:{symbol:"src/MacExplorer/Views/MainWindow.xaml.cs::MainWindow.CreateNativeMenus"}, format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
