# Issue 54: Warn before closing during a file operation

## Behaviour

Closing a window, closing a tab or quitting asks first when a file operation is running:

> **Files are still being copied.**
> If you close this window now, the copy will stop and may be incomplete.
> `Keep Open` (default) `Stop and Close`

Moves, deletes, undo, redo, renames, new files and folders, and archive work say "A file operation is still running." The wording is decided when the operation starts, so a later clipboard change does not affect it. When quitting, the copy wording is used only if every window's work is copying. Searching and loading a folder never ask.

## What counts as running

`FileBrowserViewModel.HasRunningOperation` covers the whole operation: changing the files, listing the pane's folder again and announcing the change to the other tabs. It ends before any error message is shown, so nothing waits for a message to be dismissed. `HasBusyTab` still includes searching and loading.

A search that restarts after an operation is not part of it. It runs on its own, does not ask and does not delay stopping, and closing cancels it. The result of the operation stays in the status bar when that search finishes, except after undo and redo, where the search result replaces it as before. With Live Refresh on, which is the default, the folder is refreshed once more shortly afterwards, and that search's result then replaces it, also as before. Any other search reports its result or error as before.

Work started in the archive window (extract, add, update, delete) and archives created or extracted from the main window also count. Installing 7-Zip does not.

## Stopping

- "Stop" uses the existing cancel and waits until the operation is over. Archive work is cancelled and the archive window is then closed, unless the work failed: then the archive window stays open with its error. If the archive window was already closed, the failure is not shown and closing goes on; if another archive window is open at that moment, the window stays open without a message, and closing again works. If two jobs run in one archive window, a cancelled one can replace the other's error text.
- Undo, redo, rename, and new file or folder cannot be cancelled, so "Stop" waits for them.
- Stopping starts with the click on "Stop and Close" or "Stop and Quit". If a stopped operation then fails with an error message, the window or tab stays open. When quitting, every window stays open. Close or quit again afterwards.
- Errors from anything else, before or after the click, do not keep a window open.
- Items that fail while dragging or copying to the other pane are reported only in the status bar, and do not keep a window open.
- The rename and new item dialogs still refuse to be closed on their own while working, but no longer block their window. Closing the window asks instead.

## Tabs and windows

- `MainWindow` handles `Closing`, which covers Cmd+W, the close button and the menu.
- A window shows one question at a time. Other tabs can be closed while one is stopping, and the stopping tab is not asked about twice. If something new is started in it before it closes, that is asked about separately.
- A stopped tab is removed only after its change has been announced. The list of panes to refresh is now fixed before refreshing starts, because removing a tab part-way through ended the loop early. A tab that has closed meanwhile is skipped.
- The session is saved in `Closed`, so a refused close saves nothing and an accepted close saves once.

## Quitting

`QuitConfirmation` handles `ShutdownRequested`. It asks once for all windows, cancels their operations together and closes nothing until all of them are over. A quit requested while a window or tab is already asking or stopping is remembered: that window comes forward, and the quit continues when it has finished, asking about anything still running. "Keep Open" drops it. If the last window closes in the meantime, the app quits.

## Related fixes

- The progress dialog cancelled its work when its owner was asked to close, before the user could answer. It now cancels only when it has really closed.
- Merge All Windows is unavailable while an archive is being created or extracted, because it closes the other windows. Windows now tell each other when an operation starts or ends, so the menu item is enabled again.

## Limits

- A single large file is finished before closing. Issue 61 covers stopping inside a file.
- Stopping includes listing the pane's folder again, so a folder that is slow to list delays closing.
- Changes are announced to the tabs of the same window only, as before. Other windows rely on Live Refresh.

## Checks

`CloseWarningTests` covers the cases above with the real dialogs in headless windows. The add and update buttons of the archive window use the same tracking as extract and delete, but need a file picker and are not tested. The Avalonia 12.2.2 assemblies were read to confirm the order of `Closing` events and that the Quit menu raises `ShutdownRequested`. The last-window test uses the real desktop lifetime but stops it just before it would end the test process.

The real app was not started. Check the red close button, Cmd+Q and Quit from the Dock by hand.
