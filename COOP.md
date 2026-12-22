# GTA V story co-op

A modified [RAGECOOP](https://github.com/RAGECOOP/RAGECOOP-V), based on
[Draythianna's fork](https://github.com/Draythianna/RAGECOOP-V), that also syncs traffic, mission NPCs,
doors and vehicle damage. All players need the same version.

## Commands

| | Linux | Windows |
|---|---|---|
| Get the latest version and install it | `./coop.sh` | double-click `coop.cmd` |
| Install without downloading | `./coop.sh install` | `coop.cmd install` |
| Remove it, restoring what was there before | `./coop.sh undo` | `coop.cmd undo` |
| Run the server (host only, needs .NET 6) | `./coop.sh server` | `coop.cmd server` |

The scripts find the game through Steam. If that fails, set `GTA_DIR` to the folder with `GTA5.exe`.
An existing server is updated too: in a `RageCoopServer` folder next to this repository or in your home folder
(`SERVER_DIR` changes the location).

## First-time setup

1. Install **Grand Theft Auto V Legacy** (not Enhanced) from Steam, version 1.0.3889.0, and start story mode once.
2. Download **Script Hook V** v3889.0 from <https://www.dev-c.com/gtav/scripthookv/> and copy `ScriptHookV.dll`,
   `dinput8.dll` and `args.txt` from its `bin` folder to the game folder. It can't be included here.
   Never go into GTA Online with it installed.
3. Install Git, then `git clone` this repository and run the first command above.
4. Linux only:
   - Steam launch options: `WINEDLLOVERRIDES="dinput8=n,b" %command%`
   - The game's Proton prefix needs the real .NET Framework 4.8; Wine Mono crashes when story mode loads.
5. In story mode press F9, enter a username and the host's `address:4499`, and connect. The host connects first.

## Getting into cars

On a controller, the usual button (Y / Triangle) takes the nearest seat, so walk to the side you want to sit on.
On a keyboard, `G` does that and `F` always means the driver's seat. Settings in the F9 menu.

## Playing the story together

The first player to connect leads: it's their story, and progress goes into their save.

- **Missions** only start in the leader's game. While connected, the others' own story missions are turned off.
- **Characters:** everybody becomes the leader's character. After the leader switches, press E / D-pad right to join them.
- **Objectives** of the leader's mission show up on everybody's map. When a helper walks into a "go here" objective, it is
  completed for the leader: their character is moved there for a moment, unless they're driving or fighting. If that didn't
  work, helpers can press E / D-pad right at the objective to try again.
  Leaders can turn this off in the F9 menu.
- The others' saves are copied to `scripts/RageCoop/Data/SaveBackups` in the game folder, once per day.

Blocking missions relies on game version 1.0.3889.0. On any other version it stays off and says so.

## Changing the mod

Edit the code, raise the version in both `Properties/AssemblyInfo.cs` files (the first three numbers if old and new
versions can't play together), run `./coop.sh build` (Linux, needs the
.NET SDK and the .NET 6 runtime; also runs the tests), then commit and push, including `prebuilt/`.

`prebuilt/shvdn` is [ScriptHookVDotNet](https://github.com/scripthookvdotnet/scripthookvdotnet) v3.7.0-nightly.188, unmodified (zlib license).
