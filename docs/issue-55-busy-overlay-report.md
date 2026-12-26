# Issue 55: "Loading folder…" during file operations — Implementation Report

- The overlay now appears only while a folder is loading or a search is running, each with its own text. During a copy, move, Trash, delete, rename, undo or redo the list stays readable; the progress panel already shows the operation.
- It appears after 250 ms, so a folder that loads quickly does not flicker. While you type a search it stays in place instead of blinking on every key.

`BusyOverlayTests` covers a slow load, a slow search, a quick load, paste, moving to Trash, permanent delete and undo. The other operations use the same flag. The running app was not checked.
