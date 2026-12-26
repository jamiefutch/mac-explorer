# Issue 60: Existing files when extracting — Implementation Report

Extracting used to leave existing files in place and report "Extraction complete".

- `ArchiveService.ExtractAsync` lists the archive first and compares its files with the destination. If some exist already, it asks once for all of them: **Replace**, **Skip**, **Keep both** or **Cancel**. If none exist, it does not ask.
- The choices map to the 7-Zip switches `-aoa`, `-aos` and `-aou`. **Keep both** gives the new file a number, such as `a_1.txt`.
- The result is shown in the archive window or the status bar, for example "Extracted 38 files, skipped 2 that already existed".
- The context menu and both extract buttons in the archive window use the same code. The question uses the same dialog as paste.

**Replace overwrites files for good.** Paste moves replaced items to the Trash, but 7-Zip does not. The question says so. A link is replaced itself; the file it points to is not changed.

## Verification

`ArchiveConflictTests` runs every choice with the real 7-Zip on a `.zip` and a `.tar.gz`, and also covers cancelling, selected entries and links. It is skipped where 7-Zip is not installed. `ArchiveWindowTests` covers both buttons and the context menu in headless windows. The running app was not checked.

## Known limits

- A file that appears in the destination after the question is handled by the chosen rule but not counted. If nothing was asked, it is skipped.
- If a folder is in the way of a file, **Replace** fails with an error and the folder is kept.
- **Keep both** with a `.tar` that contains symbolic links which exist already reports an error from 7-Zip for those links. The other files are extracted.
- Cancelling in the middle of **Replace** can leave some files replaced and others not.
