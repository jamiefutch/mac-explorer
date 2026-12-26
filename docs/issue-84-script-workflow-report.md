# Issue 84: Finish or drop the fix/script-workflow branch — Implementation Report

The branch was finished by hand on top of `master` instead of merging it, because three of its files conflicted.

**From the branch**
- Shared code in `scripts/lib/macos.sh`, and the script tests in `scripts/tests/workflow.sh`.
- Packaging works in a temporary folder and publishes only when every requested file was created. A missing tool stops it at the start.
- Installing stages the new version first, quits only the copy it replaces, and puts the old version back on failure.
- `clean.sh` works from any folder.

**Kept from `master`**
- The version comes from the project file.
- Licence files, `Assets.car`, Developer ID signing and notarization.
- `install.sh` always builds first. `--reuse` skips the build; it replaces the opposite option `--rebuild` from the branch.
- The installer package and `install.sh` remove older copies from both Applications folders. The script now does this after the new version is in place.

**Changed behaviour**
- Without `create-dmg`, `package.sh` fails instead of skipping the disk image. Use `--pkg-only` to leave it out.
- Copies of the app running from elsewhere, such as `dotnet run`, are no longer closed.

The tests cover 31 cases. They cannot reach the real `/Applications`: its path is replaced in the copies that they run. Installing with the `.pkg` as administrator was not tried.
