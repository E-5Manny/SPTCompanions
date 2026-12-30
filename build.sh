#!/usr/bin/env bash
# Builds the Companions server mod and client plugin and packages an install-ready zip.
#
#   ./build.sh "/path/to/SPT game folder"            # build + zip
#   ./build.sh "/path/to/SPT game folder" --install  # also copy into the game folder
#
# Optional: SERVER_FOLDER=SomethingElse ./build.sh ...   (default: SPT_Runtime)
#           WTT_SERVER_LIB=/path/WTT-ServerCommonLib.dll    (default: the one in the game folder's server mods)
set -euo pipefail

GAME_PATH="${1:?Usage: ./build.sh <game folder> [--install]}"
INSTALL="${2:-}"
SERVER_FOLDER="${SERVER_FOLDER:-SPT_Runtime}"
ROOT="$(cd "$(dirname "$0")" && pwd)"
MOD_FOLDER="e4manny-rhea-companion"
VERSION="1.0.0"
SPT="spt5.0"

if [[ ! -f "$GAME_PATH/GameAssembly.dll" ]]; then
  echo "Couldn't find GameAssembly.dll under '$GAME_PATH'. This version of the mod is for SPT 5.0." >&2
  exit 1
fi

echo "==> Building server mod"
# SptPath is where the server project finds WTT-ServerCommonLib, which it is compiled against
dotnet build "$ROOT/Server/SPTCompanions.Server.csproj" -c Release -p:SptPath="$GAME_PATH" -p:SptServerFolder="$SERVER_FOLDER" \
  ${WTT_SERVER_LIB:+-p:WttServerLib="$WTT_SERVER_LIB"}

echo "==> Building client plugin"
dotnet build "$ROOT/Client/SPTCompanions.Client.csproj" -c Release

STAGE="$ROOT/Release/stage"
rm -rf "$STAGE"
SERVER_OUT="$STAGE/$SERVER_FOLDER/user/mods/$MOD_FOLDER"
CLIENT_OUT="$STAGE/BepInEx/plugins/$MOD_FOLDER"
mkdir -p "$SERVER_OUT" "$CLIENT_OUT"

cp "$ROOT/Server/bin/Release/$MOD_FOLDER/SPTCompanions.Server.dll" "$SERVER_OUT/"
# Her places and quest items in the maps, read from the mod's folder by WTT-ServerCommonLib
cp -r "$ROOT/Server/db" "$SERVER_OUT/"
# The README goes in the mod's own folder, so extracting into the game folder leaves nothing loose at its root
cp "$ROOT/README.md" "$ROOT/THIRD-PARTY-NOTICES.md" "$SERVER_OUT/"
cp "$ROOT/Client/bin/Release/SPTCompanions.Client.dll" "$CLIENT_OUT/"

ZIP="$ROOT/Release/$MOD_FOLDER-$VERSION-$SPT.zip"
rm -f "$ZIP"
(cd "$STAGE" && zip -qr "$ZIP" .)
echo "Created $ZIP"

if [[ "$INSTALL" == "--install" ]]; then
  cp -r "$STAGE/." "$GAME_PATH/"
  echo "Installed into $GAME_PATH"
fi
