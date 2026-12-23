# Issue 17 implementation report

Folder drop targets now show an accent highlight in details, list, and icon views. The pane border highlights when dropping into the current folder. Invalid drops, including a folder onto itself or its descendants, do not show a valid target.

Transfers announce both source parent directories and the destination, refreshing affected panes after moves and copies. The operation status reports the result and any failures.

Verification: the focused folder pane tests and the folder move refresh regression test passed (14 tests). Native macOS drag interaction was not manually exercised.
