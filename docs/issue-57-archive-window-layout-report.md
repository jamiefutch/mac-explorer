# Issue 57: Archive window layout — Implementation Report

- The list, the action buttons and the other controls each have their own grid cell, so none is drawn over another.
- The window opens at 820 × 560, can be resized (at least 560 × 360), and the list scrolls inside it.
- **Close** is at the bottom right, as in the other dialogs. The status text is next to it.
- When 7-Zip is missing, the **Install 7-Zip** button appears beside the status text. Before, the code put the status text in two places at once, which Avalonia does not allow.

`ArchiveWindowTests` opens an archive with 10,000 entries at three window sizes and checks that nothing overlaps or leaves the window, and that only the visible rows are created. It also covers the install button. The running app was not checked.
