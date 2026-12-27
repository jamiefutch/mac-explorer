# Issue 71: Quick Look with Space and more previews — Implementation Report

**Quick Look**
- On macOS, Space opens the system Quick Look panel for the selected items in all three views. Space or Escape closes it. It is also in the File menu and the context menu.
- With one item, the arrow keys move the selection in the folder and the preview follows. With several items, the panel steps through them itself.
- The preview also follows a selection made with the mouse. It closes when nothing is selected or the pane goes away.
- Space still types a space in text boxes and while typing a name, and still activates a focused button.
- **Changed:** Space no longer toggles the selection on macOS. Command-click does. Other systems are unchanged.

**Preview pane**
- What the app cannot read itself is drawn by macOS (`QLThumbnailGenerator`): PDF, HEIC, TIFF, a video frame, and cover art or a note symbol for audio. It is a still image; Quick Look plays video and audio.

**Cloud files**
- Files that are only in the cloud are not opened by Quick Look or the preview pane. A message says why. Before, the preview pane read them, which started the download.

**How it was checked**
- Tests cover Space, arrow keys, several items, cloud files and a PDF preview. They use a stand-in for the panel.
- The code for the real panel ran in a small separate program with real key events: opening, all four arrow keys, several items, Space, Escape and opening again, for PDF, HEIC, video, text and a folder.

**Not checked by hand:** Quick Look inside the packaged app, VoiceOver, and real cloud files that are not downloaded.
