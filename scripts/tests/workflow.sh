#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
TEST_ROOT="$(mktemp -d "${TMPDIR:-/tmp}/macexplorer-workflow.XXXXXX")"
trap 'rm -rf "$TEST_ROOT"' EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
COUNT=0

fail() { echo "FAIL: $*" >&2; cat "$CASE/output" >&2; exit 1; }
assert_contains() { grep -Fq -- "$2" "$1" || fail "Missing '$2' in $1"; }
assert_file() { [ -f "$1" ] || fail "Missing file $1"; }

fixture() {
  local tool
  COUNT=$((COUNT + 1))
  CASE="$TEST_ROOT/case $COUNT"
  ROOT="$CASE/repo with spaces"
  export HOME="$CASE/home"
  unset MACOS_SIGN_IDENTITY MACOS_INSTALLER_IDENTITY MACOS_NOTARY_PROFILE
  export TEST_LOG="$CASE/commands" TEST_CASE="$CASE"
  export BASH_ENV="$CASE/bash-env"
  export FAIL_TOOL="" EMPTY_TOOL="" BUILD_MARKER="new" FAIL_MOVE="" MOCK_PROCESS="" STUBBORN=""
  mkdir -p "$ROOT/scripts/lib" "$ROOT/src/MacExplorer/Assets" "$HOME" "$CASE/bin"
  mkdir -p "$ROOT/third-party-licenses"
  cp "$SCRIPT_DIR/package.sh" "$ROOT/scripts/"
  # The real /Applications must never be reachable from a test.
  SYSTEM_APPS="$CASE/system applications"
  sed "s|^SYSTEM_APPLICATIONS=.*|SYSTEM_APPLICATIONS=\"$SYSTEM_APPS\"|" "$SCRIPT_DIR/install.sh" > "$ROOT/scripts/install.sh"
  if grep -q '="/Applications' "$ROOT/scripts/install.sh"; then echo "FAIL: install.sh still uses /Applications" >&2; exit 1; fi
  # Only fixture copies redirect LaunchServices; no real registration or app shutdown occurs.
  sed 's|/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister|lsregister|' \
    "$SCRIPT_DIR/lib/macos.sh" > "$ROOT/scripts/lib/macos.sh"
  printf '<Project><PropertyGroup>\n    <Version>2.3.4</Version>\n</PropertyGroup></Project>\n' > "$ROOT/src/MacExplorer/MacExplorer.csproj"
  touch "$ROOT/src/MacExplorer/Assets/MacExplorer.icns" "$ROOT/src/MacExplorer/Assets/Assets.car" "$ROOT/THIRD-PARTY-NOTICES.md"
  : > "$TEST_LOG"
  : > "$CASE/output"
  cat > "$BASH_ENV" <<'ENV'
kill() {
  printf 'kill %s\n' "$*" >> "$TEST_LOG"
  if [ "${STUBBORN:-}" = true ]; then return 0; fi
  touch "$TEST_CASE/stopped"
}
ENV
  cat > "$CASE/bin/mock" <<'MOCK'
#!/bin/bash
set -euo pipefail
tool="${0##*/}"
printf '%s %s\n' "$tool" "$*" >> "$TEST_LOG"
if [ "$FAIL_TOOL" = "$tool" ]; then echo "Simulated $tool failure" >&2; exit 9; fi
if [ "$EMPTY_TOOL" = "$tool" ]; then exit 0; fi
case "$tool" in
  dotnet)
    output=""
    while [ "$#" -gt 0 ]; do
      if [ "$1" = --output ]; then output="$2"; shift; fi
      shift
    done
    mkdir -p "$output"
    printf '#!/bin/bash\nexit 0\n' > "$output/MacExplorer"
    chmod +x "$output/MacExplorer"
    printf '%s\n' "$BUILD_MARKER" > "$output/marker"
    ;;
  ditto)
    if [ "$1" = -c ]; then touch "${@: -1}"; exit 0; fi
    mkdir -p "$2"; /bin/cp -R "$1/." "$2/"
    ;;
  pkgbuild)
    scripts=""
    while [ "$#" -gt 1 ]; do
      if [ "$1" = --scripts ]; then scripts="$2"; shift; fi
      shift
    done
    bash -n "$scripts/preinstall"
    bash -n "$scripts/postinstall"
    /bin/cp -R "$scripts" "$TEST_CASE/lifecycle"
    printf 'pkg\n' > "$1"
    ;;
  create-dmg)
    while [ "$#" -gt 2 ]; do shift; done
    printf 'dmg\n' > "$1"
    ;;
  sudo) "$@" ;;
  mv)
    if [ "$FAIL_MOVE" = true ] && [[ "$1" = *'.MacExplorer-install.'*'/MacExplorer.app' ]]; then
      echo "Simulated replacement failure" >&2
      exit 9
    fi
    /bin/mv "$@"
    ;;
  xattr)
    if [ "${1:-}" != -dr ]; then printf 'com.apple.quarantine\n'; fi
    ;;
  security) printf '  1) ABC "Developer ID Application: Test"\n  2) DEF "Developer ID Installer: Test"\n' ;;
  codesign|hdiutil|installer|lsregister|sleep|xcrun|spctl) ;;
esac
MOCK
  chmod +x "$CASE/bin/mock"
  for tool in dotnet ditto pkgbuild create-dmg codesign hdiutil installer sudo mv xattr lsregister sleep security xcrun spctl; do
    ln -s mock "$CASE/bin/$tool"
  done
  # A successful process listing with no matching processes must be distinct from ps failure.
  cat > "$CASE/bin/ps" <<'PS'
#!/bin/bash
printf 'ps %s\n' "$*" >> "$TEST_LOG"
if [ "$FAIL_TOOL" = ps ]; then exit 9; fi
if [ "$1" = -axww ]; then
  if [ -n "$MOCK_PROCESS" ] && [ ! -f "$TEST_CASE/stopped" ]; then
    printf '123456 %s/Contents/MacOS/MacExplorer\n123457 /unrelated/MacExplorer\n' "$MOCK_PROCESS"
  fi
elif [ -n "$MOCK_PROCESS" ] && [ ! -f "$TEST_CASE/stopped" ]; then
  printf '%s/Contents/MacOS/MacExplorer\n' "$MOCK_PROCESS"
else
  exit 1
fi
PS
  chmod +x "$CASE/bin/ps"
  export PATH="$CASE/bin:/usr/bin:/bin:/usr/sbin:/sbin"
  APP="$ROOT/artifacts/publish/osx-arm64/MacExplorer.app"
  TARGET="$HOME/Applications/MacExplorer.app"
}

bundle() {
  mkdir -p "$1/Contents/MacOS"
  printf '#!/bin/bash\nexit 0\n' > "$1/Contents/MacOS/MacExplorer"
  chmod +x "$1/Contents/MacOS/MacExplorer"
  printf '%s\n' "$2" > "$1/Contents/MacOS/marker"
  cat > "$1/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
<key>CFBundleShortVersionString</key><string>2.3.4</string>
</dict></plist>
PLIST
}

run_ok() {
  if ! (cd "$CASE"; bash "$ROOT/scripts/$1" "${@:2}") > "$CASE/output" 2>&1; then
    fail "$* unexpectedly failed"
  fi
}
run_bad() {
  if (cd "$CASE"; bash "$ROOT/scripts/$1" "${@:2}") > "$CASE/output" 2>&1; then
    fail "$* unexpectedly succeeded"
  fi
}
passed() { printf 'ok %s - %s\n' "$COUNT" "$1"; }

fixture
bundle "$APP" old
bundle "$TARGET" installed
run_ok install.sh --user
assert_contains "$TARGET/Contents/MacOS/marker" new
assert_contains "$TEST_LOG" "pkgbuild "
if grep -q create-dmg "$TEST_LOG"; then fail "Direct install unnecessarily generated a DMG"; fi
passed "install builds the current sources from a spaced path and foreign cwd"

fixture
bundle "$APP" old
run_ok install.sh --user --reuse
assert_contains "$TARGET/Contents/MacOS/marker" old
if grep -q dotnet "$TEST_LOG"; then fail "Existing bundle was not reused"; fi
passed "--reuse installs the packaged bundle without building"

fixture
run_bad install.sh --user --reuse
assert_contains "$CASE/output" "Run without --reuse"
passed "--reuse without a bundle explains what to do"

fixture
run_ok install.sh --pkg
assert_contains "$TEST_LOG" "installer -pkg"
passed "native PKG install packages first"

fixture
bundle "$APP" old
bundle "$SYSTEM_APPS/MacExplorer.app" stale
run_ok install.sh --user --reuse
[ ! -e "$SYSTEM_APPS/MacExplorer.app" ] || fail "Stale copy was kept"
assert_file "$TARGET/Contents/MacOS/marker"
passed "only one installation remains"

fixture
bundle "$APP" old
bundle "$TARGET" stale
run_ok install.sh --reuse
[ ! -e "$TARGET" ] || fail "Stale user copy was kept"
assert_file "$SYSTEM_APPS/MacExplorer.app/Contents/MacOS/marker"
passed "a system install replaces the user's copy"

fixture
bundle "$APP" old
bundle "$TARGET" installed
export FAIL_MOVE=true
run_bad install.sh --user --reuse
assert_contains "$TARGET/Contents/MacOS/marker" installed
assert_contains "$CASE/output" "Restored previous installation"
passed "failed replacement restores the prior bundle"

fixture
bundle "$APP" old
bundle "$TARGET" installed
export FAIL_TOOL=ditto
run_bad install.sh --user --reuse
assert_contains "$TARGET/Contents/MacOS/marker" installed
if grep -q '^ps ' "$TEST_LOG"; then fail "Shutdown attempted before staging succeeded"; fi
passed "copy failure leaves installed app and processes untouched"

fixture
bundle "$APP" old
printf 'not a plist\n' > "$APP/Contents/Info.plist"
run_bad install.sh --user --reuse
assert_contains "$CASE/output" "Unable to read bundle version"
[ ! -d "$HOME/Applications" ] || fail "Invalid source touched installation directory"
passed "invalid source metadata fails before installation"

fixture
bundle "$APP" old
chmod -x "$APP/Contents/MacOS/MacExplorer"
run_bad install.sh --user --reuse
assert_contains "$CASE/output" "Missing executable"
passed "missing executable is rejected"

for arguments in "--pkg --user" "invalid-rid" "osx-arm64 osx-x64"; do
  fixture
  # Deliberate splitting: these cases represent separate CLI arguments.
  run_bad install.sh $arguments
  [ ! -s "$TEST_LOG" ] || fail "Invalid install arguments invoked tools"
  passed "install rejects $arguments before side effects"
done

for arguments in "--pkg-only --dmg-only" "invalid-rid" "osx-arm64 osx-x64"; do
  fixture
  run_bad package.sh $arguments
  [ ! -s "$TEST_LOG" ] || fail "Invalid package arguments invoked tools"
  passed "package rejects $arguments before side effects"
done

fixture
run_ok package.sh
assert_file "$ROOT/artifacts/MacExplorer-2.3.4-arm64.pkg"
assert_file "$ROOT/artifacts/MacExplorer-2.3.4-arm64.dmg"
assert_file "$APP/Contents/MacOS/MacExplorer"
assert_contains "$APP/Contents/Info.plist" "<string>2.3.4</string>"
assert_contains "$APP/Contents/Info.plist" "<string>public.folder</string>"
assert_contains "$APP/Contents/Info.plist" "<string>Alternate</string>"
assert_file "$APP/Contents/Resources/Assets.car"
assert_file "$APP/Contents/Resources/THIRD-PARTY-NOTICES.md"
VOLUME="$CASE/volume"
bundle "$VOLUME/Applications/MacExplorer.app" installed
bundle "$VOLUME/Users/someone/Applications/MacExplorer.app" installed
export MOCK_PROCESS="$VOLUME/Applications/MacExplorer.app"
bash "$CASE/lifecycle/preinstall" "" "/" "$VOLUME/" >> "$CASE/output" 2>&1 || fail "preinstall failed"
assert_contains "$TEST_LOG" "kill -TERM 123456"
[ ! -e "$VOLUME/Applications/MacExplorer.app" ] || fail "preinstall kept the old application"
[ ! -e "$VOLUME/Users/someone/Applications/MacExplorer.app" ] || fail "preinstall kept a user's old application"
bash "$CASE/lifecycle/postinstall" "" "/" "$VOLUME/" >> "$CASE/output" 2>&1 || fail "postinstall failed"
assert_contains "$TEST_LOG" "lsregister -f $VOLUME/Applications/MacExplorer.app"
passed "default packaging produces both formats and functioning lifecycle shell scripts"

fixture
run_ok package.sh osx-x64 --dmg-only
assert_file "$ROOT/artifacts/MacExplorer-2.3.4-x64.dmg"
if grep -q pkgbuild "$TEST_LOG"; then fail "DMG-only invoked pkgbuild"; fi
passed "explicit Intel RID and DMG-only mode"

for tool in dotnet codesign pkgbuild create-dmg; do
  fixture
  bundle "$APP" previous
  export FAIL_TOOL="$tool"
  run_bad package.sh
  assert_contains "$APP/Contents/MacOS/marker" previous
  assert_contains "$CASE/output" "Simulated $tool failure"
  [ ! -f "$ROOT/artifacts/MacExplorer-2.3.4-arm64.pkg" ] || fail "Failed package was published"
  passed "$tool failure preserves prior artifacts and exits nonzero"
done

for missing in MACOS_SIGN_IDENTITY MACOS_INSTALLER_IDENTITY MACOS_NOTARY_PROFILE; do
  fixture
  export MACOS_SIGN_IDENTITY="Developer ID Application: Test" MACOS_INSTALLER_IDENTITY="Developer ID Installer: Test" MACOS_NOTARY_PROFILE=notary
  unset "$missing"
  run_bad package.sh --release
  [ ! -s "$TEST_LOG" ] || fail "Incomplete release settings invoked tools"
  passed "--release without $missing is rejected before side effects"
done

fixture
export MACOS_SIGN_IDENTITY="Developer ID Application: Someone else"
run_bad package.sh --pkg-only
assert_contains "$CASE/output" "was not found in the keychain"
if grep -q dotnet "$TEST_LOG"; then fail "An unknown identity started a build"; fi
passed "an unknown identity is rejected before building"

fixture
export MACOS_SIGN_IDENTITY="Developer ID Application: Test" MACOS_INSTALLER_IDENTITY="Developer ID Installer: Test" MACOS_NOTARY_PROFILE=notary
run_ok package.sh --release
assert_contains "$TEST_LOG" "codesign --force --sign Developer ID Application: Test --options runtime"
assert_contains "$TEST_LOG" "pkgbuild --sign Developer ID Installer: Test"
[ "$(grep -c 'notarytool submit' "$TEST_LOG")" = 3 ] || fail "App, PKG and DMG must be notarized"
[ "$(grep -c 'stapler validate' "$TEST_LOG")" = 3 ] || fail "App, PKG and DMG must be stapled"
if grep -q 'codesign --force.*--deep' "$TEST_LOG"; then fail "Signed with --deep"; fi
passed "--release signs, notarizes and staples the app, PKG and DMG"

fixture
export MACOS_SIGN_IDENTITY="Developer ID Application: Test" MACOS_INSTALLER_IDENTITY="Developer ID Installer: Test" MACOS_NOTARY_PROFILE=notary FAIL_TOOL=xcrun
run_bad package.sh --release
[ ! -f "$ROOT/artifacts/MacExplorer-2.3.4-arm64.pkg" ] || fail "An unnotarized package was published"
passed "a notarization failure publishes nothing"

fixture
printf '<Project/>\n' > "$ROOT/src/MacExplorer/MacExplorer.csproj"
run_bad package.sh
assert_contains "$CASE/output" "Unable to read <Version>"
passed "a project without a version is rejected"

fixture
export EMPTY_TOOL=create-dmg
run_bad package.sh --dmg-only
assert_contains "$CASE/output" "DMG was not created"
passed "successful command without requested output is rejected"

fixture
# Restrict PATH to owned links so real tools cannot accidentally satisfy the prerequisite.
for tool in bash dirname; do ln -s "/bin/$tool" "$CASE/bin/$tool"; done
if [ ! -x /bin/dirname ]; then
  /bin/rm "$CASE/bin/dirname"
  ln -s /usr/bin/dirname "$CASE/bin/dirname"
fi
export PATH="$CASE/bin"
/bin/rm "$CASE/bin/create-dmg"
run_bad package.sh
export PATH="$CASE/bin:/usr/bin:/bin:/usr/sbin:/sbin"
assert_contains "$CASE/output" "Required tool 'create-dmg'"
[ ! -s "$TEST_LOG" ] || fail "Missing prerequisite invoked publishing"
passed "missing requested-format prerequisite fails before publishing"

fixture
bundle "$APP" old
export MOCK_PROCESS="$TARGET"
run_ok install.sh --user --reuse
assert_contains "$TEST_LOG" "kill -TERM 123456"
if grep -q 'kill .*123457' "$TEST_LOG"; then fail "Unrelated PID was signalled"; fi
passed "shutdown signals only the target application's PID"

fixture
bundle "$APP" old
bundle "$TARGET" installed
export MOCK_PROCESS="$TARGET" STUBBORN=true
run_bad install.sh --user --reuse
assert_contains "$CASE/output" "still running"
assert_contains "$TARGET/Contents/MacOS/marker" installed
passed "bounded shutdown failure prevents replacement"

fixture
bundle "$APP" old
bundle "$TARGET" installed
export FAIL_TOOL=ps
run_bad install.sh --user --reuse
assert_contains "$CASE/output" "Unable to enumerate running applications"
assert_contains "$TARGET/Contents/MacOS/marker" installed
passed "process enumeration failure prevents replacement and reports an error"

fixture
bundle "$APP" old
export FAIL_TOOL=lsregister
run_ok install.sh --user --reuse
assert_contains "$CASE/output" "Warning:"
assert_file "$TARGET/Contents/MacOS/MacExplorer"
passed "registration warning is explicit without misreporting installation failure"

fixture
bundle "$APP" old
mkdir -p "$HOME/Applications"
printf 'unrelated file\n' > "$TARGET"
run_bad install.sh --user --reuse
assert_contains "$CASE/output" "Refusing to replace non-directory"
assert_contains "$TARGET" "unrelated file"
passed "an unrelated destination file is not replaced"

fixture
bundle "$APP" old
mkdir -p "$ROOT/artifacts"
printf 'pkg\n' > "$ROOT/artifacts/MacExplorer-2.3.4-arm64.pkg"
export FAIL_TOOL=installer
run_bad install.sh --pkg --reuse
assert_contains "$CASE/output" "Simulated installer failure"
if grep -q "Installation complete" "$CASE/output"; then fail "Failed installer reported success"; fi
passed "native Installer failure is propagated"

printf 'Passed %s isolated workflow cases.\n' "$COUNT"
