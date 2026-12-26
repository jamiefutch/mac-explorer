# Issue 97: "Unknown error: 203" when moving a folder to another drive — Implementation Report

Moving a folder to another drive first tries a rename. The app copied the folder only when that failed with error 18. In tests, .NET sometimes reported 203 instead, and the move failed.

When a rename fails, the app now also compares the two drives. If they differ, a rename can never work, so it copies the folder and then deletes the original. On the same drive the error is reported as before. An existing destination is still refused.

`ExFatCopyTests` covers an unexpected error number between two mounted disk images, the same error on one drive, and an existing destination.

It is still not known whether the running app was ever affected, or why .NET reports 203. The fix does not depend on either.
