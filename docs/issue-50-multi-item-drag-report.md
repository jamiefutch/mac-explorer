# Issue 50 implementation report

Dragging any item of a multi-selection now drags the whole selection in the Details, List and Icons views.

A plain press on an item that is already part of a multi-selection no longer reduces the selection. The pane remembers the item and decides on release:

- If the pointer moved 8px or more, it is a drag. The selection stays as it was and every selected path is dragged. This includes an Option-drag, which copies.
- If the left button is released within 8px of the press, it is a click. Only that item stays selected, and it becomes the start point for a later Shift-click.

The remembered item is cleared by every new press, by the start of a drag and by a pointer move with no button held, so a press whose release never arrives does not affect later clicks. A release farther away that did not start a drag, for example while the pane is busy, keeps the selection. If the folder refreshes between press and release, the item is matched again by path.

Shift-click, Cmd-click, right-click and double-click are handled as before.

Headless tests in `FolderPaneViewTests` cover all three views: the paths carried by a drag, press and release, a distant release, lost pointer capture, a refresh between press and release, and the other kinds of click. The drag, release, distant release and lost capture tests fail on the previous code. The tests use Avalonia's in-process drag, so a drag in the running macOS app still needs a check by hand.
