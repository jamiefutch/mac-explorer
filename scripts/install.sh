#!/usr/bin/env bash

# Builds Mac Explorer and installs it, replacing an older version.
#
# Usage:
#   ./scripts/install.sh [osx-arm64|osx-x64] [--pkg|--user] [--reuse]
#
# Options:
#   osx-arm64 | osx-x64  Target architecture (default: osx-arm64)
#   --pkg                Install with the macOS installer package (.pkg)
#   --user               Install to ~/Applications instead of /Applications
#   --reuse              Install the last packaged bundle instead of building

set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd -- "$SCRIPT_DIR/.." && pwd)"
SYSTEM_APPLICATIONS="/Applications"
source "$SCRIPT_DIR/lib/macos.sh"

USE_PKG=false
USER_INSTALL=false
REUSE=false
RID=""

for arg in "$@"; do
  case "$arg" in
    --pkg) USE_PKG=true ;;
    --user) USER_INSTALL=true ;;
    --reuse) REUSE=true ;;
    osx-arm64|osx-x64)
      [ -z "$RID" ] || { echo "Error: Specify only one architecture." >&2; exit 2; }
      RID="$arg"
      ;;
    --help|-h)
      echo "Usage: $0 [osx-arm64|osx-x64] [--pkg|--user] [--reuse]"
      echo "The current sources are built first unless --reuse is given."
      exit 0
      ;;
    *) echo "Error: Unknown argument '$arg'." >&2; exit 2 ;;
  esac
done

if [ "$USE_PKG" = true ] && [ "$USER_INSTALL" = true ]; then
  echo "Error: --pkg installs to /Applications and cannot be combined with --user." >&2
  exit 2
fi
RID="${RID:-osx-arm64}"
APP_NAME="MacExplorer.app"
APP_PATH="$PROJECT_ROOT/artifacts/publish/$RID/$APP_NAME"

if [ "$REUSE" = false ]; then "$SCRIPT_DIR/package.sh" "$RID" --pkg-only; fi
[ -d "$APP_PATH" ] || { echo "Error: Missing $APP_PATH. Run without --reuse to build it." >&2; exit 1; }
NEW_VERSION="$(bundle_version "$APP_PATH")"

if [ "$USE_PKG" = true ]; then
  PKG_PATH="$PROJECT_ROOT/artifacts/MacExplorer-$NEW_VERSION-${RID#osx-}.pkg"
  [ -s "$PKG_PATH" ] || { echo "Error: Missing PKG $PKG_PATH." >&2; exit 1; }
  require_tool installer
  echo "Installing $PKG_PATH with the macOS installer..."
  if [ "$EUID" -eq 0 ]; then
    installer -pkg "$PKG_PATH" -target /
  else
    require_tool sudo
    sudo installer -pkg "$PKG_PATH" -target /
  fi
else
  for tool in ditto ps xattr; do require_tool "$tool"; done
  INSTALL_DIR="$SYSTEM_APPLICATIONS"
  OTHER_DIR="$HOME/Applications"
  if [ "$USER_INSTALL" = true ]; then
    INSTALL_DIR="$HOME/Applications"
    OTHER_DIR="$SYSTEM_APPLICATIONS"
  fi
  TARGET="$INSTALL_DIR/$APP_NAME"
  if [ -L "$TARGET" ]; then
    echo "Error: Refusing to replace symbolic link $TARGET." >&2
    exit 1
  fi
  if [ -e "$TARGET" ] && [ ! -d "$TARGET" ]; then
    echo "Error: Refusing to replace non-directory $TARGET." >&2
    exit 1
  fi
  if ! mkdir -p "$INSTALL_DIR" || ! WORK_DIR="$(mktemp -d "$INSTALL_DIR/.MacExplorer-install.XXXXXX")"; then
    echo "Error: Unable to write to $INSTALL_DIR. Use sudo, or --user to install to ~/Applications." >&2
    exit 1
  fi
  STAGED="$WORK_DIR/$APP_NAME"
  BACKUP="$WORK_DIR/previous.app"
  BACKED_UP=false
  COMMITTED=false
  cleanup() {
    local status=$?
    trap - EXIT
    if [ "$BACKED_UP" = true ] && [ "$COMMITTED" = false ]; then
      if [ -e "$TARGET" ] || ! mv "$BACKUP" "$TARGET"; then
        echo "Error: Rollback failed; previous application retained at $BACKUP." >&2
        exit 1
      fi
      echo "Restored previous installation." >&2
    fi
    rm -rf "$WORK_DIR"
    exit "$status"
  }
  trap cleanup EXIT
  trap 'exit 130' INT
  trap 'exit 143' TERM

  ditto "$APP_PATH" "$STAGED"
  bundle_version "$STAGED" >/dev/null
  stop_application "$TARGET"
  if [ -e "$TARGET" ]; then
    echo "Replacing version $(bundle_version "$TARGET" 2>/dev/null || echo unknown) at $TARGET with $NEW_VERSION..."
    # Set first, so that an interruption right after the rename is rolled back.
    BACKED_UP=true
    if ! mv "$TARGET" "$BACKUP"; then
      BACKED_UP=false
      exit 1
    fi
  fi
  mv "$STAGED" "$TARGET"
  COMMITTED=true
  register_application "$TARGET"
  # Keep a single installation. Settings and themes are not touched.
  if stop_application "$OTHER_DIR/$APP_NAME"; then remove_application "$OTHER_DIR/$APP_NAME"; fi
  echo "Installed Mac Explorer $NEW_VERSION at $TARGET."
fi

echo "Installation complete. Launch with: open -a MacExplorer"
