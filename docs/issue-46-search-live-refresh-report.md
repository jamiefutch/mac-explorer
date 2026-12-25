# Issue 46: Search runs again after closing Properties — Implementation Report

Closing the Properties dialog does not start a search by itself: the exact steps, run in a headless main window with real files, searched once. The cause was live refresh. Any change to an item directly in the searched folder, by any program, ran the whole search again. In a busy folder, such as the home folder, that happens often, so it was seen when the dialog closed. A slow search could also be restarted before it finished.

- While search results are shown, a change in the folder no longer repeats the search. The list keeps its results and selection.
- When the search is cleared, the folder is read again if it changed in the meantime.
- **Refresh**, and file operations done in the app, still update the results.
- If the searched folder itself disappears, the pane still opens the nearest parent.

`LiveRefreshSearchTests` uses the real file system and watcher. The running app was not checked.

## Behaviour change

Results no longer pick up matching files that other programs add directly in the searched folder. Files added in its subfolders were never picked up. Press `⌘R` to search again.
