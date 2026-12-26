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

The first player to enter a vehicle drives. When another player is at the wheel, the usual button (Y / Triangle / `F`)
takes the first free passenger seat, starting at the front. This can be turned off in the F9 menu.
On a keyboard, `G` takes the nearest seat.

- **No free seat?** The same button makes you share one, e.g. with a mission character. While sharing, aim to stand up and
  use any weapon. Press the button again to get off.
- **Any weapon as a passenger:** press the horn button (`E` / L3) to stand up in the vehicle. Now everything works as on
  foot, including rifles and launchers. Press E / D-pad right to sit down again, or the enter button to get off.
  You stick out of the roof; that's intended. In the leader's case, some missions may ask them to get back in the vehicle meanwhile.
  This can be turned off in the F9 menu.

## Playing the story together

The first player to connect leads: it's their story, and progress goes into their save.

- **Missions** only start in the leader's game, including those of strangers. The others' own missions are turned off while connected.
- **Characters:** everybody becomes the leader's character. After the leader switches, press E / D-pad right to join them.
- **Teleport to the leader:** in the F9 menu, at any time. If the leader is in a vehicle, you get in.
- **The map** shows everybody the leader's objectives, targets and navigation route.
- **The world** follows the leader's: what collapses or burns down in a mission does so for everybody. The others' own
  world comes back when they disconnect.
- **Buildings:** doors are open and rooms exist and look the way they do for the leader, whatever the others' own progress.
  No special save is needed. During missions, helpers can also open locked doors close to the leader.
- **Allies** in missions can only be hurt in the leader's game, not by something that went wrong on a helper's screen.
- **Police:** near the leader's mission, helpers never have more stars than the leader, and get the same when the leader does.
- **Friendly fire** between players and allies is off during missions.
- **Objectives:** when a helper walks into a "go here" objective, it is
  completed for the leader: their character is moved there for a moment, unless they're driving or fighting. If that didn't
  work, helpers can press E / D-pad right at the objective to try again.
  Leaders can turn this off in the F9 menu.
- The others' saves are copied to `scripts/RageCoop/Data/SaveBackups` in the game folder, once per day.

Blocking missions relies on game version 1.0.3889.0. On any other version it stays off and says so.

## When something goes wrong

If the world around you disappears, use "Repair map view" in the F9 settings. The mod also tries that by itself, and logs what it found.

Look in `scripts/RageCoop/Data` in the game folder. `RageCoop.Client.log` is the current log, and `RageCoop.Client.1.log` to
`.5.log` are the ones before. After a crash, start the game again: `LastMoments-<date>.txt` then lists what the mod did last.
(It's also written when you close the game without disconnecting.)

## Changing the mod

Edit the code, raise the version in both `Properties/AssemblyInfo.cs` files (the first three numbers if old and new
versions can't play together), run `./coop.sh build` (Linux, needs the
.NET SDK and the .NET 6 runtime; also runs the tests), then commit and push, including `prebuilt/`.

`prebuilt/shvdn` is [ScriptHookVDotNet](https://github.com/scripthookvdotnet/scripthookvdotnet) v3.7.0-nightly.188, unmodified (zlib license).
