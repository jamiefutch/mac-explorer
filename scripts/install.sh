#!/bin/bash

# Installs or updates Mac Explorer in /Applications.
# Automatically detects existing installs, terminates any running instance safely,
# and installs the latest packaged app bundle or native PKG installer.
#
# Usage:
#   ./scripts/install.sh [osx-arm64|osx-x64] [--pkg] [--user]
#
# Options:
#   osx-arm64 | osx-x64  Target architecture (default: osx-arm64)
#   --pkg                Install via native macOS installer package (.pkg)
#   --user               Install to ~/Applications instead of /Applications

set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(dirname "$SCRIPT_DIR")"
cd "$PROJECT_ROOT"

USE_PKG=false
USER_INSTALL=false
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
      RID="$arg"
      ;;
    *)
      if [ -z "$RID" ]; then
        RID="$arg"
      fi
      ;;
  esac
done

RID="${RID:-osx-arm64}"
# Single source of truth for the app version: the csproj <Version> element.
APP_CSPROJ="src/MacExplorer/MacExplorer.csproj"
CSPROJ_VERSION="$(grep -o '<Version>[^<]*</Version>' "$APP_CSPROJ" | head -n1 | sed -e 's|<Version>||' -e 's|</Version>||' | tr -d '[:space:]')"
APP_NAME="MacExplorer.app"
APP_PATH="artifacts/publish/$RID/$APP_NAME"

if [ "$USER_INSTALL" = true ]; then
  INSTALL_DIR="$HOME/Applications"
else
  INSTALL_DIR="/Applications"
fi
TARGET="$INSTALL_DIR/$APP_NAME"

# Always publish a fresh bundle before install/update. Reusing an existing
# artifact can otherwise leave an older application in /Applications.
echo "Building the latest MacExplorer bundle..."
./scripts/package.sh "$RID" --pkg-only

if [ ! -d "$APP_PATH" ]; then
  echo "Error: Failed to find or assemble $APP_PATH."
  exit 1
fi

NEW_VERSION=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$APP_PATH/Contents/Info.plist" 2>/dev/null || echo "${CSPROJ_VERSION:-unknown}")

# Stop running instance if open
if pgrep -x "MacExplorer" >/dev/null 2>&1; then
  echo "MacExplorer is currently running."
  echo "Closing running instance to allow install/update..."
  pkill -x "MacExplorer" 2>/dev/null || true
  for i in {1..10}; do
    if ! pgrep -x "MacExplorer" >/dev/null 2>&1; then
      break
    fi
    sleep 0.5
  done
  if pgrep -x "MacExplorer" >/dev/null 2>&1; then
    echo "Force terminating running MacExplorer instance..."
    pkill -9 -x "MacExplorer" 2>/dev/null || true
    sleep 0.5
  fi
fi

# Remove stale copies of the app from the other standard Applications folder so
# only one installation remains. User settings/themes are intentionally kept.
remove_stale_copy() {
  local candidate="$1"
  local keep="$2"
  [ "$candidate" = "$keep" ] && return 0
  if [ -e "$candidate" ] || [ -L "$candidate" ]; then
    if rm -rf "$candidate" 2>/dev/null; then
      echo "Removed existing installation: $candidate"
    else
      echo "Warning: unable to remove existing installation at $candidate (permission denied?)."
    fi
  fi
}

if [ "$USE_PKG" = true ]; then
  if [ "$USER_INSTALL" = true ]; then
    echo "Error: --pkg installs to /Applications and cannot be combined with --user."
    exit 1
  fi

  ARCH_SUFFIX="$(echo "$RID" | sed 's/osx-//')"
  PKG_PATH="artifacts/MacExplorer-$NEW_VERSION-$ARCH_SUFFIX.pkg"
  echo "Installing via macOS Installer package: $PKG_PATH ..."
  sudo installer -pkg "$PKG_PATH" -target /
else
  remove_stale_copy "/Applications/$APP_NAME" "$TARGET"
  remove_stale_copy "$HOME/Applications/$APP_NAME" "$TARGET"
  if ! mkdir -p "$INSTALL_DIR" 2>/dev/null; then
    echo "Error: Unable to access $INSTALL_DIR."
    echo "Try running with sudo (e.g. sudo ./scripts/install.sh $RID) or use --user (install to ~/Applications)."
    exit 1
  fi

  if [ -d "$TARGET" ]; then
    OLD_VERSION=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$TARGET/Contents/Info.plist" 2>/dev/null || echo "unknown")
    echo "Existing installation detected at $TARGET (version: $OLD_VERSION)."
    echo "Updating to version $NEW_VERSION ..."

    # Stage beside the target, then replace it while keeping a rollback copy.
    TMP_TARGET="$INSTALL_DIR/.${APP_NAME}.install.tmp.$$"
    BACKUP_TARGET="$INSTALL_DIR/.${APP_NAME}.backup.$$"
    rm -rf "$TMP_TARGET" "$BACKUP_TARGET"
    trap 'rm -rf "$TMP_TARGET"' EXIT

    if ! ditto "$APP_PATH" "$TMP_TARGET" 2>/dev/null; then
      rm -rf "$TMP_TARGET"
      echo "Error: Unable to write to $INSTALL_DIR."
      echo "Try running with sudo (e.g. sudo ./scripts/install.sh $RID) or use --user (install to ~/Applications)."
      exit 1
    fi

    if ! mv "$TARGET" "$BACKUP_TARGET"; then
      rm -rf "$TMP_TARGET"
      echo "Error: Unable to move the existing installation out of the way."
      exit 1
    fi

    if ! mv "$TMP_TARGET" "$TARGET"; then
      echo "Error: Unable to replace $TARGET. Restoring the existing installation..."
      if ! mv "$BACKUP_TARGET" "$TARGET"; then
        echo "Critical error: The existing installation could not be restored from $BACKUP_TARGET."
      fi
      exit 1
    fi

    rm -rf "$BACKUP_TARGET"
    trap - EXIT
    echo "Successfully updated MacExplorer ($OLD_VERSION -> $NEW_VERSION)."
  else
    echo "Performing fresh install of MacExplorer $NEW_VERSION to $TARGET ..."
    if ! ditto "$APP_PATH" "$TARGET" 2>/dev/null; then
      echo "Error: Unable to write to $INSTALL_DIR."
      echo "Try running with sudo (e.g. sudo ./scripts/install.sh $RID) or use --user (install to ~/Applications)."
      exit 1
    fi
    echo "Successfully installed MacExplorer."
  fi

  # Clear quarantine attribute
  xattr -dr com.apple.quarantine "$TARGET" 2>/dev/null || true

  # Refresh LaunchServices database
  /System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister -f "$TARGET" 2>/dev/null || true
fi

echo ""
echo "Installation complete!"
echo "Launch with: open -a MacExplorer"
