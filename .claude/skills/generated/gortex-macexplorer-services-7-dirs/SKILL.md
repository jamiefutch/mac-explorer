---
name: gortex-macexplorer-services-7-dirs
description: "Work in the MacExplorer/Services +7 dirs area — 282 symbols across 25 files (81% cohesion)"
---

# MacExplorer/Services +7 dirs

282 symbols | 25 files | 81% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/ExplorerFixture.cs`
- `src/MacExplorer.Tests/Services/BreadcrumbTests.cs`
- `src/MacExplorer.Tests/Services/ExplorerShortcutsTests.cs`
- `src/MacExplorer.Tests/Services/WindowRegistryServiceTests.cs`
- `src/MacExplorer.Tests/ViewModels/FileBrowserViewModelTests.cs`
- `src/MacExplorer.Tests/ViewModels/MainWindowViewModelTests.cs`
- `src/MacExplorer.Tests/Views/FolderPaneViewTests.cs`
- `src/MacExplorer.Tests/Views/MainWindowTests.cs`
- `src/MacExplorer/Input/ExplorerShortcuts.cs`
- `src/MacExplorer/Services/ExplorerColumnCatalog.cs`
- `src/MacExplorer/Services/ExplorerLocations.cs`
- `src/MacExplorer/Services/IDualPaneService.cs`
- `src/MacExplorer/Services/IShellOpenService.cs`
- `src/MacExplorer/Services/NavigationHistoryService.cs`
- `src/MacExplorer/Services/ShellOpenService.cs`
- `src/MacExplorer/Services/ThemeService.cs`
- `src/MacExplorer/Services/UndoRedoService.cs`
- `src/MacExplorer/ViewModels/ExplorerTabViewModel.cs`
- `src/MacExplorer/ViewModels/FileBrowserViewModel.cs`
- `src/MacExplorer/ViewModels/FilePropertiesViewModel.cs`
- `src/MacExplorer/ViewModels/MainWindowViewModel.cs`
- `src/MacExplorer/ViewModels/SidebarViewModel.cs`
- `src/MacExplorer/ViewModels/ViewModelBase.cs`
- `src/MacExplorer/Views/FolderPaneView.axaml.cs`
- `src/MacExplorer/Views/MainWindow.xaml.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/ExplorerFixture.cs` | Folder, File, Listings, ExplorerFixture, Search, ... |
| `src/MacExplorer.Tests/Services/BreadcrumbTests.cs` | BrowserNavigationBuildsBreadcrumbTargetsAndBreadcrumbCommandNavigates, AvaloniaFact, BreadcrumbTests |
| `src/MacExplorer.Tests/Services/ExplorerShortcutsTests.cs` | DispatcherHonorsCanExecuteAndAwaitsAsyncCommand |
| `src/MacExplorer.Tests/Services/WindowRegistryServiceTests.cs` | RegistryRaisesChangedWhenRegisteredWindowHasBusyTabChanges |
| `src/MacExplorer.Tests/ViewModels/FileBrowserViewModelTests.cs` | NavigationPassesCancellationTokenToDirectoryListing, TrashOperationRecordsVisibleCompletionActivity, CompletedOperationCanBeDismissedIndividually, AvaloniaTheory, RefreshRetainsSelectionByPathButNavigationClearsIt, ... |
| `src/MacExplorer.Tests/ViewModels/MainWindowViewModelTests.cs` | DetachAllTabsAndAdoptTabsTransfersOwnershipWithoutDisposing, ShellFailureIsReportedWithoutChangingFolder, ConfiguredLocationsDriveSidebarPaneDefaultsAndInitialHomeNavigation, PermanentDeleteRequiresConfirmation, NewWindowStartsAtTheActiveFolder, ... |
| `src/MacExplorer.Tests/Views/FolderPaneViewTests.cs` | mode, ShiftArrowDownAndUpExtendsAndShrinksSelectionRange, IconViewShowsImageThumbnailsAndFileIconsForOtherItems, JumpToLetterSelectsNextMatchingItemAndCycles, name, ... |
| `src/MacExplorer.Tests/Views/MainWindowTests.cs` | SelectAllUsesFocusedPaneButDoesNotHijackTextEditorSelection, AltArrowsInTextEditorDoNotNavigate, ToggleHiddenFilesToolbarButtonTogglesSetting, addressEditor, width, ... |
| `src/MacExplorer/Input/ExplorerShortcuts.cs` | ExecuteAsync, parameter, command |
| `src/MacExplorer/Services/ExplorerColumnCatalog.cs` | columns, Normalize |
| `src/MacExplorer/Services/ExplorerLocations.cs` | columns, SetVisibleColumns |
| `src/MacExplorer/Services/IDualPaneService.cs` | pane, SetActivePane, SwapPanes, IsSyncEnabled, LeftPath, ... |
| `src/MacExplorer/Services/IShellOpenService.cs` | OpenAsync, IShellOpenService, path |
| `src/MacExplorer/Services/NavigationHistoryService.cs` | Clear |
| `src/MacExplorer/Services/ShellOpenService.cs` | OpenAsync, path, ShellOpenService |
| `src/MacExplorer/Services/ThemeService.cs` | Defaults |
| `src/MacExplorer/Services/UndoRedoService.cs` | ClearHistoryAsync |
| `src/MacExplorer/ViewModels/ExplorerTabViewModel.cs` | RightBrowser, ActiveBrowser, IsActive, IsLeftActive, LeftBrowser, ... |
| `src/MacExplorer/ViewModels/FileBrowserViewModel.cs` | NavigateToAsync, path, SetSelectedItems, paths, items, ... |
| `src/MacExplorer/ViewModels/FilePropertiesViewModel.cs` | Close |
| `src/MacExplorer/ViewModels/MainWindowViewModel.cs` | UpdateCommands, RenameAsync, action, e, item, ... |
| `src/MacExplorer/ViewModels/SidebarViewModel.cs` | _items, _locations, SidebarViewModel |
| `src/MacExplorer/ViewModels/ViewModelBase.cs` | ViewModelBase |
| `src/MacExplorer/Views/FolderPaneView.axaml.cs` | UpdatePresentation |
| `src/MacExplorer/Views/MainWindow.xaml.cs` | path, CaptureForDiagnosticsAsync, ViewModel, MoveActiveTabToNewWindow |

## Entry Points

- `src/MacExplorer.Tests/Views/MainWindowTests.cs::MainWindowTests.SelectAllUsesFocusedPaneButDoesNotHijackTextEditorSelection`
- `src/MacExplorer.Tests/ViewModels/FileBrowserViewModelTests.cs::FileBrowserViewModelTests.FailedBackKeepsCurrentFilesSelectionAndHistoryUntilSuccessfulRetry`
- `src/MacExplorer.Tests/Views/MainWindowTests.cs::MainWindowTests.CopyCutAndPasteShortcutsAndMenusWorkWhenFocusIsOnSidebarOrToolbar`
- `src/MacExplorer.Tests/ViewModels/FileBrowserViewModelTests.cs::FileBrowserViewModelTests.AvailabilityTracksZeroSingleMultipleAndReplacedSelection`
- `src/MacExplorer.Tests/ViewModels/FileBrowserViewModelTests.cs::FileBrowserViewModelTests.QueryChangesDuringDelayedRefreshResumeOnlyCurrentQuery`

## Connected Communities

- **MacExplorer/Services +4 dirs · Add** (15 cross-edges)
- **MacExplorer/Services +3 dirs · Parse** (15 cross-edges)
- **MacExplorer · FullPath** (12 cross-edges)
- **MacExplorer/ViewModels +2 dirs** (3 cross-edges)
- **MacExplorer.Tests/Services +6 dirs** (3 cross-edges)
- **MacExplorer/Views +3 dirs** (2 cross-edges)
- **MacExplorer/Views +6 dirs** (2 cross-edges)
- **MacExplorer.Tests/Services +1 dirs · WindowRegistryService** (1 cross-edges)
- **MacExplorer/Services +4 dirs · ExplorerLocations** (1 cross-edges)
- **MacExplorer/Services · UndoRedoService** (1 cross-edges)
- **MacExplorer/Services +3 dirs · PasteAsync** (1 cross-edges)
- **MacExplorer/ViewModels · UpdateTitle** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-3")
explore(operation:"context", task:"understand MacExplorer/Services +7 dirs", format:"gcx")
relations(operation:"usages", target:{symbol:"src/MacExplorer.Tests/Views/MainWindowTests.cs::MainWindowTests.SelectAllUsesFocusedPaneButDoesNotHijackTextEditorSelection"}, format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
