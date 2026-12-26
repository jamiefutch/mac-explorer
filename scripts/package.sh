#!/usr/bin/env bash
# Usage: ./scripts/package.sh [osx-arm64|osx-x64] [--pkg-only|--dmg-only]
#
# Set MACOS_SIGN_IDENTITY to sign with a Developer ID, and MACOS_NOTARY_PROFILE
# to notarize as well. Without an identity the bundle gets an ad-hoc signature.
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd -- "$SCRIPT_DIR/.." && pwd)"
source "$SCRIPT_DIR/lib/macos.sh"

RID=""
FORMAT="both"
for arg in "$@"; do
  case "$arg" in
    osx-arm64|osx-x64)
      [ -z "$RID" ] || { echo "Error: Specify only one architecture." >&2; exit 2; }
      RID="$arg"
      ;;
    --pkg-only|--dmg-only)
      [ "$FORMAT" = both ] || { echo "Error: Specify only one package format." >&2; exit 2; }
      FORMAT="${arg#--}"
      ;;
    --help|-h)
      echo "Usage: $0 [osx-arm64|osx-x64] [--pkg-only|--dmg-only]"
      exit 0
      ;;
    *) echo "Error: Unknown argument '$arg'." >&2; exit 2 ;;
  esac
done
RID="${RID:-osx-arm64}"

for tool in dotnet codesign ditto; do require_tool "$tool"; done
if [ "$FORMAT" != dmg-only ]; then require_tool pkgbuild; fi
if [ "$FORMAT" != pkg-only ]; then require_tool create-dmg; require_tool hdiutil; fi
APP_PROJECT="$PROJECT_ROOT/src/MacExplorer/MacExplorer.csproj"
ASSETS="$PROJECT_ROOT/src/MacExplorer/Assets"
[ -f "$APP_PROJECT" ] || { echo "Error: Missing project $APP_PROJECT." >&2; exit 1; }
[ -f "$ASSETS/MacExplorer.icns" ] || { echo "Error: Missing icon $ASSETS/MacExplorer.icns." >&2; exit 1; }

export DOTNET_CLI_HOME="${DOTNET_CLI_HOME:-$HOME}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export AVALONIA_TELEMETRY_OPTOUT=1
export AVALONIA_DISABLE_TELEMETRY=1

VERSION="$(project_version "$APP_PROJECT")"
BUNDLE_ID="com.macexplorer.app"
APP_NAME="MacExplorer.app"
ARTIFACTS="$PROJECT_ROOT/artifacts"
PUBLISH_DIR="$ARTIFACTS/publish/$RID"
mkdir -p "$PUBLISH_DIR"
# Everything is generated here first, so a failure leaves earlier artifacts alone.
WORK_DIR="$(mktemp -d "$PUBLISH_DIR/.package.XXXXXX")"
BACKUP="$WORK_DIR/previous.app"
BACKED_UP=false
COMMITTED=false
cleanup() {
  local status=$?
  trap - EXIT
  if [ "$BACKED_UP" = true ] && [ "$COMMITTED" = false ]; then
    if [ -e "$PUBLISH_DIR/$APP_NAME" ] || ! mv "$BACKUP" "$PUBLISH_DIR/$APP_NAME"; then
      echo "Error: Bundle rollback failed; previous bundle retained at $BACKUP." >&2
      exit 1
    fi
  fi
  rm -rf "$WORK_DIR"
  exit "$status"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
RAW_DIR="$WORK_DIR/raw"
DMG_NAME="MacExplorer-$VERSION-${RID#osx-}.dmg"
PKG_NAME="MacExplorer-$VERSION-${RID#osx-}.pkg"

echo "Packaging Mac Explorer $VERSION for $RID..."
dotnet publish "$APP_PROJECT" \
  --configuration Release \
  --runtime "$RID" \
  --self-contained true \
  --output "$RAW_DIR"

echo "Assembling $APP_NAME..."
BUNDLE="$WORK_DIR/$APP_NAME"
MACOS_DIR="$BUNDLE/Contents/MacOS"
RES_DIR="$BUNDLE/Contents/Resources"
mkdir -p "$MACOS_DIR" "$RES_DIR"
ditto "$RAW_DIR" "$MACOS_DIR"
find "$MACOS_DIR" -name '*.pdb' -type f -delete
cp "$PROJECT_ROOT/THIRD-PARTY-NOTICES.md" "$RES_DIR/"
cp -R "$PROJECT_ROOT/third-party-licenses" "$RES_DIR/"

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

if [ ! -f "$ASSETS/Assets.car" ] && [ -x "$SCRIPT_DIR/build-icons.sh" ] && command -v actool >/dev/null 2>&1; then
  echo "Generating macOS icon assets..."
  "$SCRIPT_DIR/build-icons.sh" || echo "Warning: build-icons.sh failed; continuing with MacExplorer.icns." >&2
fi
cp "$ASSETS/MacExplorer.icns" "$RES_DIR/MacExplorer.icns"
if [ -f "$ASSETS/Assets.car" ]; then
  cp "$ASSETS/Assets.car" "$RES_DIR/Assets.car"
else
  echo "Note: Assets.car not found; the bundle uses MacExplorer.icns."
fi

find "$BUNDLE" \( -name .DS_Store -o -name '._*' \) -type f -delete
bundle_version "$BUNDLE" >/dev/null

if [ -n "${MACOS_SIGN_IDENTITY:-}" ] && [ "$MACOS_SIGN_IDENTITY" != "-" ]; then
  echo "Signing with identity: $MACOS_SIGN_IDENTITY"
  ENTITLEMENTS="$WORK_DIR/MacExplorer.entitlements"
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
else
  echo "Signing (ad-hoc)..."
  codesign --force --deep --sign - "$BUNDLE"
fi
codesign --verify --deep --strict --verbose=2 "$BUNDLE"

if [ -n "${MACOS_SIGN_IDENTITY:-}" ] && [ "$MACOS_SIGN_IDENTITY" != "-" ] && [ -n "${MACOS_NOTARY_PROFILE:-}" ]; then
  echo "Notarizing app bundle..."
  ditto -c -k --keepParent "$BUNDLE" "$WORK_DIR/notarize.zip"
  xcrun notarytool submit "$WORK_DIR/notarize.zip" --keychain-profile "$MACOS_NOTARY_PROFILE" --wait
  xcrun stapler staple "$BUNDLE"
  xcrun stapler validate "$BUNDLE"
fi

if [ "$FORMAT" != dmg-only ]; then
  echo "Creating PKG installer..."
  PKG_ROOT="$WORK_DIR/pkg-root"
  PKG_SCRIPTS="$WORK_DIR/pkg-scripts"
  mkdir -p "$PKG_ROOT/Applications" "$PKG_SCRIPTS"
  ditto "$BUNDLE" "$PKG_ROOT/Applications/$APP_NAME"
  # Installer passes the target volume as the third argument.
  {
    printf '#!/usr/bin/env bash\nset -euo pipefail\n'
    cat "$SCRIPT_DIR/lib/macos.sh"
    cat <<'PREINSTALL'
volume="${3%/}"
for application in "$volume/Applications/MacExplorer.app" "$volume"/Users/*/Applications/MacExplorer.app; do
  stop_application "$application"
  remove_application "$application"
done
PREINSTALL
  } > "$PKG_SCRIPTS/preinstall"
  {
    printf '#!/usr/bin/env bash\nset -euo pipefail\n'
    cat "$SCRIPT_DIR/lib/macos.sh"
    printf '\nregister_application "${3%%/}/Applications/MacExplorer.app"\n'
  } > "$PKG_SCRIPTS/postinstall"
  chmod +x "$PKG_SCRIPTS/preinstall" "$PKG_SCRIPTS/postinstall"
  pkgbuild \
    --root "$PKG_ROOT" \
    --scripts "$PKG_SCRIPTS" \
    --identifier "$BUNDLE_ID" \
    --version "$VERSION" \
    --install-location "/" \
    "$WORK_DIR/$PKG_NAME"
  [ -s "$WORK_DIR/$PKG_NAME" ] || { echo "Error: PKG was not created." >&2; exit 1; }
fi

if [ "$FORMAT" != pkg-only ]; then
  STAGING_DIR="$WORK_DIR/dmg-staging"
  mkdir -p "$STAGING_DIR"
  ditto "$BUNDLE" "$STAGING_DIR/$APP_NAME"
  echo "Creating DMG..."
  create-dmg \
    --volname "Mac Explorer" \
    --window-size 640 400 \
    --icon "$APP_NAME" 170 190 \
    --app-drop-link 470 190 \
    --hide-extension "$APP_NAME" \
    "$WORK_DIR/$DMG_NAME" \
    "$STAGING_DIR"
  [ -s "$WORK_DIR/$DMG_NAME" ] || { echo "Error: DMG was not created." >&2; exit 1; }
fi

# Publish only after every requested format has been generated.
if [ -e "$PUBLISH_DIR/$APP_NAME" ]; then
  BACKED_UP=true
  if ! mv "$PUBLISH_DIR/$APP_NAME" "$BACKUP"; then
    BACKED_UP=false
    exit 1
  fi
fi
mv "$BUNDLE" "$PUBLISH_DIR/$APP_NAME"
COMMITTED=true
if [ "$FORMAT" != dmg-only ]; then mv "$WORK_DIR/$PKG_NAME" "$ARTIFACTS/$PKG_NAME"; fi
if [ "$FORMAT" != pkg-only ]; then mv "$WORK_DIR/$DMG_NAME" "$ARTIFACTS/$DMG_NAME"; fi

echo "Packaged Mac Explorer $VERSION for $RID:"
if [ "$FORMAT" != dmg-only ]; then echo "  PKG: $ARTIFACTS/$PKG_NAME"; fi
if [ "$FORMAT" != pkg-only ]; then echo "  DMG: $ARTIFACTS/$DMG_NAME"; fi
echo "Install with: ./scripts/install.sh $RID --reuse"
