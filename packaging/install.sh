#!/usr/bin/env bash
# VRoid Avatar mod for Trees Hate You - Linux / Steam Deck installer.
#   ./install.sh [path/to/avatar.vrm]       install (optionally adding an avatar)
#   ./install.sh --uninstall                remove the mod
#   GAME_DIR=/path/to/game ./install.sh     use a specific game folder
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP_IDS=(4171850 4307190)
PLUGIN_REL="BepInEx/plugins/VRoidTreesHateYou"
UNINSTALL=0
AVATAR=""
for a in "$@"; do
  case "$a" in
    --uninstall) UNINSTALL=1 ;;
    *) AVATAR="$a" ;;
  esac
done

find_game() {
  local roots=("$HOME/.steam/steam" "$HOME/.local/share/Steam" "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam")
  local libs=()
  for r in "${roots[@]}"; do
    [ -d "$r/steamapps" ] || continue
    libs+=("$r")
    if [ -f "$r/steamapps/libraryfolders.vdf" ]; then
      while IFS= read -r p; do libs+=("$p"); done < <(grep -oP '"path"\s+"\K[^"]+' "$r/steamapps/libraryfolders.vdf" || true)
    fi
  done
  for lib in "${libs[@]}"; do
    for id in "${APP_IDS[@]}"; do
      local m="$lib/steamapps/appmanifest_$id.acf"
      if [ -f "$m" ]; then
        local dir
        dir="$(grep -oP '"installdir"\s+"\K[^"]+' "$m" | head -n1)"
        if [ -n "$dir" ] && [ -d "$lib/steamapps/common/$dir" ]; then
          echo "$lib/steamapps/common/$dir"
          return 0
        fi
      fi
    done
  done
  return 1
}

GAME_DIR="${GAME_DIR:-}"
if [ -z "$GAME_DIR" ]; then
  GAME_DIR="$(find_game || true)"
fi
if [ -z "$GAME_DIR" ] || [ ! -d "$GAME_DIR" ] || ! ls -d "$GAME_DIR"/*_Data >/dev/null 2>&1; then
  echo "Could not find Trees Hate You. Run again with GAME_DIR set, e.g.:"
  echo "  GAME_DIR=\"\$HOME/.local/share/Steam/steamapps/common/Trees Hate You\" ./install.sh"
  exit 1
fi
echo "Game folder: $GAME_DIR"

if ls "$GAME_DIR"/*.exe >/dev/null 2>&1; then BUILD=windows; else BUILD=linux; fi

if [ "$UNINSTALL" = 1 ]; then
  PLUGIN_DIR="${GAME_DIR:?}/${PLUGIN_REL:?}"
  if [ -d "$PLUGIN_DIR" ]; then
    if ls "$PLUGIN_DIR/Avatars/"*.vrm >/dev/null 2>&1; then
      mkdir -p "$HOME/VRoidTreesHateYou Avatars"
      cp -f "$PLUGIN_DIR/Avatars/"*.vrm "$HOME/VRoidTreesHateYou Avatars/"
      echo "Your avatars were backed up to $HOME/VRoidTreesHateYou Avatars"
    fi
    rm -rf "${PLUGIN_DIR:?}"
    echo "Removed the VRoid avatar mod."
  fi
  if [ -z "$(ls -A "$GAME_DIR/BepInEx/plugins" 2>/dev/null)" ]; then
    for f in BepInEx winhttp.dll doorstop_config.ini .doorstop_version run_bepinex.sh libdoorstop.so changelog.txt; do
      rm -rf "${GAME_DIR:?}/${f:?}"
    done
    echo "Removed BepInEx. Also clear the Launch Options you set for the game in Steam."
  fi
  exit 0
fi

if [ -f "$GAME_DIR/BepInEx/core/BepInEx.dll" ]; then
  echo "BepInEx is already installed; keeping it."
else
  cp -rf "$HERE/payload/$BUILD/." "$GAME_DIR/"
  [ -f "$GAME_DIR/run_bepinex.sh" ] && chmod +x "$GAME_DIR/run_bepinex.sh"
  echo "Installed BepInEx mod loader ($BUILD build of the game)."
fi
cp -rf "$HERE/payload/plugin/." "$GAME_DIR/"
echo "Installed the VRoid avatar mod."

AVATARS="$GAME_DIR/$PLUGIN_REL/Avatars"
if [ -n "$AVATAR" ]; then
  cp -f "$AVATAR" "$AVATARS/"
  CFG="$GAME_DIR/BepInEx/config/com.vroidtreeshateyou.avatar.cfg"
  if [ -f "$CFG" ]; then sed -i "s|^AvatarFile = .*|AvatarFile = $(basename "$AVATAR")|" "$CFG"; fi
  echo "Added avatar: $(basename "$AVATAR")"
fi

echo
echo "One last step in Steam: right-click Trees Hate You > Properties > Launch Options, and paste:"
if [ "$BUILD" = windows ]; then
  echo '    WINEDLLOVERRIDES="winhttp=n,b" %command%'
else
  echo '    ./run_bepinex.sh %command%'
fi
echo
echo "Put your VRoid avatar (.vrm) in: $AVATARS"
echo "In game: F7 = avatar on/off, F8 = next avatar, F9 = diagnostics file."
