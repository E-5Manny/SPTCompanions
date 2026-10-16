#!/usr/bin/env bash
# Builds the Companions server mod and client plugin and packages an install-ready zip.
#
#   ./build.sh "/path/to/SPT game folder"            # build + zip
#   ./build.sh "/path/to/SPT game folder" --install  # also copy into the game folder
#
# Optional: SERVER_FOLDER=SomethingElse ./build.sh ...   (default: SPT_Runtime)
set -euo pipefail

GAME_PATH="${1:?Usage: ./build.sh <game folder> [--install]}"
INSTALL="${2:-}"
SERVER_FOLDER="${SERVER_FOLDER:-SPT_Runtime}"
ROOT="$(cd "$(dirname "$0")" && pwd)"
MOD_FOLDER="e4manny-rhea-companion"
VERSION="1.0.0"

if [[ ! -f "$GAME_PATH/EscapeFromTarkov_Data/Managed/Assembly-CSharp.dll" ]]; then
  echo "Couldn't find EscapeFromTarkov_Data/Managed/Assembly-CSharp.dll under '$GAME_PATH'." >&2
  exit 1
fi

echo "==> Building server mod"
# SptPath is where the server project finds WTT-ServerCommonLib, which it is compiled against
dotnet build "$ROOT/Server/SPTCompanions.Server.csproj" -c Release -p:SptPath="$GAME_PATH" -p:SptServerFolder="$SERVER_FOLDER"

echo "==> Building client plugin"
dotnet build "$ROOT/Client/SPTCompanions.Client.csproj" -c Release -p:EFTPath="$GAME_PATH"

STAGE="$ROOT/Release/stage"
rm -rf "$STAGE"
SERVER_OUT="$STAGE/$SERVER_FOLDER/user/mods/$MOD_FOLDER"
CLIENT_OUT="$STAGE/BepInEx/plugins/$MOD_FOLDER"
mkdir -p "$SERVER_OUT" "$CLIENT_OUT/Portraits"

cp "$ROOT/Server/bin/Release/$MOD_FOLDER/SPTCompanions.Server.dll" "$SERVER_OUT/"
# Her places and quest items in the maps, read from the mod's folder by WTT-ServerCommonLib
cp -r "$ROOT/Server/db" "$SERVER_OUT/"
# The README goes in the mod's own folder, so extracting into the game folder leaves nothing loose at its root
cp "$ROOT/README.md" "$SERVER_OUT/"
cp "$ROOT/Client/bin/Release/SPTCompanions.Client.dll" "$CLIENT_OUT/"
cp "$ROOT/Client/Portraits/README.txt" "$CLIENT_OUT/Portraits/"

ZIP="$ROOT/Release/$MOD_FOLDER-$VERSION.zip"
rm -f "$ZIP"
(cd "$STAGE" && zip -qr "$ZIP" .)
echo "Created $ZIP"

if [[ "$INSTALL" == "--install" ]]; then
  cp -r "$STAGE/." "$GAME_PATH/"
  echo "Installed into $GAME_PATH"
fi
