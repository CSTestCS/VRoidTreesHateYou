#!/usr/bin/env bash
# Developer build script: builds the plugin, the Windows setup program and the release files in ./dist.
#   VRoidTreesHateYou-<v>-Setup.exe       Windows setup program (BepInEx + mod embedded)
#   VRoidTreesHateYou-<v>-Windows.zip     manual install: extract into the game folder
#   VRoidTreesHateYou-<v>-Linux.zip       manual install for the native Linux / Steam Deck build
#   VRoidTreesHateYou-<v>-PluginOnly.zip  for people who already have BepInEx 5
# Needs: dotnet SDK 8+, curl, zip, unzip.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
BEPINEX_VERSION="${BEPINEX_VERSION:-5.4.23.2}"
VERSION="$(grep -oP 'Version = "\K[^"]+' "$ROOT/src/VRoidTreesHateYou/Plugin.cs")"
BUILD="$ROOT/build"
CACHE="$BUILD/cache"
WORK="$BUILD/work"
PAYLOAD="$BUILD/payload"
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

rm -rf "${WORK:?}" "${PAYLOAD:?}"
mkdir -p "$WORK" "$PAYLOAD" "$DIST"

crlf() { sed -i 's/\r\{0,1\}$/\r/' "$@"; }

# --- plugin files (as they sit in the game folder)
PLUGIN="$WORK/plugin"
PDIR="$PLUGIN/BepInEx/plugins/VRoidTreesHateYou"
mkdir -p "$PDIR/Avatars"
cp "$DLL" "$PDIR/"
cp "$ROOT/packaging/Avatars-README.txt" "$PDIR/Avatars/README.txt"
cp "$ROOT/packaging/THIRD-PARTY-NOTICES.txt" "$PDIR/"
crlf "$PDIR/Avatars/README.txt" "$PDIR/THIRD-PARTY-NOTICES.txt"

# --- BepInEx
mkdir -p "$WORK/windows" "$WORK/linux"
unzip -q "$CACHE/BepInEx_win_x64_${BEPINEX_VERSION}.zip" -d "$WORK/windows"
unzip -q "$CACHE/BepInEx_linux_x64_${BEPINEX_VERSION}.zip" -d "$WORK/linux"
chmod +x "$WORK/linux/run_bepinex.sh"

# --- Windows setup program (payload embedded as resources)
cp "$CACHE/BepInEx_win_x64_${BEPINEX_VERSION}.zip" "$PAYLOAD/bepinex_win.zip"
(cd "$PLUGIN" && zip -qr -X "$PAYLOAD/plugin.zip" .)
dotnet build "$ROOT/src/Installer/Installer.csproj" -c Release -p:Version="$VERSION" -p:PayloadDir="$PAYLOAD" --nologo -v q

NAME="VRoidTreesHateYou-$VERSION"
rm -f "$DIST/$NAME"-*
cp "$ROOT/src/Installer/bin/Release/VRoidTreesHateYou-Setup.exe" "$DIST/$NAME-Setup.exe"

# --- manual packages: extract straight into the game folder
mkdir -p "$WORK/win-direct" "$WORK/linux-direct"
cp -r "$WORK/windows/." "$PLUGIN/." "$WORK/win-direct/"
cp -r "$WORK/linux/." "$PLUGIN/." "$WORK/linux-direct/"
cp "$ROOT/packaging/README.txt" "$WORK/win-direct/VRoidTreesHateYou-README.txt"
cp "$ROOT/packaging/README.txt" "$WORK/linux-direct/VRoidTreesHateYou-README.txt"
crlf "$WORK/win-direct/VRoidTreesHateYou-README.txt"

(cd "$WORK/win-direct" && zip -qr -X "$DIST/$NAME-Windows.zip" .)
(cd "$WORK/linux-direct" && zip -qr -X "$DIST/$NAME-Linux.zip" .)
(cd "$PLUGIN" && zip -qr -X "$DIST/$NAME-PluginOnly.zip" .)

echo "Release files:"
ls -l "$DIST"
