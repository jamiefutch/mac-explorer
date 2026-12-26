# Issue 78: Open folders from Finder, the Dock and the command line — Implementation Report

- The packaged app declares that it can view folders and volumes, with the rank `Alternate`, so Finder stays the default.
- `OpenRequestService` receives folders from macOS and paths from the command line, and handles one request after the other. macOS can report a command line argument a second time; that copy is left out.
- `MainWindowViewModel.OpenPathsAsync` waits until the saved tabs are restored, then opens each path in its own tab of the front window. A file or an app bundle is selected in its folder. Paths that do not exist are listed in a dialog.
- The app quits with its last window, so a new window is never needed for a request.

The tests cover the tabs, the file selection, missing paths and the order of requests. The script tests check `Info.plist`.

`scripts/verify-package.sh` starts the packaged app with a folder as an argument and checks that it opens exactly once. On CI it also sends a second folder with `open -a` while the app runs. **Not checked by hand:** dropping on the Dock icon, and the **Open With** list in Finder.
