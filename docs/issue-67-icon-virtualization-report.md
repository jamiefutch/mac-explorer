# Issue 67: Icons view creates only visible items — Implementation Report

- `VirtualizingIconPanel` replaces the plain `WrapPanel`. It creates controls for the visible rows and one row above and below, and reuses them while scrolling. All cells have the same size, taken from the first item.
- A window of 900 × 600 now has fewer than 60 item controls for 10,000 items. Before, it had 10,000.
- Arrow keys, Home, End, type-ahead, Shift-selection and Select All reach items without a control.
- The selected item stays visible after a resize, a sort and a change of view. The last two now also apply to Details and List.
- The focused item keeps its control when it scrolls away, so that keyboard focus is not lost.

`IconViewTests` covers the number of controls, keyboard selection, resizing, changing the view, and adding and removing items. Opening time was not measured.
