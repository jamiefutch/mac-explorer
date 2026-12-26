# Issue 74: Selection size and free disk space in the status bar — Implementation Report

- The status bar shows the number of items, or the number and size of the selected items, and the free space of the drive of the active pane.
- Folders count only when Folder Sizes has measured them. Others are listed separately, for example "+ 1 folder". Nothing is measured because of the status bar.
- Free space is read in the background when a folder is opened or reloaded and after every file operation. A slow drive only delays its own number.
- Select All in 20,000 items updates the window a few times instead of once per item.
- In a narrow window the status message is shortened first, then the selection text. Free space stays complete.
- **Decision:** turning status messages off hides messages only. The selection and free space stay visible, because they are not messages.

`StatusSummaryTests` covers the texts, Select All, both panes, a slow drive and status messages turned off. The shortening was not checked on screen.
