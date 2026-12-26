# Issue 66: Drag files to Finder and other apps — Implementation Report

- A drag now carries one file entry per item, next to the private format and the paths as text. Dragging between panes, tabs and folders still uses the private format, so it stays a move where it was one.
- The files are looked up when the drag starts. If the button is released before they are found, no drag starts. An item that cannot be found is left out of the file entries.
- After a drag that ends in a move, the folder is refreshed half a second later, because the other app may still be moving the files.

`FolderPaneViewTests` checks the content of the drag. **Not checked by hand:** Finder, Mail and Terminal, as the issue asks. This is on the list of manual checks for the release (#89).
