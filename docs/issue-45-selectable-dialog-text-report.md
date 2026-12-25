# Issue 45: Select and copy text in dialogs — Implementation Report

- All text in the Properties dialog can be selected with the mouse: part of one value, or across several rows. `⌘C` copies the selection and `⌘A` selects everything.
- Copied rows are separated by line breaks, and a label and its value by a tab, so they paste into a spreadsheet as two columns.
- Message dialogs behave the same.
- Layout, **Enter**, **Escape** and tabbing are unchanged; the texts are not tab stops.

`TextSelectionGroup` joins several `SelectableTextBlock`s into one selection, because Avalonia's control only selects within itself.

`SelectableDialogTests` covers these cases with simulated mouse and keyboard input. The running app was not checked.
