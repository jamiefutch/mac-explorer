# Issue 79: Explain macOS privacy blocks — Implementation Report

- A folder that may not be listed now opens with an explanation in place of the list. It is shown even when status messages are turned off, and Back returns to the previous folder.
- After a failure, `FolderAccess` calls `opendir`. The system error `EPERM` means a macOS privacy block, so the message mentions Full Disk Access and offers **Open Privacy Settings**. Any other permission problem gets a different message without that button.
- **Try Again** stays in the folder. A folder that was open and becomes unreadable still falls back to its nearest readable parent, as before.
- The Trash (#75) uses the same message, so its separate dialog is gone.
- The title is announced to VoiceOver as an assertive live region.
- Search is unchanged: it still skips unreadable folders and reports how many.

Tests use a simulated access error and a real folder without permissions. **Not checked by hand:** a packaged build with a real privacy block, the settings link, and VoiceOver.
