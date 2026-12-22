#!/bin/sh
# GTA V co-op setup for Linux. See COOP.md. Usage: ./coop.sh [update|install|undo|server|build]
set -eu
ROOT="$(cd "$(dirname "$0")" && pwd)"
BACKUP="$ROOT/.coop-backup"
SERVER="${SERVER_DIR:-}"
# A server folder next to this repository, otherwise one in the home folder
if [ -z "$SERVER" ]; then
    SERVER="$(dirname "$ROOT")/RageCoopServer"
    [ -d "$SERVER" ] || SERVER="$HOME/RageCoopServer"
fi

die() { echo "Error: $*" >&2; exit 1; }

find_game() {
    if [ -n "${GTA_DIR:-}" ]; then GAME="$GTA_DIR"; else
        GAME=""
        for steam in ${STEAM_DIR:+"$STEAM_DIR"} "$HOME/.local/share/Steam" "$HOME/.steam/steam" "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam"; do
            vdf="$steam/steamapps/libraryfolders.vdf"
            [ -f "$vdf" ] || continue
            while IFS= read -r lib; do
                if [ -f "$lib/steamapps/common/Grand Theft Auto V/GTA5.exe" ]; then GAME="$lib/steamapps/common/Grand Theft Auto V"; break 2; fi
            done <<EOF
$(sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)".*/\1/p' "$vdf")
EOF
        done
    fi
    [ -n "$GAME" ] && [ -f "$GAME/GTA5.exe" ] || die "GTA V Legacy not found. Set its folder: GTA_DIR=/path/to/game ./coop.sh"
}

check_closed() {
    if pgrep -x 'GTA5\.exe' >/dev/null || pgrep -f '^([^ ]*/)?dotnet ([^ ]*/)?RageCoop\.Server\.dll' >/dev/null; then
        die "close GTA V and the co-op server first."
    fi
}

# put SOURCE TARGET_ROOT NAME(game|server) RELATIVE_PATH: copy a file, remembering what was there before us
put() {
    target="$2/$4"
    if [ ! -e "$BACKUP/$3/$4" ] && ! grep -qxF "$3/$4" "$BACKUP/added" 2>/dev/null; then
        mkdir -p "$(dirname "$BACKUP/$3/$4")"
        if [ -e "$target" ]; then cp -p "$target" "$BACKUP/$3/$4"; else echo "$3/$4" >> "$BACKUP/added"; fi
    fi
    mkdir -p "$(dirname "$target")"
    cmp -s "$1" "$target" || cp "$1" "$target"
}

install_server() {
    for f in "$ROOT"/prebuilt/server/*; do put "$f" "$SERVER" server "$(basename "$f")"; done
}

cmd_install() {
    find_game; check_closed
    for f in "$ROOT"/prebuilt/client/*; do put "$f" "$GAME" game "scripts/RageCoop/$(basename "$f")"; done
    for f in "$ROOT"/prebuilt/shvdn/*; do
        n="$(basename "$f")"
        # Keep the player's own settings
        case "$n" in *.ini) [ -e "$GAME/$n" ] && continue ;; esac
        put "$f" "$GAME" game "$n"
    done
    if [ -d "$SERVER" ]; then install_server; echo "Server updated: $SERVER"; fi
    echo "Installed co-op mod $(cat "$ROOT/prebuilt/VERSION") in: $GAME"
    [ -f "$GAME/ScriptHookV.dll" ] && [ -f "$GAME/dinput8.dll" ] || echo "MISSING: Script Hook V. Get it from dev-c.com, see COOP.md."
    steamapps="$(dirname "$(dirname "$GAME")")"
    [ -f "$steamapps/compatdata/271590/pfx/drive_c/windows/Microsoft.NET/Framework64/v4.0.30319/clr.dll" ] || echo "MISSING: .NET Framework 4.8 in the game's Proton prefix, see COOP.md."
}

cmd_update() {
    git -C "$ROOT" pull --ff-only
    exec "$ROOT/coop.sh" install
}

cmd_undo() {
    [ -d "$BACKUP" ] || die "nothing to undo."
    find_game; check_closed
    [ -d "$BACKUP/game" ] && cp -pR "$BACKUP/game/." "$GAME/"
    [ -d "$BACKUP/server" ] && mkdir -p "$SERVER" && cp -pR "$BACKUP/server/." "$SERVER/"
    if [ -f "$BACKUP/added" ]; then
        while IFS= read -r f; do
            case "$f" in game/*) rm -f "$GAME/${f#game/}" ;; server/*) rm -f "$SERVER/${f#server/}" ;; esac
        done < "$BACKUP/added"
    fi
    rm -rf "$BACKUP"
    echo "Everything is back to how it was before the first install."
}

cmd_server() {
    command -v dotnet >/dev/null && dotnet --list-runtimes | grep -q 'Microsoft.NETCore.App 6\.' || die "the server needs the .NET 6 runtime."
    [ -f "$SERVER/RageCoop.Server.dll" ] || install_server
    cd "$SERVER" && exec dotnet RageCoop.Server.dll
}

# Rebuild prebuilt/ from source. Only needed after changing the code.
cmd_build() {
    cd "$ROOT"
    # One after the other: they share intermediate files
    dotnet build linux-build/client/RageCoop.Client.csproj -c Release -v q -nologo
    dotnet build RageCoop.Server/RageCoop.Server.csproj -c Release -v q -nologo -p:GeneratePackageOnBuild=false
    dotnet build tests/SyncTests -c Release -v q -nologo
    tmp="$(mktemp -d)"
    (cd "$tmp" && dotnet "$ROOT/tests/SyncTests/bin/Release/net6.0/SyncTests.dll") || die "tests failed, prebuilt files not changed."
    rm -rf "$tmp"
    cp bin/Release/Client/Scripts/RageCoop/RageCoop.Client.dll bin/Release/Client/Scripts/RageCoop/RageCoop.Core.dll libs/Lidgren.Network.dll prebuilt/client/
    for f in RageCoop.Server.dll RageCoop.Core.dll RageCoop.Server.deps.json RageCoop.Server.runtimeconfig.json ScriptHookVDotNet.dll ScriptHookVDotNet3.dll; do cp "bin/Release/Server/$f" prebuilt/server/; done
    sed -n 's/.*AssemblyVersion("\([0-9]*\.[0-9]*\.[0-9]*\).*/\1/p' RageCoop.Client/Properties/AssemblyInfo.cs > prebuilt/VERSION
    echo "Built $(cat prebuilt/VERSION). Commit and push so everybody gets it."
}

main() {
    case "${1:-update}" in
        update) cmd_update ;; install) cmd_install ;; undo) cmd_undo ;; server) cmd_server ;; build) cmd_build ;;
        *) echo "Usage: ./coop.sh [update|install|undo|server|build]"; exit 1 ;;
    esac
    exit 0
}
main "$@"
