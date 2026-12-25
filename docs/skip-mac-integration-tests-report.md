# Skip the macOS integration tests in local scripts — Implementation Report

`scripts/build.sh` and `scripts/test.sh` ran `MacIntegrationTests` every time. Those tests open Finder and Terminal windows and use the real Trash.

Both scripts now skip them by default. `--integration` includes them. A `--filter` passed to `test.sh` replaces the default filter. `build.sh` rejects any other argument.

The CI workflow calls `dotnet test` directly, so it still runs every test on each push.

The arguments of both scripts were checked with a stand-in for `dotnet`, and `build.sh` was run in full without options. `--integration` was not run for real, because it opens windows.
