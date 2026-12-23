#!/bin/bash

# Mac Explorer Packaging Script
# Builds a release .app bundle and wraps it in a DMG installer
# with an "Applications" alias so users can drag-and-drop to install.
#
# Usage: ./scripts/package.sh [osx-arm64|osx-x64] [--pkg-only] [--dmg-only]

set -e

export DOTNET_CLI_HOME="${DOTNET_CLI_HOME:-$HOME}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export AVALONIA_TELEMETRY_OPTOUT=1
export AVALONIA_DISABLE_TELEMETRY=1

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(dirname "$SCRIPT_DIR")"
cd "$PROJECT_ROOT"

PKG_ONLY=false
DMG_ONLY=false
RID=""

for arg in "$@"; do
  case "$arg" in
    --pkg-only)
      PKG_ONLY=true
      ;;
    --dmg-only)
      DMG_ONLY=true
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
VERSION="$(grep -o '<Version>[^<]*</Version>' "$APP_CSPROJ" | head -n1 | sed -e 's|<Version>||' -e 's|</Version>||' | tr -d '[:space:]')"
if [ -z "$VERSION" ]; then
  echo "Error: Could not determine <Version> from $APP_CSPROJ" >&2
  exit 1
fi
BUNDLE_ID="com.macexplorer.app"
RAW_DIR="artifacts/publish/$RID/raw"
PUBLISH_DIR="artifacts/publish/$RID"
STAGING_DIR="artifacts/dmg-staging"
PKG_STAGING="artifacts/pkg-staging"
APP_NAME="MacExplorer.app"
DMG_NAME="MacExplorer-$VERSION-$(echo "$RID" | sed 's/osx-//').dmg"
PKG_NAME="MacExplorer-$VERSION-$(echo "$RID" | sed 's/osx-//').pkg"
ICON="src/MacExplorer/Assets/MacExplorer.icns"
ASSETS_CAR="src/MacExplorer/Assets/Assets.car"

echo "Packaging Mac Explorer $VERSION for $RID..."

# Clean previous outputs
rm -rf "$PUBLISH_DIR" "$STAGING_DIR" "$PKG_STAGING"
mkdir -p "$RAW_DIR" "$STAGING_DIR" artifacts

# Publish self-contained release
echo "Publishing..."
dotnet publish src/MacExplorer/MacExplorer.csproj \
  --configuration Release \
  --runtime "$RID" \
  --self-contained true \
  --output "$RAW_DIR"

# Assemble the .app bundle
echo "Assembling $APP_NAME..."
BUNDLE="$PUBLISH_DIR/$APP_NAME"
MACOS_DIR="$BUNDLE/Contents/MacOS"
RES_DIR="$BUNDLE/Contents/Resources"
mkdir -p "$MACOS_DIR" "$RES_DIR"
cp "$PROJECT_ROOT/THIRD-PARTY-NOTICES.md" "$RES_DIR/"
cp -R "$PROJECT_ROOT/third-party-licenses" "$RES_DIR/"

# Everything in the publish output goes beside the executable (standard for
# self-contained .NET bundles); strip symbols to slim the bundle.
cp -R "$RAW_DIR/"* "$MACOS_DIR/"
rm -f "$MACOS_DIR"/*.pdb
rm -rf "$RAW_DIR"

cat > "$BUNDLE/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key>
  <string>Mac Explorer</string>
  <key>CFBundleDisplayName</key>
  <string>Mac Explorer</string>
  <key>CFBundleIdentifier</key>
  <string>$BUNDLE_ID</string>
  <key>CFBundleVersion</key>
  <string>$VERSION</string>
  <key>CFBundleShortVersionString</key>
  <string>$VERSION</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleExecutable</key>
  <string>MacExplorer</string>
  <key>CFBundleIconFile</key>
  <string>MacExplorer</string>
  <key>CFBundleIconName</key>
  <string>MacExplorer</string>
  <key>LSMinimumSystemVersion</key>
  <string>14.0</string>
  <key>NSHighResolutionCapable</key>
  <true/>
</dict>
</plist>
PLIST

if [ ! -f "$ASSETS_CAR" ] && [ -x "$SCRIPT_DIR/build-icons.sh" ] && command -v actool >/dev/null 2>&1; then
  echo "Generating macOS icon assets..."
  "$SCRIPT_DIR/build-icons.sh" || echo "Warning: build-icons.sh failed; continuing with existing .icns."
fi

cp "$ICON" "$RES_DIR/MacExplorer.icns"
if [ -f "$ASSETS_CAR" ]; then
  cp "$ASSETS_CAR" "$RES_DIR/Assets.car"
else
  echo "Note: $ASSETS_CAR not found; bundle will fall back to MacExplorer.icns."
fi

# Clean up any metadata/AppleDouble files before signing
find "$BUNDLE" -name ".DS_Store" -delete 2>/dev/null || true
find "$BUNDLE" -name "._*" -delete 2>/dev/null || true

# Signing: use a Developer ID identity when MACOS_SIGN_IDENTITY is set,
# otherwise fall back to ad-hoc signing (required on Apple Silicon locally).
# For notarization also set MACOS_NOTARY_PROFILE to a notarytool keychain profile.
if [ -n "${MACOS_SIGN_IDENTITY:-}" ] && [ "$MACOS_SIGN_IDENTITY" != "-" ]; then
  echo "Signing with identity: $MACOS_SIGN_IDENTITY"
  ENTITLEMENTS="$PUBLISH_DIR/MacExplorer.entitlements"
  cat > "$ENTITLEMENTS" <<'ENTITLEMENTS_PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>com.apple.security.cs.allow-jit</key>
  <true/>
  <key>com.apple.security.cs.allow-unsigned-executable-memory</key>
  <true/>
  <key>com.apple.security.cs.disable-library-validation</key>
  <true/>
</dict>
</plist>
ENTITLEMENTS_PLIST
  codesign --force --deep --options runtime --entitlements "$ENTITLEMENTS" --sign "$MACOS_SIGN_IDENTITY" "$BUNDLE"
  codesign --verify --deep --strict --verbose=2 "$BUNDLE"

  if [ -n "${MACOS_NOTARY_PROFILE:-}" ]; then
    echo "Notarizing app bundle..."
    NOTARY_ZIP="$PUBLISH_DIR/MacExplorer-notarize.zip"
    rm -f "$NOTARY_ZIP"
    ditto -c -k --keepParent "$BUNDLE" "$NOTARY_ZIP"
    xcrun notarytool submit "$NOTARY_ZIP" --keychain-profile "$MACOS_NOTARY_PROFILE" --wait
    xcrun stapler staple "$BUNDLE"
    xcrun stapler validate "$BUNDLE"
    spctl -a -vv --type execute "$BUNDLE" || true
    rm -f "$NOTARY_ZIP"
  else
    echo "Note: MACOS_NOTARY_PROFILE not set; skipping notarization."
  fi
else
  echo "Signing (ad-hoc)..."
  codesign --force --deep --sign - "$BUNDLE"
  codesign --verify --deep --strict --verbose=2 "$BUNDLE"
fi

# Build native macOS installer package (.pkg) that installs or updates in-place
if [ "$DMG_ONLY" != true ]; then
  echo "Creating PKG installer..."
  PKG_ROOT="$PKG_STAGING/root"
  PKG_SCRIPTS="$PKG_STAGING/scripts"

  rm -rf "$PKG_STAGING"
  mkdir -p "$PKG_ROOT/Applications" "$PKG_SCRIPTS"
  cp -R "$BUNDLE" "$PKG_ROOT/Applications/"

  # Preinstall script: gracefully quit any running instance and remove existing
  # MacExplorer bundles before the new one is installed, so upgrades are clean
  # and no duplicate copies remain in user Applications folders.
  cat > "$PKG_SCRIPTS/preinstall" <<'PREINSTALL'
#!/bin/bash
if pgrep -x "MacExplorer" >/dev/null 2>&1; then
  echo "Closing running MacExplorer instance for upgrade..."
  pkill -x "MacExplorer" 2>/dev/null || true
  for i in {1..10}; do
    if ! pgrep -x "MacExplorer" >/dev/null 2>&1; then
      break
    fi
    sleep 0.5
  done
  if pgrep -x "MacExplorer" >/dev/null 2>&1; then
    pkill -9 -x "MacExplorer" 2>/dev/null || true
  fi
fi

LSREGISTER="/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister"
remove_bundle() {
  target="$1"
  if [ -e "$target" ] || [ -L "$target" ]; then
    echo "Removing existing installation: $target"
    "$LSREGISTER" -u "$target" 2>/dev/null || true
    rm -rf "$target" 2>/dev/null || true
  fi
}

remove_bundle "/Applications/MacExplorer.app"
for user_home in /Users/*; do
  [ -d "$user_home" ] || continue
  remove_bundle "$user_home/Applications/MacExplorer.app"
done
exit 0
PREINSTALL
  chmod +x "$PKG_SCRIPTS/preinstall"

  # Postinstall script: clear quarantine and register with LaunchServices
  cat > "$PKG_SCRIPTS/postinstall" <<'POSTINSTALL'
#!/bin/bash
TARGET="/Applications/MacExplorer.app"
if [ -d "$TARGET" ]; then
  xattr -dr com.apple.quarantine "$TARGET" 2>/dev/null || true
  /System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister -f "$TARGET" 2>/dev/null || true
fi
exit 0
POSTINSTALL
  chmod +x "$PKG_SCRIPTS/postinstall"

  rm -f "artifacts/$PKG_NAME"
  pkgbuild \
    --root "$PKG_ROOT" \
    --scripts "$PKG_SCRIPTS" \
    --identifier "$BUNDLE_ID" \
    --version "$VERSION" \
    --install-location "/" \
    "artifacts/$PKG_NAME" 2> >(grep -v "write: Permission denied" >&2)

  rm -rf "$PKG_STAGING"
fi

DMG_CREATED=false
if [ "$PKG_ONLY" != true ]; then
  # Stage the DMG contents. create-dmg adds the /Applications drop-link itself
  # via --app-drop-link, so no symlink is pre-created here.
  cp -R "$BUNDLE" "$STAGING_DIR/"

  # Create the DMG
  echo "Creating DMG..."
  rm -f "artifacts/$DMG_NAME"
  if create-dmg \
    --volname "Mac Explorer" \
    --window-size 640 400 \
    --icon "$APP_NAME" 170 190 \
    --app-drop-link 470 190 \
    --hide-extension "$APP_NAME" \
    "artifacts/$DMG_NAME" \
    "$STAGING_DIR" 2>/dev/null; then
    DMG_CREATED=true
  else
    echo "Note: create-dmg skipped or restricted (hdiutil virtual disk operations require unsandboxed execution)."
    rm -f artifacts/rw.*.dmg
  fi

  rm -rf "$STAGING_DIR"
fi

echo ""
echo "Done! Packaged Mac Explorer $VERSION for $RID:"
if [ "$DMG_ONLY" != true ] && [ -f "artifacts/$PKG_NAME" ]; then
  echo "  - PKG installer (installs/updates in-place): artifacts/$PKG_NAME"
fi
if [ "$PKG_ONLY" != true ] && [ "$DMG_CREATED" = true ]; then
  echo "  - DMG installer (drag-and-drop):           artifacts/$DMG_NAME"
fi
echo ""
echo "To install or update:"
echo "  - Open artifacts/$PKG_NAME to install or upgrade via macOS Installer"
echo "  - Or run: ./scripts/install.sh $RID"
