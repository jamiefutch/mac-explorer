# Issue 62: Run file operations in the background so the pane stays usable — Implementation Report

**Design decisions**
- There is one queue for the whole app, `FileOperationQueue`. Every window shows the same operations.
- One copy or move runs on a drive at a time. Others wait in the order in which they were started. Deleting does not take a place on a drive.
- An operation also waits when it touches the same items or folders as an earlier one.
- Rename, New Folder, New File, Undo and Redo never wait. They are refused with a message when another operation uses the item, because a rename that happens minutes later would be a surprise.
- Undo follows the order in which operations finish.
- Replace/Skip/Keep Both is still a dialog. Only one is open at a time, and the panel shows "Waiting for your answer" meanwhile. If the window that started the operation was closed, another open window asks.
- Eject asks the queue whether the drive is in use.

**The pane**
- Only loading a folder or searching makes a pane busy. File operations no longer do.
- A refresh after a change no longer blocks the pane either. Opening another folder ends the refresh.
- While files keep arriving in the open folder, the list is refreshed about every two seconds, less often when the folder is slow to list.
- Created items are selected at the end only if you are still in the same folder with the same selection.

**Other behaviour that changed**
- The separate progress window for Paste is gone. Progress and Cancel are in the operations panel.
- A paste uses what the clipboard held when you chose Paste. Pasting the same cut items twice moves them once.
- Closing a tab no longer asks. Closing a window asks only if it is the last one, or if an archive is being extracted or created in it.

**Limits**
- Archive work still belongs to its window and is not in the queue.
- Merge All Windows is still unavailable while an operation runs.
- There is no Pause button. The issue shows one in its diagram, but not in its acceptance criteria.

Tests cover the queue rules, browsing and renaming during a copy, cancelling one of two operations, undo, the clipboard, questions from a closed pane, and closing tabs and windows. **Not checked by hand:** long copies between real drives, and two real drives at once.
