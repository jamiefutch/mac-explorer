---
name: gortex-macexplorer-tests-services-4-dirs
description: "Work in the MacExplorer.Tests/Services +4 dirs area — 90 symbols across 7 files (83% cohesion)"
---

# MacExplorer.Tests/Services +4 dirs

90 symbols | 7 files | 83% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/Services/ClipboardServiceTests.cs`
- `src/MacExplorer.Tests/Services/ExplorerShortcutsTests.cs`
- `src/MacExplorer.Tests/Views/ExplorerDialogServiceTests.cs`
- `src/MacExplorer.Tests/Views/ExplorerIconResourcesTests.cs`
- `src/MacExplorer/Input/ExplorerShortcuts.cs`
- `src/MacExplorer/ViewModels/MainWindowViewModel.cs`
- `src/MacExplorer/Views/MainWindow.xaml.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/Services/ClipboardServiceTests.cs` | InlineData, Theory |
| `src/MacExplorer.Tests/Services/ExplorerShortcutsTests.cs` | ExtraOrWrongModifiersDoNotInvokeFileActions, modifiers, macHint, action, WindowMenuActionsAreGlobalAndHaveFinderHintsOnMac, ... |
| `src/MacExplorer.Tests/Views/ExplorerDialogServiceTests.cs` | NameValidationRejectsEmptyAndPathSegments, name |
| `src/MacExplorer.Tests/Views/ExplorerIconResourcesTests.cs` | ConverterResolvesSidebarIcons, label |
| `src/MacExplorer/Input/ExplorerShortcuts.cs` | SelectAll, Forward, NewFolder, PrimaryModifiers, NewWindow, ... |
| `src/MacExplorer/ViewModels/MainWindowViewModel.cs` | ActivateAdjacentTab, offset |
| `src/MacExplorer/Views/MainWindow.xaml.cs` | e, FocusAddressBox, action, FocusSearchBox, ExecuteActionAsync, ... |

## Entry Points

- `src/MacExplorer.Tests/Services/ExplorerShortcutsTests.cs::ExplorerShortcutsTests.PlatformNavigationAndToggleHiddenShortcutsResolve`

## Connected Communities

- **MacExplorer/Services +7 dirs** (7 cross-edges)
- **MacExplorer · MainWindow** (2 cross-edges)
- **MacExplorer/Views · RunGuardedAsync** (1 cross-edges)
- **MacExplorer/Services · ArrangeTwoWindows** (1 cross-edges)
- **MacExplorer.Tests/Services +1 dirs · WindowRegistryService** (1 cross-edges)
- **MacExplorer/Views +3 dirs** (1 cross-edges)
- **MacExplorer/Dialogs +3 dirs** (1 cross-edges)
- **MacExplorer.Tests/Views +1 dirs** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-10")
explore(operation:"context", task:"understand MacExplorer.Tests/Services +4 dirs", format:"gcx")
relations(operation:"usages", target:{symbol:"src/MacExplorer.Tests/Services/ExplorerShortcutsTests.cs::ExplorerShortcutsTests.PlatformNavigationAndToggleHiddenShortcutsResolve"}, format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
