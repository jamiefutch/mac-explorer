# Issue 88: Split the largest source files — Implementation Report

No behaviour change was intended. Code was moved with scripts, one commit per file.

| File | Before | After | Moved to |
|---|---|---|---|
| `FileBrowserViewModel.cs` | 1,029 | about 550 | `FolderWatcher` (new class) and partial files for search, refresh, drives, clipboard and messages |
| `MainWindow.xaml.cs` | 1,277 | about 440 | `MainWindowActions`, `MainWindowMenus`, `ThemePicker`, `QuickAccessList` |
| `MainWindowViewModel.cs` | 1,168 | about 560 | `ArchiveActions`, `DriveActions`, and partial files for tabs and commands |
| `FolderPaneView.axaml.cs` | 1,213 | about 540 | `PaneSelection`, `PaneDragDrop`, `DetailsColumns`, `PaneContextMenu` |
| `ExplorerDialogService.cs` | 1,007 | about 140 | One class per dialog, for example `ArchiveWindow` and `DiskUsageDialog` |

File operations had already moved to `FileOperationQueue` with #62. No source file in the app is longer than 600 lines.

**What stays, and why**
- Search, refresh, clipboard, tabs and commands are partial files, not classes. They set the bindable properties of the view model and share its loading state. A separate class would need most of that passed in.
- Dialogs are still built in C#, not XAML.

**Tests**
- `FolderWatcher` has new tests. The other parts are covered by the tests that already existed, which use them through the window, the pane or the dialog service. They have no separate unit tests of their own, so that point of the issue is only partly met.
- The existing tests found one mistake during the move (a column that changed visibility too early), which was corrected.
