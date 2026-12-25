# Issue 53: Folder Metadata on Copy — Implementation Report

## Problem

A copied folder got default permissions and the current date, and lost its extended attributes. A `700` folder became readable by other accounts on the Mac.

## What a copied folder keeps

- Permissions, creation and modified dates, extended attributes and Finder tags, at every level. The setuid and setgid bits are dropped, as before.
- **Not its access list.** As before, a copied folder has only the entries that its target folder passes down. A copy of a "deny delete" folder is therefore an ordinary folder.
- Not its lock flag, nor a hidden flag set with `chflags`, also as before. A folder that is hidden through its Finder information, such as `~/Library`, now gives a hidden copy, because that information is an extended attribute.

Moves to another drive use the same code. A copy that merges into an existing folder leaves that folder's own metadata alone.

## How it works

- `FolderMetadata` creates folders with mode `700`. `FileSystemService` applies the metadata to each new folder as soon as its contents are complete. Read-only folders can therefore be copied, and a new folder has mode `700` until then.
- Errors that mean "the target does not support or allow this" are logged and the copy succeeds. Any other error, such as a full or removed drive, fails the operation, and a move does not delete its source. The folders already created are set back to mode `700`, so the partial copy can be deleted.
- The files of a folder are copied before its subfolders. exFAT keeps the attributes of `sub` in a file named `._sub`, which would otherwise already exist when the source's own `._sub` is copied.
- A finished subfolder that is moved or removed during the copy, in the source or in the copy, does not fail it.

## Read-only folders

A copy of a read-only (`555`) folder is read-only too.

- **Replacing a read-only folder is refused until it is unlocked**, also when it is an earlier copy of the same folder. The existing folder stays as it was and the hidden `.macexplorer-` copy is removed.
- macOS 15 does not allow a read-only folder to be renamed, even in place; macOS 27 does. Replace therefore makes its own finished copy writable while it is moved into place, and then restores the mode.
- Undo and redo of a copy work. `FolderProtection` remembers the device, file number and mode of the copy, and makes it writable for the move only if all three still match. The mode is restored afterwards. If the user changed the mode or put another folder there, macOS decides.
- Move, Rename, Move to Trash and Delete started by the user never lift protection.

## Verification

- Automated tests cover the behaviour above, except the hidden flag. Trash is a stand-in folder in these tests.
- Checked on temporary APFS and exFAT disk images, copying and moving. Both kept dates, attributes and tags. exFAT has no Unix permissions.
- Copying 3,060 empty folders took about 1.4 s, against about 0.3 s before the change.

## Known limits

- If the target folder passes down an entry that denies `writeattr`, the copy keeps the current date. This is only logged.
- If the target folder passes down an entry that denies `delete`, a failed Replace leaves its hidden copy behind, as before.
- Metadata that a target ignores without reporting an error is not noticed.
- Moving a read-only or "deny delete" folder to another drive makes a complete copy, then reports an error because the original cannot be fully deleted. Writable subfolders of the original may already be empty by then; their contents are in the copy. With Replace, that copy keeps its hidden name. The delete step is unchanged by this work.
- Locked files keep their lock when copied, as before, so undoing the copy of a single locked file fails.
- If the top folder of a copy is renamed while the copy or move runs, the rest can end up in a new folder at the old path, as before.
- Not tested: a real network share, a drive pulled out during a move, and the real Trash.
