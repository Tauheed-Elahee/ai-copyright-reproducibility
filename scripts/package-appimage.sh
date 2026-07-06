#!/usr/bin/env bash
# Packages a GUI publish directory into an AppImage. Used by CI.
#
#   Usage:   scripts/package-appimage.sh <arch> <gui_publish_dir> <out_file>
#   <arch>:  x86_64 | aarch64   (architecture of the *payload* binaries)
#
# appimagetool itself always runs on the build host; ARCH only labels the
# payload, so an aarch64 AppImage can be packed on an x86_64 machine.
set -euo pipefail

repo="$(cd "$(dirname "$0")/.." && pwd)"
arch="${1:?usage: package-appimage.sh <arch> <gui_publish_dir> <out_file>}"
publish="${2:?usage: package-appimage.sh <arch> <gui_publish_dir> <out_file>}"
out="${3:?usage: package-appimage.sh <arch> <gui_publish_dir> <out_file>}"

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
appdir="$tmp/AppDir"

mkdir -p "$appdir/usr/bin"
cp -R "$publish"/. "$appdir/usr/bin/"
ln -s usr/bin/aicr-gui "$appdir/AppRun"
cp "$repo/src/gui/Assets/icon.png" "$appdir/aicr-gui.png"
ln -s aicr-gui.png "$appdir/.DirIcon"

cat > "$appdir/aicr-gui.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=AI Copyright Reproducibility
GenericName=Reproducibility Harness
Comment=Run and analyse AI copyright reproducibility experiments
Exec=aicr-gui
Icon=aicr-gui
Terminal=false
Categories=Development;
StartupWMClass=aicr-gui
EOF

# AppStream metainfo — the Linux equivalent of Windows version resources /
# macOS Info.plist metadata; read by software centers and AppImage tooling.
version="$(grep -oE '<Version>[^<]+' "$repo/src/gui/AICopyrightReproducibility.Gui.csproj" | cut -d'>' -f2)"
mkdir -p "$appdir/usr/share/metainfo"
cat > "$appdir/usr/share/metainfo/aicr-gui.appdata.xml" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<component type="desktop-application">
  <id>aicr-gui</id>
  <name>AI Copyright Reproducibility</name>
  <summary>Run and analyse AI copyright reproducibility experiments</summary>
  <metadata_license>CC0-1.0</metadata_license>
  <project_license>LicenseRef-PolyForm-Strict-1.0.0</project_license>
  <developer_name>Tauheed Elahee</developer_name>
  <description>
    <p>A reproducibility harness for LLM deployment testing. Drives multiple
    model deployments in parallel, runs prompts repeatedly across each, and
    records signed, hashed, reproducible evidence for every run.</p>
  </description>
  <url type="homepage">https://ai-copyright-reproducibility.tauheed-elahee.com</url>
  <launchable type="desktop-id">aicr-gui.desktop</launchable>
  <provides><binary>aicr-gui</binary></provides>
  <releases>
    <release version="${version:-0.0.0}" date="$(date +%Y-%m-%d)"/>
  </releases>
</component>
EOF

tool="$tmp/appimagetool"
curl -fsSL -o "$tool" \
  "https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-$(uname -m).AppImage"
chmod +x "$tool"

mkdir -p "$(dirname "$out")"
# --appimage-extract-and-run avoids needing FUSE (absent on CI runners).
ARCH="$arch" "$tool" --appimage-extract-and-run --no-appstream "$appdir" "$out"

echo "Built: $out"
