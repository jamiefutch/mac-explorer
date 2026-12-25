# Issue 58: Contents of .tar.gz and .tgz — Implementation Report

7-Zip unpacks only the outer layer of a `.tar.gz` in one run, so the app showed and extracted a single `.tar`.

- `ArchiveService` now unpacks the `.tar` to a private temporary folder first, then lists or extracts that `.tar` like any other archive. The folder is deleted afterwards, also after an error or a cancel. `ArchiveProcessRunner` waits up to five seconds for a cancelled process to end, so that it cannot write there after the deletion.
- The suggested folder drops the whole extension: `sample.tar.gz` gives `sample`.
- The archive window no longer lists the archive itself as one of its entries. This applied to every format.
- Extracting selected entries takes their names literally. Before, a name with `*` or `?` also matched other entries.

`CompressedTarTests` runs the real 7-Zip on both extensions, on a name with several dots, on selected entries, on a cancel before and after the first step, and on a damaged file. These tests are skipped where 7-Zip is not installed.

## Known limits

- Opening and extracting each unpack the archive once, so a large archive takes longer and needs temporary space on the startup disk for its uncompressed size.
- macOS `tar` stores extended attributes as `._name` entries. They are listed and extracted as ordinary hidden files, as they already were for `.tar`.
- The running app was not checked.
