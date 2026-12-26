# Issue 87: Build the installer in CI — Implementation Report

- A `package` job runs after the tests on `master`, on tags and when started by hand. It builds the `.pkg` and `.dmg` for Apple Silicon and Intel on the matching runners and keeps them for five days.
- `scripts/verify-package.sh` checks the version, processor, signature and contents, then starts the app for ten seconds with an empty home folder. It also works locally.
- Every push now also runs the script tests, which take a few seconds.
- The workflow still has read-only permissions.

The packages have an ad-hoc signature until #86 is finished.
