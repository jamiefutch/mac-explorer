# Issue 61: Cancel a large copy straight away and show progress in bytes — Implementation Report

**Copying**
- Cloning is still tried first. Files under 4 MB that cannot be cloned are copied in one step, as before.
- Larger files are copied in blocks of 1 MB to a hidden temporary name in the destination folder and renamed at the end. Permissions, dates, tags and other attributes are copied afterwards.
- Cancel is checked before every item and every block.
- Replacing an existing file no longer deletes it before the new one is ready.

**After cancelling**
- An incomplete file is removed. Files already copied stay, the message says that the folder was copied in part, and Undo moves exactly that part to the Trash.
- A cancelled move to another drive removes the copy, because the source is still complete.
- A cancelled Replace leaves the existing item as it was and keeps nothing of the new one.
- Redo brings the same part back from the Trash. If the Trash was emptied in between, it copies the whole folder.

**Progress:** the total is counted in the background after a quarter of a second, so quick copies are never counted. Until the count is ready, the bar has no percentage. Reports are limited to ten a second.

**Speed:** 5,000 small files on the internal disk took about 0.8 s before and after; 300 small files on an exFAT disk image took about 1.15 s before and after.

Tests cover cancelling inside a file, inside a folder and between items, and moving between two exFAT disk images. **Not checked by hand:** a 5 GB copy between real external drives, and network drives, where one block can take longer to write.
