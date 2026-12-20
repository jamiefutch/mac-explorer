---
name: gortex-macexplorer-mainwindow
description: "Work in the MacExplorer · MainWindow area — 77 symbols across 3 files (63% cohesion)"
---

# MacExplorer · MainWindow

77 symbols | 3 files | 63% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer/Services/WindowRegistryService.cs`
- `src/MacExplorer/ViewModels/FileBrowserViewModel.cs`
- `src/MacExplorer/Views/MainWindow.xaml.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer/Services/WindowRegistryService.cs` | target, GetOtherWindows, _windows, Windows |
| `src/MacExplorer/ViewModels/FileBrowserViewModel.cs` | RefreshClipboardAvailabilityAsync |
| `src/MacExplorer/Views/MainWindow.xaml.cs` | sender, e, OnViewModelChanged, MainWindow, ConfigureViewModel, ... |

## Connected Communities

- **MacExplorer/Services +7 dirs** (5 cross-edges)
- **MacExplorer/Services +4 dirs · Add** (3 cross-edges)
- **MacExplorer/Services +3 dirs · Parse** (3 cross-edges)
- **MacExplorer/Services · FindMenuItemByTitle** (2 cross-edges)
- **MacExplorer/Views +6 dirs** (2 cross-edges)
- **MacExplorer.Tests/Services +1 dirs · WindowRegistryService** (1 cross-edges)
- **MacExplorer/Views · BuildThemeMenu** (1 cross-edges)
- **MacExplorer/Views · RunGuardedAsync** (1 cross-edges)
- **MacExplorer.Tests/Services +6 dirs** (1 cross-edges)
- **MacExplorer/Views +3 dirs** (1 cross-edges)
- **MacExplorer/Services +3 dirs · PasteAsync** (1 cross-edges)
- **MacExplorer/Services · TrySetApplicationIcon** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-53")
explore(operation:"context", task:"understand MacExplorer · MainWindow", format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
