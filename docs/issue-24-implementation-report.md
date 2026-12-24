# Issue 24 implementation report

`Cmd+0` (`Ctrl+0` on Windows) moves focus to Quick access from anywhere in the window, including the address and search editors. It lands on the highlighted item, which is normally the current folder's, or on the first item when nothing is highlighted, so there is always a highlighted row to move from. Landing never navigates; `Up`/`Down` choose an item and `Enter` opens it in the active pane. Pressing the shortcut again keeps focus in the list. The existing toggle shortcut lands the same way and still returns focus to the folder pane.

The action is also in the View menu, and the Quick access heading's tooltip shows the shortcut.

Headless window tests check landing with and without a matching folder, a row outside the viewport, repeated presses, both text editors, opening in the right pane, the toggle, and the View menu entry. The native macOS menu and `⌘0` were not interactively tested.
