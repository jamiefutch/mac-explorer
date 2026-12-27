# Issue 77: Remember window size, columns and the view of each folder — Implementation Report

**Window layout**
- Size, position, maximized state, sidebar width, pane split, and the width and order of the columns are saved half a second after the last change, and when the window closes.
- A saved position is used only if the title bar can be reached on a connected screen. Otherwise the window opens in the centre, made to fit. Additional windows take the size but not the position.
- A column width set by dragging or by double-clicking the header edge is kept. The Name column fills the rest of the width, as before.

**View of each folder**
- View mode, sort order and visible columns belong to the folder in which they are changed. The last 500 folders are kept.
- **Use as Default** makes the current view the general one; **Reset This Folder** returns to it. Both are in the View menu, and changes show in all open windows.
- The two panes can now have different views. Before, both always used the same one.
- Sorting by Location in search results or in the Trash is not remembered.

**Damaged settings:** one unreadable value in `config.json` no longer resets all the others. The damaged file is copied to `config.json.bak`.

Tests cover saving, loading, unreachable positions, the folder limit and damaged values. **Not checked by hand:** disconnecting a real external display.
