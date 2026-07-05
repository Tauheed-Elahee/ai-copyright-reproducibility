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

# Assemble the .app bundle (shared with CI, see .github/workflows/release.yml).
"$repo/scripts/package-macos-app.sh" "$gui_out" "$HOME/Applications"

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
echo "The app is ad-hoc signed (not notarized). A locally built copy runs"
echo "normally; if macOS ever blocks it, right-click the app > Open once."
