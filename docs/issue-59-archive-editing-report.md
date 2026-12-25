# Issue 59: Editing archives that cannot be changed — Implementation Report

7-Zip can write `.7z` and `.zip`, but not `.rar`, and it cannot change a `.tar` or `.tar.gz` in place.

- `Services/ArchiveFormats.cs` holds the supported and the editable extensions.
- In the archive window, **Add files…**, **Add folder…** and **Delete** are disabled for formats that cannot be changed. A tooltip says why.
- `ArchiveService` refuses to add to or delete from those formats too.
- **Update…** did the same as **Add files…**, so the button and the unused `UpdateAsync` are removed. Adding a file that is already in the archive still replaces it.

Tests cover every supported extension, in the service and in a headless archive window. The running app was not checked.
