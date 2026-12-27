#!/usr/bin/env bash
# Checks the output of package.sh and starts the app briefly with an empty home folder.
# Usage: ./scripts/verify-package.sh [osx-arm64|osx-x64]
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd -- "$SCRIPT_DIR/.." && pwd)"
source "$SCRIPT_DIR/lib/macos.sh"

RID="${1:-osx-arm64}"
case "$RID" in
  osx-arm64) ARCHITECTURE=arm64 ;;
  osx-x64) ARCHITECTURE=x86_64 ;;
  *) echo "Error: Unknown architecture '$RID'." >&2; exit 2 ;;
esac
fail() { echo "Error: $*" >&2; exit 1; }

BUNDLE="$PROJECT_ROOT/artifacts/publish/$RID/MacExplorer.app"
EXECUTABLE="$BUNDLE/Contents/MacOS/MacExplorer"
EXPECTED="$(project_version "$PROJECT_ROOT/src/MacExplorer/MacExplorer.csproj")"
ACTUAL="$(bundle_version "$BUNDLE")"
[ "$ACTUAL" = "$EXPECTED" ] || fail "The bundle has version $ACTUAL, but the project has $EXPECTED."
[ "$(lipo -archs "$EXECUTABLE")" = "$ARCHITECTURE" ] || fail "The executable is not built for $ARCHITECTURE."
codesign --verify --deep --strict "$BUNDLE"

PACKAGE="$PROJECT_ROOT/artifacts/MacExplorer-$EXPECTED-${RID#osx-}"
[ -s "$PACKAGE.pkg" ] || fail "Missing $PACKAGE.pkg."
[ -s "$PACKAGE.dmg" ] || fail "Missing $PACKAGE.dmg."
CONTENTS="$(pkgutil --payload-files "$PACKAGE.pkg")"
grep -Fq "Applications/MacExplorer.app/Contents/MacOS/MacExplorer" <<< "$CONTENTS" ||
  fail "The PKG does not contain the application."
hdiutil verify -quiet "$PACKAGE.dmg"

TEMPORARY="${TMPDIR:-/tmp}"
TEST_HOME="$(mktemp -d "${TEMPORARY%/}/macexplorer-verify.XXXXXX")"
# macOS reports the real path, without symbolic links.
TEST_HOME="$(cd -- "$TEST_HOME" && pwd -P)"
APP_PID=""
cleanup() {
  if [ -n "$APP_PID" ]; then
    kill "$APP_PID" 2>/dev/null || true
    wait "$APP_PID" 2>/dev/null || true
  fi
  rm -rf "$TEST_HOME"
}
trap cleanup EXIT
mkdir "$TEST_HOME/first folder" "$TEST_HOME/second folder"
HOME="$TEST_HOME" "$EXECUTABLE" "$TEST_HOME/first folder" > "$TEST_HOME/output.log" 2>&1 &
APP_PID=$!
for _ in {1..10}; do
  sleep 1
  if ! kill -0 "$APP_PID" 2>/dev/null; then
    APP_PID=""
    cat "$TEST_HOME/output.log" >&2
    if grep -q RenderTimer "$TEST_HOME/output.log"; then
      fail "The application cannot start while the display is asleep. Wake it and try again."
    fi
    fail "The application closed during the first seconds."
  fi
done
opened() { grep -Fc "Opened $TEST_HOME/$1 folder" "$TEST_HOME/output.log" || true; }
wait_until_opened() {
  for _ in {1..60}; do
    [ "$(opened "$1")" = 0 ] || break
    sleep 1
  done
  sleep 2
}
wait_until_opened first
[ "$(opened first)" = 1 ] || { cat "$TEST_HOME/output.log" >&2; fail "The folder on the command line was opened $(opened first) times."; }
# Elsewhere macOS could start a second copy, which would use the real settings.
if [ "${CI:-}" = true ]; then
  open -a "$BUNDLE" "$TEST_HOME/second folder"
  wait_until_opened second
  [ "$(opened second)" = 1 ] || { cat "$TEST_HOME/output.log" >&2; fail "The folder from macOS was opened $(opened second) times."; }
fi
echo "Verified Mac Explorer $EXPECTED for $RID."
