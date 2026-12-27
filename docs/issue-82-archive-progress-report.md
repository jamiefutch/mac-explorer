# Issue 82: Show real progress while creating and extracting archives — Implementation Report

- 7-Zip is started with `-bsp1`, so it prints percentages. The runner now reads characters instead of lines and understands the backspaces that 7-Zip uses to overwrite them.
- The progress window shows the percentage and the current file name. For `.tar.gz` and `.tgz`, unpacking fills the first half and extracting the second.
- Extract, Add and Delete in the archive window use the same progress window and can be cancelled. The buttons are disabled meanwhile. Closing the archive window cancels the work.

**Cancelling**
- 7-Zip is interrupted first, which makes it remove its unfinished archive, and stopped by force only after three seconds. Anything it leaves next to the archive is then deleted.
- A cancelled change leaves the original archive as it was.
- A cancelled extraction removes the file that was being written. Files that were already complete stay.
- Cancelling Create Archive no longer shows an error.
- If 7-Zip was already done when Cancel was clicked, the app reports the work as finished, because it is.

**Limits:** when you extract with Keep Both, the unfinished file can remain, because 7-Zip chooses its name. The same goes for an existing file that 7-Zip was overwriting in place.

Tests use recorded 7-Zip output and also cancel the real 7-Zip where it is installed. **Not checked by hand:** the progress bar with a 1 GB archive in the app. In a terminal, extracting 570 MB took so little time that 7-Zip printed only 0%.
