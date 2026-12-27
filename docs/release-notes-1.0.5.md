# Mac Explorer 1.0.5

This release has packages for both Apple Silicon (`arm64`) and Intel (`x64`).

**Opening the app for the first time:** the packages are not notarized, so macOS can refuse to open them. If it does, open **System Settings → Privacy & Security** and choose **Open Anyway**.

## Changed behaviour

- Space opens Quick Look. It no longer selects or deselects an item; use Cmd-click for that. (#71)
- Dragging to another drive copies files instead of moving them. (#49)

## New

**Finding and viewing files**
- Quick Look, a preview pane, and previews for PDF, HEIC, video and audio (#28, #71)
- Search with wildcards, filters, file contents and saved searches; results appear as they are found and show their location (#37, #65, #69)
- Filter the current folder as you type, and type several letters to jump to a name (#35, #64)
- Recent folders, quick jump, and a shortcut to Quick Access (#24, #34)
- Folder sizes, disk usage, Git status and Finder tags (#38, #39, #40)
- Size of the selection and free disk space in the status bar (#74)

**Working with files**
- File operations run in the background, show progress in bytes and stop straight away (#61, #62)
- Replace, Skip or Keep Both when a name already exists (#30)
- Rename in the list, and rename many files at once (#36, #72)
- Copy or move to the other pane, and more actions in the context menu (#29, #32)
- Drag files to Finder and other apps (#66)
- Trash in the sidebar, with Put Back and Empty Trash (#75)
- Properties for several items, with folder size and permissions (#73)

**Archives**
- Open and create ZIP files without installing 7-Zip (#80)
- Password-protected archives (#81)
- Real progress while creating and extracting (#82)

**App**
- Settings window (#76)
- Tabs, folders, sort order, window size, column widths and folder views are remembered (#31, #77)
- Open folders from Finder, the Dock and the command line (#78)
- External drives are recognized when attached (#25)
- Clear explanations when macOS privacy settings block a folder (#79)

## Fixed

- Undo could permanently delete folder contents and copied files, and stopped recording after 100 entries (#26, #27). A multi-item operation is now undone in one step (#33)
- Dragging several selected items moved only one of them (#50)
- Right-clicking empty space acted on the previous selection (#52)
- Copied folders lost their permissions, dates and extended attributes (#53)
- Closing the window during a copy gave no warning (#54)
- Copying or moving folders to another drive could fail (#96, #97)
- Extracting skipped existing files without saying so, and `.tar.gz` gave a `.tar` file (#58, #60)
- Adding files to `.tar`, `.tar.gz` or `.rar` archives failed (#59)
- Applications opened as folders, and a double-click opened an item twice (#51, #95)
- Names with numbers sort naturally, and folders stay first in every sort order (#56, #63)
- Large folders and the Icons view load faster (#67, #68, #70)

## Known problems

- The app and packages are not signed with an Apple Developer ID and not notarized (#86).
- Archives other than ZIP, and ZIP archives with a password, still need 7-Zip.
