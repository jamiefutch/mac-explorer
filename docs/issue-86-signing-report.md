# Issue 86: Sign and notarize release builds — Implementation Report

This is the script part. It has not been run with real certificates, because the project has none yet.

- `package.sh --release` needs an application identity, an installer identity and a notary profile. It checks them before building and publishes nothing if a step fails.
- The `.pkg` is signed with the installer certificate. The app, the `.pkg` and the `.dmg` are each notarized and stapled.
- `--deep` is no longer used for signing. Inner files are signed first, then the bundle.
- The `disable-library-validation` entitlement is gone, because every bundled library now has the same signature as the app. The first signed build must be started once to confirm this.
- Builds without an identity work as before and say that they are not notarized.

Script tests cover the missing settings, an unknown identity, a complete release run and a failed notarization, with simulated Apple tools.

## Still needed from the project owner

A Developer Program membership, both certificates, and a stored `notarytool` profile. After that: run `--release`, check `spctl` and `stapler validate`, and open a downloaded package on another Mac.
