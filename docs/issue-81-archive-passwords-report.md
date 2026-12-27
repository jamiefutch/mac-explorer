# Issue 81: Support password-protected archives — Implementation Report

- The app asks for a password when 7-Zip needs one: to list an archive with encrypted names, or to extract encrypted files. A wrong password asks again. Cancel stops.
- The password goes to 7-Zip through standard input, never through the command line. It is kept in memory while the archive window is open, or for one extraction, and is not logged or saved.
- Before extracting, the smallest encrypted file is tested. With a wrong password, 7-Zip would otherwise write empty files, and with Replace it would overwrite existing files with them.
- An archive or a selection without encrypted files never asks.
- The "Encrypted" label in the archive window now works. 7-Zip prints `+`, which the app did not recognise.

**Limits**
- Creating an archive with a password is not included, as the issue suggests.
- Files added to an archive with encrypted contents but readable names are not encrypted. The archive window says so after adding.
- If files in one ZIP have different passwords, extraction stops with an error at the first file that needs another one.
- ZIP files with a password need 7-Zip (#80).

Tests use a fake tool for the right password, a wrong one and cancel, and the real 7-Zip, where installed, for 7z and ZIP. **Not checked by hand:** VoiceOver in the password window.
