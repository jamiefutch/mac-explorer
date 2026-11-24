#!/usr/bin/env bash

# Installs or updates Mac Explorer in /Applications.
# Automatically detects existing installs, terminates any running instance safely,
# and installs the latest packaged app bundle or native PKG installer.
#
# Usage:
#   ./scripts/install.sh [osx-arm64|osx-x64] [--pkg|--user] [--rebuild]
#
# Options:
#   osx-arm64 | osx-x64  Target architecture (default: osx-arm64)
#   --pkg                Install via native macOS installer package (.pkg)
#   --user               Install to ~/Applications instead of /Applications
#   --rebuild            Repackage current sources instead of reusing artifacts

set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd -- "$SCRIPT_DIR/.." && pwd)"
source "$SCRIPT_DIR/lib/macos.sh"

USE_PKG=false
USER_INSTALL=false
REBUILD=false
RID=""

for arg in "$@"; do
  case "$arg" in
    --pkg)
      USE_PKG=true
      ;;
    --user)
      USER_INSTALL=true
      ;;
    osx-arm64|osx-x64)
      [ -z "$RID" ] || { echo "Error: Specify only one architecture." >&2; exit 2; }
      RID="$arg"
      ;;
    --rebuild) REBUILD=true ;;
    --help|-h)
      echo "Usage: $0 [osx-arm64|osx-x64] [--pkg|--user] [--rebuild]"
      echo "Existing artifacts are reused unless --rebuild is specified."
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

package_app() {
  echo "Packaging Mac Explorer for $RID..."
  "$SCRIPT_DIR/package.sh" "$RID" --pkg-only
}

if [ "$REBUILD" = true ] || [ ! -d "$APP_PATH" ]; then package_app; fi
NEW_VERSION="$(bundle_version "$APP_PATH")"

if [ "$USE_PKG" = true ]; then
  PKG_PATH="$PROJECT_ROOT/artifacts/MacExplorer-$NEW_VERSION-${RID#osx-}.pkg"
  if [ ! -s "$PKG_PATH" ]; then
    package_app
    NEW_VERSION="$(bundle_version "$APP_PATH")"
    PKG_PATH="$PROJECT_ROOT/artifacts/MacExplorer-$NEW_VERSION-${RID#osx-}.pkg"
  fi
  [ -s "$PKG_PATH" ] || { echo "Error: Missing PKG $PKG_PATH." >&2; exit 1; }
  require_tool installer
  echo "Installing $PKG_PATH via macOS Installer..."
  if [ "$EUID" -eq 0 ]; then
    installer -pkg "$PKG_PATH" -target /
  else
    require_tool sudo
    sudo installer -pkg "$PKG_PATH" -target /
  fi
else
  for tool in ditto ps xattr; do require_tool "$tool"; done
  INSTALL_DIR="/Applications"
  if [ "$USER_INSTALL" = true ]; then INSTALL_DIR="$HOME/Applications"; fi
  TARGET="$INSTALL_DIR/$APP_NAME"
  if [ -L "$TARGET" ]; then
    echo "Error: Refusing to replace symbolic link $TARGET." >&2
    exit 1
  fi
  if [ -e "$TARGET" ] && [ ! -d "$TARGET" ]; then
    echo "Error: Refusing to replace non-directory $TARGET." >&2
    exit 1
  fi
  mkdir -p "$INSTALL_DIR"
  WORK_DIR="$(mktemp -d "$INSTALL_DIR/.MacExplorer-install.XXXXXX")"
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
    echo "Replacing existing installation at $TARGET with version $NEW_VERSION..."
    # Record rollback state before renaming to handle an interruption immediately afterward.
    BACKED_UP=true
    if ! mv "$TARGET" "$BACKUP"; then
      BACKED_UP=false
      exit 1
    fi
  fi
  mv "$STAGED" "$TARGET"
  COMMITTED=true
  register_application "$TARGET"
  echo "Installed MacExplorer $NEW_VERSION at $TARGET."
fi

echo "Installation complete. Launch with: open -a MacExplorer"
