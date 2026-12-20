---
name: gortex-macexplorer-views-3-dirs
description: "Work in the MacExplorer/Views +3 dirs area — 139 symbols across 5 files (80% cohesion)"
---

# MacExplorer/Views +3 dirs

139 symbols | 5 files | 80% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/Models/FileSystemObjectTests.cs`
- `src/MacExplorer/Models/FileSystemObject.cs`
- `src/MacExplorer/ViewModels/FileBrowserViewModel.cs`
- `src/MacExplorer/Views/FolderPaneView.axaml.cs`
- `src/MacExplorer/Views/MainWindow.xaml.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/Models/FileSystemObjectTests.cs` | FileSystemObjectTests, IsCut_PropertyChanged_Notifies |
| `src/MacExplorer/Models/FileSystemObject.cs` | HasImagePreview, IsExpanded, _type, _isSystem, _isExpanded, ... |
| `src/MacExplorer/ViewModels/FileBrowserViewModel.cs` | _listing |
| `src/MacExplorer/Views/FolderPaneView.axaml.cs` | _icons, _targetIndex, _activeIndicator, BrowserPropertyChanged, OnDetachedFromVisualTree, ... |
| `src/MacExplorer/Views/MainWindow.xaml.cs` | FocusedPane, ActivePane |

## Entry Points

- `src/MacExplorer/Views/FolderPaneView.axaml.cs::FolderPaneView.OnPaneKeyDown`

## Connected Communities

- **MacExplorer/Services +4 dirs · Add** (7 cross-edges)
- **MacExplorer/Services +7 dirs** (6 cross-edges)
- **MacExplorer/Services +3 dirs · Parse** (3 cross-edges)
- **MacExplorer.Tests/Services +1 dirs · WindowRegistryService** (2 cross-edges)
- **MacExplorer/Views +6 dirs** (2 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-47")
explore(operation:"context", task:"understand MacExplorer/Views +3 dirs", format:"gcx")
relations(operation:"usages", target:{symbol:"src/MacExplorer/Views/FolderPaneView.axaml.cs::FolderPaneView.OnPaneKeyDown"}, format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
