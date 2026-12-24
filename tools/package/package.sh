#!/usr/bin/env bash
# Builds the package for new users into dist/ (not in Git): a Setup program for Windows, and a zip to copy by hand (Steam Deck, Linux).
# Usage: tools/package/package.sh <download folder>
# The folder holds bep.zip (BepInEx win x64 5.4.23.6) and BepInEx-LICENSE.txt, from the official GitHub release.
# GitHub makes the same package with release/github/.github/workflows/build.yml: keep the two in step.
# The Setup program needs Inno Setup 6 on this PC (winget install JRSoftware.InnoSetup); without it only the zip is made.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
DL="$(cd "$1" && pwd)"
VERSION="$(sed -n 's/.*string Version = "\([0-9.]*\)".*/\1/p' "$ROOT/src/Plugin/Plugin.cs")"
[ -n "$VERSION" ] || { echo "no version found in src/Plugin/Plugin.cs"; exit 1; }
BEP=6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755
echo "$BEP  $DL/bep.zip" | sha256sum -c -

# The relay hands each mod version its own controller page. A package whose page the relay does not have could never connect.
python3 "$ROOT/relay/build.py"
PAGE="$(sha256sum "$ROOT/src/Plugin/Web/page/index.html" | cut -c1-16)"
grep -q "\"$PAGE\"" "$ROOT/relay/pages/index.json" || { echo "the relay does not have this page ($PAGE): run relay/build.py"; exit 1; }
git -C "$ROOT" diff --quiet -- relay/pages && [ -z "$(git -C "$ROOT" status --porcelain relay/pages)" ] || echo "NOTE: relay/pages changed. Commit it and put the relay online again BEFORE giving this package to anyone."

NAME="DD2-Couch-Co-op-Plus-$VERSION"
OUT="$ROOT/dist/$NAME"
[ ! -e "$OUT" ] || { echo "already there: $OUT (move it to the trash first)"; exit 1; }
GAME="$OUT/COPY CONTENTS INTO GAME FOLDER"
MOD="$GAME/BepInEx/plugins/Dd2CouchCoopPlus"
mkdir -p "$MOD" "$OUT/licences"

# No debug info: it would carry the path of the build folder.
"$ROOT/tools/build.sh" -t:Rebuild -p:DevTools=false -p:DebugType=none -p:DebugSymbols=false < /dev/null
if grep -qa "Test[R]obot" "$ROOT"/src/Plugin/bin/Release/Dd2CouchCoopPlus.*.dll; then echo "developer tools are in the build: not packaged"; exit 1; fi
python3 -c 'import sys, zipfile; zipfile.ZipFile(sys.argv[1]).extractall(sys.argv[2])' "$DL/bep.zip" "$GAME"
mv "$GAME/changelog.txt" "$OUT/BepInEx-changelog.txt"
# The internet link goes through the relay, so Cloudflare's tunnel program is no longer in the package.
cp "$ROOT"/src/Plugin/bin/Release/Dd2CouchCoopPlus.{Plugin,Core}.dll "$MOD/"
cp "$DL/BepInEx-LICENSE.txt" "$ROOT"/tools/package/licences/*.txt "$OUT/licences/"
LICENCE="$ROOT/LICENSE"; [ -f "$LICENCE" ] || LICENCE="$ROOT/release/github/LICENSE"
cp "$LICENCE" "$OUT/licences/Dd2CouchCoopPlus-LICENSE.txt"
cp "$ROOT/THIRD-PARTY-NOTICES.md" "$OUT/licences/Dd2CouchCoopPlus-third-party-notices.txt"
sed "s/@VERSION@/$VERSION/g; s/\$/\r/" "$ROOT/tools/package/README.txt" > "$OUT/README.txt"
cd "$ROOT/dist"
python3 -c 'import shutil, sys; shutil.make_archive(sys.argv[1], "zip", ".", sys.argv[1])' "$NAME"
find "$NAME" -type f | sort
ISCC="$(ls "/mnt/c/Program Files (x86)/Inno Setup 6/ISCC.exe" /mnt/c/Users/*/AppData/Local/Programs/"Inno Setup 6"/ISCC.exe 2>/dev/null | head -1 || true)"
if [ -n "$ISCC" ]; then
  # Built from a copy on a Windows drive: Inno Setup cannot read this folder when it lives inside WSL.
  WORK="$(wslpath "$(cmd.exe /c 'echo %TEMP%' 2>/dev/null | tr -d '\r')")/dd2-setup-build"
  mkdir -p "$WORK"; [ ! -e "$WORK/$NAME" ] || mv "$WORK/$NAME" "$WORK/$NAME.old.$$"
  [ ! -e "$WORK/art" ] || mv "$WORK/art" "$WORK/art.old.$$"; cp -r "$NAME" "$ROOT/tools/package/installer.iss" "$ROOT/tools/package/art" "$WORK/"
  "$ISCC" /Q "/DAppVer=$VERSION" "/DSrc=$(wslpath -w "$WORK/$NAME/COPY CONTENTS INTO GAME FOLDER")" "/DDocs=$(wslpath -w "$WORK/$NAME")" "/DOut=$(wslpath -w "$WORK")" "$(wslpath -w "$WORK/installer.iss")"
  cp "$WORK/$NAME-Setup.exe" .
  sha256sum "$NAME-Setup.exe"
else
  echo "NOTE: Inno Setup 6 is not on this PC, so no Setup program was made."
fi
sha256sum "$NAME.zip"
du -h "$NAME.zip" "$NAME"-Setup.exe 2>/dev/null || true
