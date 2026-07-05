#!/usr/bin/env bash
# Regenerates all raster icon assets from the master SVG (src/gui/Assets/logo.svg).
# Requires: inkscape, imagemagick (magick).
set -euo pipefail

repo="$(cd "$(dirname "$0")/.." && pwd)"
svg="$repo/src/gui/Assets/logo.svg"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

sizes=(16 24 32 48 64 128 256 512)
for s in "${sizes[@]}"; do
  inkscape "$svg" --export-type=png --export-filename="$tmp/icon-$s.png" \
    --export-width="$s" --export-height="$s" 2>/dev/null
done

magick "$tmp/icon-16.png" "$tmp/icon-24.png" "$tmp/icon-32.png" \
       "$tmp/icon-48.png" "$tmp/icon-64.png" "$tmp/icon-128.png" \
       "$tmp/icon-256.png" "$repo/src/gui/Assets/icon.ico"

# Avalonia's window icon is decoded by Skia on Linux/macOS, which cannot read ICO.
# 512px so it also serves as the source for macOS .icns and Linux hicolor icons
# at install time (see scripts/install-*.{sh,ps1}).
cp "$tmp/icon-512.png" "$repo/src/gui/Assets/icon.png"

cp "$repo/src/gui/Assets/icon.ico" "$repo/src/viewer/wwwroot/favicon.ico"
cp "$repo/src/gui/Assets/icon.ico" "$repo/docs/favicon.ico"

echo "Generated:"
magick identify "$repo/src/gui/Assets/icon.ico"
