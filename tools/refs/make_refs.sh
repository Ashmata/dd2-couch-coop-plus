#!/usr/bin/env bash
# Makes the reference copies of the game's files that GitHub's build uses (release/github/.github/workflows/build.yml):
# the files the mod compiles against, with every method body removed. They go to dist/refs, which holds the clone of
# the PRIVATE repository "<public repository>-refs"; look at the changes there, commit and push by hand.
# Run after a game update that changes something the mod uses. Never put these files in the public repository.
# Needs: local.props with GameDir, the Windows .NET SDK, internet the first time (the tool comes from NuGet).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
GAME="$(wslpath "$(sed -n 's:.*<GameDir>\(.*\)</GameDir>.*:\1:p' "$ROOT/local.props")")"
OUT="$ROOT/dist/refs/Darkest Dungeon II_Data/Managed"
[ -d "$ROOT/dist/refs/.git" ] || { echo "clone the private -refs repository into dist/refs first"; exit 1; }
WORK="$(wslpath "$(cd /mnt/c && cmd.exe /c 'echo %TEMP%' 2>/dev/null | tr -d '\r')")/dd2-refs-make"
rm -rf "$WORK/in" "$WORK/out"; mkdir -p "$WORK/in" "$WORK/out" "$WORK/tool"
# The list is the plugin project's own: every reference it takes from the game's Managed folder.
grep -o '\$(ManagedDir)\\[^<]*' "$ROOT/src/Plugin/Dd2CouchCoopPlus.Plugin.csproj" | sed 's/.*\\//' | sort -u | while read -r f; do cp "$GAME/Darkest Dungeon II_Data/Managed/$f" "$WORK/in/"; done
cd "$WORK"
[ -x tool/assembly-publicizer.exe ] || dotnet.exe tool install BepInEx.AssemblyPublicizer.Cli --version 0.4.3 --tool-path tool
./tool/assembly-publicizer.exe $(ls in/*.dll | sed 's#/#\\#g') --strip-only -f -o out
mkdir -p "$OUT"; rm -f "$OUT"/*.dll; cp out/*.dll "$OUT/"
git -C "$ROOT/dist/refs" status --short
echo "made $(ls "$OUT" | wc -l) reference copies in dist/refs: check, commit and push there"
