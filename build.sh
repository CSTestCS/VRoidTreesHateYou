#!/usr/bin/env bash
# Builds the plugin and the release zips in ./dist.
#   VRoidTreesHateYou-<v>-Installer.zip   Windows (Install.bat) + Linux/Steam Deck (install.sh)
#   VRoidTreesHateYou-<v>-Windows.zip     extract into the game folder (includes BepInEx)
#   VRoidTreesHateYou-<v>-Linux.zip       extract into the game folder, native Linux build
#   VRoidTreesHateYou-<v>-PluginOnly.zip  for people who already have BepInEx 5
# Needs: dotnet SDK 8+, curl, zip.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
BEPINEX_VERSION="${BEPINEX_VERSION:-5.4.23.2}"
VERSION="$(grep -oP 'Version = "\K[^"]+' "$ROOT/src/VRoidTreesHateYou/Plugin.cs")"
BUILD="$ROOT/build"
CACHE="$BUILD/cache"
WORK="$BUILD/work"
DIST="$ROOT/dist"

echo "Building VRoidTreesHateYou $VERSION (BepInEx $BEPINEX_VERSION)"
dotnet build "$ROOT/src/VRoidTreesHateYou/VRoidTreesHateYou.csproj" -c Release -p:Version="$VERSION" --nologo -v q
DLL="$ROOT/src/VRoidTreesHateYou/bin/Release/VRoidTreesHateYou.dll"

mkdir -p "$CACHE"
for platform in win_x64 linux_x64; do
  zip="$CACHE/BepInEx_${platform}_${BEPINEX_VERSION}.zip"
  if [ ! -f "$zip" ]; then
    curl -fsSL -o "$zip" "https://github.com/BepInEx/BepInEx/releases/download/v${BEPINEX_VERSION}/BepInEx_${platform}_${BEPINEX_VERSION}.zip"
  fi
done

rm -rf "${WORK:?}"
mkdir -p "$WORK" "$DIST"

crlf() { sed -i 's/\r\{0,1\}$/\r/' "$@"; }

# --- plugin payload
PLUGIN="$WORK/plugin"
mkdir -p "$PLUGIN/BepInEx/plugins/VRoidTreesHateYou/Avatars"
cp "$DLL" "$PLUGIN/BepInEx/plugins/VRoidTreesHateYou/"
cp "$ROOT/packaging/Avatars-README.txt" "$PLUGIN/BepInEx/plugins/VRoidTreesHateYou/Avatars/README.txt"
cp "$ROOT/packaging/THIRD-PARTY-NOTICES.txt" "$PLUGIN/BepInEx/plugins/VRoidTreesHateYou/"
crlf "$PLUGIN/BepInEx/plugins/VRoidTreesHateYou/Avatars/README.txt"

# --- BepInEx payloads
mkdir -p "$WORK/windows" "$WORK/linux"
unzip -q "$CACHE/BepInEx_win_x64_${BEPINEX_VERSION}.zip" -d "$WORK/windows"
unzip -q "$CACHE/BepInEx_linux_x64_${BEPINEX_VERSION}.zip" -d "$WORK/linux"
chmod +x "$WORK/linux/run_bepinex.sh"

# --- installer package
INST="$WORK/installer/VRoidTreesHateYou"
mkdir -p "$INST/payload"
cp "$ROOT/packaging/Install.bat" "$ROOT/packaging/Uninstall.bat" "$ROOT/packaging/install.ps1" "$ROOT/packaging/install.sh" "$ROOT/packaging/README.txt" "$ROOT/packaging/THIRD-PARTY-NOTICES.txt" "$INST/"
crlf "$INST/Install.bat" "$INST/Uninstall.bat" "$INST/install.ps1" "$INST/README.txt" "$INST/THIRD-PARTY-NOTICES.txt"
chmod +x "$INST/install.sh"
cp -r "$WORK/windows" "$WORK/linux" "$PLUGIN" "$INST/payload/"

# --- extract-into-game-folder packages
mkdir -p "$WORK/win-direct" "$WORK/linux-direct"
cp -r "$WORK/windows/." "$PLUGIN/." "$WORK/win-direct/"
cp -r "$WORK/linux/." "$PLUGIN/." "$WORK/linux-direct/"
cp "$ROOT/packaging/README.txt" "$WORK/win-direct/VRoidTreesHateYou-README.txt"
cp "$ROOT/packaging/README.txt" "$WORK/linux-direct/VRoidTreesHateYou-README.txt"
crlf "$WORK/win-direct/VRoidTreesHateYou-README.txt"

NAME="VRoidTreesHateYou-$VERSION"
rm -f "$DIST/$NAME"-*.zip
(cd "$WORK/installer" && zip -qr -X "$DIST/$NAME-Installer.zip" VRoidTreesHateYou)
(cd "$WORK/win-direct" && zip -qr -X "$DIST/$NAME-Windows.zip" .)
(cd "$WORK/linux-direct" && zip -qr -X "$DIST/$NAME-Linux.zip" .)
(cd "$PLUGIN" && zip -qr -X "$DIST/$NAME-PluginOnly.zip" .)

echo "Packages:"
ls -l "$DIST"
