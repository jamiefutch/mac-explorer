# Issue 56: Folders first for every sort — Implementation Report

- `FoldersFirstComparer` puts folders first, compares by the chosen column and direction, and orders equal values by name. It replaces `FolderNameComparer`.
- Every Details column uses it, by header click and for the sort saved at the last launch. The List and Icons views share the same order.
- Batch rename numbers items in the order shown, so it uses the same comparer.

`FoldersFirstSortTests` covers all nine columns in both directions and all three views, header clicks, the header arrow and the selection. The running app was not checked.

## Behaviour change

A header click always sorts by that one column. Shift-clicking a second header no longer adds a second sort level; name is always the second level.
