#!/usr/bin/env bash
# Assembles "AI Copyright Reproducibility.app" from a GUI publish directory.
# macOS only (uses sips, iconutil, codesign). Used by install-macos.sh and CI.
#
#   Usage:   scripts/package-macos-app.sh <gui_publish_dir> <output_dir>
#
# Writes <output_dir>/AI Copyright Reproducibility.app (replacing any existing).
set -euo pipefail

repo="$(cd "$(dirname "$0")/.." && pwd)"
publish="${1:?usage: package-macos-app.sh <gui_publish_dir> <output_dir>}"
out="${2:?usage: package-macos-app.sh <gui_publish_dir> <output_dir>}"
app="$out/AI Copyright Reproducibility.app"

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

# Build icon.icns from the committed 512px PNG using the OS-native tools.
iconset="$tmp/aicr.iconset"
mkdir -p "$iconset"
src_png="$repo/src/gui/Assets/icon.png"
for s in 16 32 64 128 256; do
  sips -z "$s" "$s" "$src_png" --out "$iconset/icon_${s}x${s}.png" >/dev/null
  sips -z "$((s*2))" "$((s*2))" "$src_png" --out "$iconset/icon_${s}x${s}@2x.png" >/dev/null
done
cp "$src_png" "$iconset/icon_512x512.png"
iconutil -c icns "$iconset" -o "$tmp/icon.icns"

rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp -R "$publish"/. "$app/Contents/MacOS/"
cp "$tmp/icon.icns" "$app/Contents/Resources/icon.icns"

version="$(grep -oE '<Version>[^<]+' "$repo/src/gui/AICopyrightReproducibility.Gui.csproj" | cut -d'>' -f2)"
cat > "$app/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key>               <string>AI Copyright Reproducibility</string>
  <key>CFBundleDisplayName</key>        <string>AI Copyright Reproducibility</string>
  <key>CFBundleIdentifier</key>         <string>com.tauheed-elahee.aicr</string>
  <key>CFBundleExecutable</key>         <string>aicr-gui</string>
  <key>CFBundleIconFile</key>           <string>icon.icns</string>
  <key>CFBundleShortVersionString</key> <string>${version:-0.0.0}</string>
  <key>CFBundleVersion</key>            <string>${version:-0.0.0}</string>
  <key>NSHumanReadableCopyright</key>   <string>© 2026 Tauheed Elahee</string>
  <key>CFBundlePackageType</key>        <string>APPL</string>
  <key>NSHighResolutionCapable</key>    <true/>
  <!-- Must match the .NET 10 runtime floor (macOS 14); a lower value lets the
       app launch on unsupported macOS and crash instead of showing the OS's
       "requires macOS 14.0 or later" dialog. -->
  <key>LSMinimumSystemVersion</key>     <string>14.0</string>
</dict>
</plist>
EOF

# Ad-hoc signature: Apple Silicon refuses to launch unsigned binaries at all.
codesign --force --deep -s - "$app"

echo "Built: $app"
