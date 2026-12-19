#!/usr/bin/env bash
set -euo pipefail

# Build macOS application icon assets:
#   - src/MacExplorer/Assets/AppIcon/MacExplorer.icon/Assets/folder-glyph.png
#   - src/MacExplorer/Assets/AppIcon/master-1024.png
#   - src/MacExplorer/Assets/Assets.car (macOS 26/27 Liquid Glass / Dark / Tinted)
#   - src/MacExplorer/Assets/MacExplorer.icns (macOS 14-15 HIG 824px grid)
#   - src/MacExplorer/Assets/ExplorerIcon.png (512x512 Avalonia window icon)

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd -- "$SCRIPT_DIR/.." && pwd)"
ASSETS_DIR="$PROJECT_ROOT/src/MacExplorer/Assets"
ICON_BUNDLE="$ASSETS_DIR/AppIcon/MacExplorer.icon"
MASTER_PNG="$ASSETS_DIR/AppIcon/master-1024.png"

cd "$PROJECT_ROOT"

echo "Generating layered 1024x1024 icon artwork..."
python3 "$SCRIPT_DIR/generate-icon-layers.py"

TMP_DIR="$(mktemp -d /tmp/macexplorer-icons.XXXXXX)"
trap 'rm -rf "$TMP_DIR"' EXIT

# 1. Build HIG-compliant multi-resolution MacExplorer.icns
ICONSET="$TMP_DIR/MacExplorer.iconset"
mkdir -p "$ICONSET"
for spec in \
  "16:icon_16x16.png" \
  "32:icon_16x16@2x.png" \
  "32:icon_32x32.png" \
  "64:icon_32x32@2x.png" \
  "128:icon_128x128.png" \
  "256:icon_128x128@2x.png" \
  "256:icon_256x256.png" \
  "512:icon_256x256@2x.png" \
  "512:icon_512x512.png" \
  "1024:icon_512x512@2x.png"
do
  px="${spec%%:*}"
  name="${spec##*:}"
  sips -s format png -z "$px" "$px" "$MASTER_PNG" --out "$ICONSET/$name" >/dev/null
done

iconutil --convert icns "$ICONSET" --output "$ASSETS_DIR/MacExplorer.icns"
echo "Generated $ASSETS_DIR/MacExplorer.icns"

# 2. Generate crisp 512x512 ExplorerIcon.png for Avalonia window icons
sips -z 512 512 "$MASTER_PNG" --out "$ASSETS_DIR/ExplorerIcon.png" >/dev/null
echo "Generated $ASSETS_DIR/ExplorerIcon.png (512x512)"

# 3. Compile MacExplorer.icon -> Assets.car via Xcode actool (if available)
if command -v xcrun >/dev/null 2>&1 && xcrun --find actool >/dev/null 2>&1; then
  PARTIAL_PLIST="$TMP_DIR/MacExplorer-icon-info.plist"
  echo "Compiling Assets.car with actool..."
  xcrun actool "$ICON_BUNDLE" \
    --compile "$ASSETS_DIR" \
    --platform macosx \
    --minimum-deployment-target 14.0 \
    --app-icon MacExplorer \
    --output-partial-info-plist "$PARTIAL_PLIST"
  echo "Generated $ASSETS_DIR/Assets.car"
else
  echo "Note: actool not found; skipping Assets.car compilation."
fi
