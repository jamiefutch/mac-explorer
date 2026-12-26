# Issue 44: Alignment of buttons and form controls — Implementation Report

The Fluent theme places button labels at the top left. Only the toolbar corrected that, so every other button looked off-centre.

## Changes

All rules are in `Styles/ExplorerControls.axaml`:

- Button content is centred in both directions.
- Text in single-line text boxes, number boxes, combo boxes and check boxes is centred vertically. Multi-line text, such as the file preview, still starts at the top.
- Dialog buttons are at least 88 wide, so **OK** matches the others.
- The buttons in the archive window all have the same width.

The Extract dialog now has its buttons at the bottom right, like the other dialogs.

## Audit

| Place | Controls | Result |
|---|---|---|
| Toolbar, tabs, search box | icon and text buttons, view combo box, search field | already centred; now also covered by the shared rule |
| Pane | address field, filter field, clear-filter button | clear-filter button was off-centre; fixed |
| Status area | **Clear All**, dismiss button | off-centre; fixed |
| Theme menu | filter field, **Edit Themes…**, **Reload Themes** | off-centre; fixed |
| Properties, message, rename, delete, stop, conflict | all buttons, name field, check box | off-centre; fixed |
| Batch rename | four fields, check box, number box, buttons | fields and buttons off-centre; fixed |
| Archive, extract, create | all buttons, fields, format combo box | off-centre, uneven widths; fixed |
| Disk usage, go to folder | all buttons, field | off-centre; fixed |

There are no radio buttons.

## Verification

- `ControlAlignmentTests` measures every button in twelve dialogs and the main window. It fails on the old styles.
- Rendered images of ten dialogs and the main window were checked in light and dark mode. They came from a headless renderer, not from the running app. The theme menu, the stop dialog and the go-to-folder dialog were not among them.
