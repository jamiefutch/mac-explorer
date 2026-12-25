# Issue 96: Copying tagged files on exFAT — Implementation Report

exFAT cannot store extended attributes such as Finder tags. macOS keeps them in a second file, `._name`, and creates it by itself when `name` is copied. The copy then reached the original `._name` and stopped with "already exists".

Copying a folder now skips `._name` when all of these are true:

- the source drive does not store attributes itself (asked with `getattrlist`);
- `name` exists beside it;
- the file starts with the signature macOS gives these files.

Every other `._` file is copied as before. Moves between drives use the same code.

## Verification

`ExFatCopyTests` mounts two small exFAT disk images, without showing them in Finder. It covers copies on one drive, between two drives, to the internal disk and back, and a move to another drive, and checks the contents and attributes of every file. These tests fail on the old code. A real USB drive was not used.

## Known limits

- If a `._name` file on such a drive is damaged or was made by hand, macOS refuses to copy `name`. The copy stops with an error, as before, and a move keeps the original.
- Archives made on a Mac can leave ordinary `._name` files on the internal disk. Copying such a folder to an exFAT drive still stops if `name` has attributes of its own.
