# Issue 72: Rename files directly in the list — Implementation Report

- F2, **Rename…** and a slow second click on the name open a text box on the name in Details, List and Icons. The name without its extension is selected.
- Enter saves, Escape cancels, and clicking elsewhere saves. Tab saves and continues with the next item, Shift+Tab with the previous one.
- An error, such as an existing name, is shown below the box and keeps it open.
- The renamed item stays selected and visible. Undo and name checks are the same as before.
- One text box lies over the list instead of one in every row, so a refresh or a rebuilt row does not end editing. If the item disappears, editing ends.
- The second click counts only on the text of the name, when the pane already had focus, and not within half a second after the window was activated.
- New folder and New file still use their dialog. Several items still use the batch rename dialog.

`InlineRenameTests` covers the keys, clicking elsewhere, a duplicate name, a refresh, Tab, the slow click and the double click. It was not tried with VoiceOver.
