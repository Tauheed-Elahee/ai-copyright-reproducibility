#!/usr/bin/env bash
# Builds and installs aicr (CLI) and the "AI Copyright Reproducibility.app"
# bundle for the current user. No admin required. Requires the .NET 10 SDK.
#
#   Usage:   scripts/install-macos.sh [--uninstall]
#
# Installs to:
#   ~/Applications/AI Copyright Reproducibility.app    GUI bundle
#   ~/.local/share/aicr/cli                            CLI publish output
#   ~/.local/bin/aicr                                  CLI launcher (symlink)
set -euo pipefail

repo="$(cd "$(dirname "$0")/.." && pwd)"
app="$HOME/Applications/AI Copyright Reproducibility.app"
cli_dir="$HOME/.local/share/aicr/cli"
bin="$HOME/.local/bin"

if [[ "${1:-}" == "--uninstall" ]]; then
  rm -rf "$app" "$cli_dir"
  rm -f "$bin/aicr"
  echo "aicr uninstalled."
  exit 0
fi

case "$(uname -m)" in
  arm64)  rid=osx-arm64 ;;
  x86_64) rid=osx-x64 ;;
  *) echo "Unsupported architecture: $(uname -m)" >&2; exit 1 ;;
esac

echo "Publishing self-contained builds for $rid (this may take a minute)..."
dotnet publish "$repo/src/cli/AICopyrightReproducibility.csproj" \
  -c Release -r "$rid" --self-contained -o "$cli_dir"
gui_out="$(mktemp -d)"
trap 'rm -rf "$gui_out"' EXIT
dotnet publish "$repo/src/gui/AICopyrightReproducibility.Gui.csproj" \
  -c Release -r "$rid" --self-contained -o "$gui_out"

# Build icon.icns from the committed 512px PNG using the OS-native tools.
iconset="$gui_out/aicr.iconset"
mkdir -p "$iconset"
src_png="$repo/src/gui/Assets/icon.png"
for s in 16 32 64 128 256; do
  sips -z "$s" "$s" "$src_png" --out "$iconset/icon_${s}x${s}.png" >/dev/null
  sips -z "$((s*2))" "$((s*2))" "$src_png" --out "$iconset/icon_${s}x${s}@2x.png" >/dev/null
done
cp "$src_png" "$iconset/icon_512x512.png"
iconutil -c icns "$iconset" -o "$gui_out/icon.icns"

# Assemble the .app bundle.
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp -R "$gui_out"/. "$app/Contents/MacOS/"
rm -rf "$app/Contents/MacOS/aicr.iconset"
mv "$app/Contents/MacOS/icon.icns" "$app/Contents/Resources/icon.icns"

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
  <key>CFBundlePackageType</key>        <string>APPL</string>
  <key>NSHighResolutionCapable</key>    <true/>
  <key>LSMinimumSystemVersion</key>     <string>12.0</string>
</dict>
</plist>
EOF

mkdir -p "$bin"
ln -sf "$cli_dir/aicr" "$bin/aicr"

echo
echo "Installed:"
echo "  GUI:  $app"
echo "  CLI:  aicr"
case ":$PATH:" in
  *":$bin:"*) ;;
  *) echo; echo "NOTE: $bin is not on your PATH. Add it with:"
     echo "  echo 'export PATH=\"\$HOME/.local/bin:\$PATH\"' >> ~/.zshrc" ;;
esac
echo
echo "The app is unsigned; on first launch macOS may block it. Right-click"
echo "the app > Open, or allow it under System Settings > Privacy & Security."
