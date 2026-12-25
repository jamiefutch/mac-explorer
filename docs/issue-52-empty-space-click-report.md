# Issue 52 implementation report

Left-clicking or right-clicking an empty part of a folder now clears the selection in Details, List and Icons. Cmd-click and Shift-click with the left button leave it alone (Ctrl-click instead of Cmd-click on other platforms). A right-click on empty space always clears the selection, whatever keys are held, so its menu can never act on items that were selected earlier.

Empty space means the visible file view only, without rows, items, scroll bars and the Details column header strip, including the part of the strip to the right of the last column. Clicks in the address bar or the filter box do not count.

With nothing selected, the context menu shows only Open in Terminal, Disk Usage, Paste, New folder and New file. All other actions, and the separator that would be left over, are hidden rather than disabled. The menu opened with Shift+F10 follows the same rule: it is the item menu when something is selected and the folder menu when nothing is.

The change is in `Views/FolderPaneView.axaml.cs`. `Views/EmptySpaceClickTests.cs` covers left and right clicks, modifier clicks and scroll bars in all three views, the column headers in Details, and the Shift+F10 and empty-space menus in both panes of the main window.

Right-clicking a scroll bar or a column header keeps the selection and still opens the item menu for it, as before.

The tests are headless. The behaviour was not checked in a running macOS window.
