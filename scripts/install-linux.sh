#!/usr/bin/env bash
# Builds and installs aicr (CLI) and aicr-gui (GUI) for the current user.
# No root required. Requires the .NET 10 SDK.
#
#   Usage:   scripts/install-linux.sh [--uninstall]
#
# Installs to:
#   ~/.local/share/aicr/{cli,gui}       self-contained publish output
#   ~/.local/bin/{aicr,aicr-gui}        launchers (symlinks)
#   ~/.local/share/applications/        aicr-gui.desktop
#   ~/.local/share/icons/hicolor/       app icons (SVG + 512px PNG)
set -euo pipefail

repo="$(cd "$(dirname "$0")/.." && pwd)"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
bin="$HOME/.local/bin"
app_dir="$data/aicr"
desktop_file="$data/applications/aicr-gui.desktop"
icon_svg="$data/icons/hicolor/scalable/apps/aicr-gui.svg"
icon_png="$data/icons/hicolor/512x512/apps/aicr-gui.png"

refresh_caches() {
  command -v update-desktop-database >/dev/null && update-desktop-database "$data/applications" || true
  command -v gtk-update-icon-cache  >/dev/null && gtk-update-icon-cache -q -t "$data/icons/hicolor" || true
}

if [[ "${1:-}" == "--uninstall" ]]; then
  rm -rf "$app_dir"
  rm -f "$bin/aicr" "$bin/aicr-gui" "$desktop_file" "$icon_svg" "$icon_png"
  refresh_caches
  echo "aicr uninstalled."
  exit 0
fi

case "$(uname -m)" in
  x86_64)        rid=linux-x64 ;;
  aarch64|arm64) rid=linux-arm64 ;;
  *) echo "Unsupported architecture: $(uname -m)" >&2; exit 1 ;;
esac

echo "Publishing self-contained builds for $rid (this may take a minute)..."
dotnet publish "$repo/src/cli/AICopyrightReproducibility.csproj" \
  -c Release -r "$rid" --self-contained -o "$app_dir/cli"
dotnet publish "$repo/src/gui/AICopyrightReproducibility.Gui.csproj" \
  -c Release -r "$rid" --self-contained -o "$app_dir/gui"

mkdir -p "$bin"
ln -sf "$app_dir/cli/aicr"     "$bin/aicr"
ln -sf "$app_dir/gui/aicr-gui" "$bin/aicr-gui"

mkdir -p "$(dirname "$icon_svg")" "$(dirname "$icon_png")" "$(dirname "$desktop_file")"
cp "$repo/src/gui/Assets/logo.svg" "$icon_svg"
cp "$repo/src/gui/Assets/icon.png" "$icon_png"

cat > "$desktop_file" <<EOF
[Desktop Entry]
Type=Application
Name=AI Copyright Reproducibility
GenericName=Reproducibility Harness
Comment=Run and analyse AI copyright reproducibility experiments
Exec=$app_dir/gui/aicr-gui
Icon=aicr-gui
Terminal=false
Categories=Development;
StartupWMClass=aicr-gui
EOF

refresh_caches

echo
echo "Installed:"
echo "  GUI:  aicr-gui  (also in your app launcher as 'AI Copyright Reproducibility')"
echo "  CLI:  aicr"
case ":$PATH:" in
  *":$bin:"*) ;;
  *) echo; echo "NOTE: $bin is not on your PATH. Add it with:"
     echo "  echo 'export PATH=\"\$HOME/.local/bin:\$PATH\"' >> ~/.bashrc" ;;
esac
