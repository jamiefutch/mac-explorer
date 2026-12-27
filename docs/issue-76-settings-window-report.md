# Issue 76: Add a settings window — Implementation Report

- **Settings…** (⌘,) in the application menu opens one window with the groups General, Files, Sidebar and View. Every setting in the issue can be changed there, and changes apply at once.
- The window and the menus change the same settings object, which tells every open window. Hidden files, live refresh, Git status, folder sizes, status messages and restoring tabs now change in all windows, also from a menu. Before, a second window kept its old state.
- Two panes and the preview still belong to one window when changed from the toolbar or a menu. The settings window changes them in all windows.
- Folders can be typed or chosen. A missing or relative folder is reported below its field and not used. An empty field returns to the default.
- Each group has Restore Defaults. The default sort order has no field of its own, but Restore Defaults for View resets it; **View → Use as Default** sets it.

**Saving:** changes are collected for 0.3 seconds and written once in the background, still with a temporary file and a full flush. Closing a window or quitting writes at once. If the app is killed within those 0.3 seconds, the last change is lost. A theme is still saved immediately, because a failure must bring back the previous theme.

Existing `config.json` files load as before.

Tests cover several windows, saving, folder checks, keyboard use and the names of the controls. **Not checked by hand:** VoiceOver, the native folder picker, and the menu item in the packaged app.
