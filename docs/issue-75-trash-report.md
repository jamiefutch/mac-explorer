# Issue 75: Trash in the sidebar — Implementation Report

- **Trash** is the last built-in sidebar item on macOS. It lists `~/.Trash`, the Trash of iCloud Drive, and the user's Trash on connected drives. Network shares are left out, because a disconnected share can block for minutes.
- `TrashService` saves where each item came from in `trash.json`, next to the settings. The creation date is saved too, so a different item that later gets the same name in the Trash is not taken for the old one. The newest 5,000 entries are kept.
- **Put Back** uses that list, also after a restart. It creates a missing folder again, asks when the name is taken, and can be undone. Items trashed by Finder have no known location; the message points to Reveal in Finder.
- **Delete Immediately…** and **Empty Trash…** ask first, with Cancel as the default. Empty Trash deletes only the items that were counted for the question, and continues when one cannot be deleted.
- Paste, drop, rename, new folder, new file, duplicate and create archive are not available in the Trash.
- Without Full Disk Access, a dialog explains the setting and offers System Settings or Finder.

The tests use temporary folders in place of the real Trash. **Not checked by hand:** the Full Disk Access dialog and its System Settings link, the Trash of an external drive, and the Trash of iCloud Drive.
