# Issue 73: Folder size, several items and permissions in Properties — Implementation Report

- **Size:** files show the exact number of bytes. Folders are counted in the background with a running total, the number of items and the number of folders that could not be read. Closing the dialog stops the counting.
- **Several items:** Properties now works for more than one item and shows their number, total size and common location. An item inside another selected folder is counted once.
- **Permissions, owner, group, link target and Hidden** replace the .NET attribute names. A link shows its own permissions, like `ls -l`. Owner and group are read on macOS only.
- Contents of linked folders are not counted.
- Permissions can only be viewed, as the issue asks.

`PropertiesDialogTests` compares permissions, owner, group and link target with `ls -l`. The dialog code moved to its own file, `ExplorerDialogService.Properties.cs`.
