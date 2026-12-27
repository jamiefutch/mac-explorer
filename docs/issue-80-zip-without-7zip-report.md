# Issue 80: Open and create ZIP files without installing 7-Zip — Implementation Report

- Without 7-Zip, `.zip` files are listed, extracted, created and changed with `System.IO.Compression`, in the new `ZipArchiveTool`. It works everywhere and can be tested, and `ditto` cannot list or change an archive.
- With 7-Zip installed, nothing changes: it still handles ZIP files.
- Names with accents, permissions, dates, empty folders and symbolic links survive. Extended attributes such as Finder tags are not stored.
- Installing 7-Zip is offered for other formats, and for ZIP files with a password or an unknown compression method.
- Without 7-Zip, Create Archive suggests `.zip`, and the format cannot be changed.

**Safety**
- An entry with `..` in its path is refused before anything is written, also when 7-Zip is used.
- The built-in code also refuses links that lead outside the destination, and does not write through a link that is already there.
- Every file is checked against its checksum and gets its name only when it is complete.
- Changing an archive writes a new file next to it and then replaces the old one, so cancelling leaves the original as it was. This compresses the existing entries again, so changing a very large archive takes a while and needs free space for a second copy.

**Also fixed:** the archive window replaced a loading error with "0 entries".

Tests cover all of this, and exchange archives with `ditto` in both directions. `ditto` shows summer dates one hour off for any ZIP file, also one made by macOS's own `zip`. A 4 GB file was created, added to and extracted once, and macOS's `unzip` accepted the archive; that is not part of the test suite because it takes over a minute.
