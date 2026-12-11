#!/usr/bin/env bash
# Copies the built plugin into the game's plugin folder. Reads GameDir from local.props.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
WIN_GAME="$(sed -n 's:.*<GameDir>\(.*\)</GameDir>.*:\1:p' "$ROOT/local.props")"
GAME="$(wslpath -u "$WIN_GAME")"
DEST="$GAME/BepInEx/plugins/Dd2CouchCoopPlus"
mkdir -p "$DEST"
cp "$ROOT/src/Plugin/bin/Release/Dd2CouchCoopPlus.Plugin.dll" "$ROOT/src/Plugin/bin/Release/Dd2CouchCoopPlus.Core.dll" "$DEST/"
ls -l "$DEST"
