# MuckEllo

PvP matches inside your Muck world. Press `F8`, pick a mode, fight in an arena high above the island, and go back to what you were doing. Nobody loses anything: items, power-ups, health and position come back after the match, and dying in an arena never ends the world.

Play with friends, against bots, or both. **Everyone who wants to fight needs the mod in the same version.** Players without it can stay in the lobby and simply do not take part.

## Modes

| Mode | What it is about |
| --- | --- |
| Duel | Everyone for themselves, last one standing wins the round |
| Team Fight | Red against Blue |
| Deathmatch | Respawn after three seconds, most kills win |
| King of the Hill | Hold the golden circle with your team |
| Weapon Ladder | Every kill swaps your weapon for the next one; finish with the rock |
| Push-Off | Stick or stone on a crumbling platform. Every hit makes you fly further |
| Football | Left click shoots, right click lobs, away from the ball you tackle |
| One Arrow | One arrow, one hit, one kill. A kill earns the next arrow |
| Infection | One fast infected hunts the rest |
| Flag Rush | Carry the other team's flag to your own |
| Bomb Tag | Hit somebody to hand over the burning bomb before it goes off. Not straight back, and every pass leaves less time |

## Equipment

The host chooses how fighters get their equipment:

- **Buy with points:** everyone spends the same points on weapons, bows, armor, power-ups and food. Three builds can be saved.
- **Your own items:** pick from what you carry right now. Nothing is used up.
- **Same kit** or **Random kit.**

After each round of a duel or team fight you are back at the equipment screen. Points, weapon damage, goal, arena and bot skill are set in the same window.

When the last one standing wins the round, a ring of fire closes in during the last 30 seconds. Stay inside.

In modes with equipment, power orbs appear in the arena: health, speed, power and guard. The host can switch them off.

## Arenas

Coliseum, Sky Islands (with jump pads), Ruins, Crossing, Volcano (lava and geysers) and the real island around you. Push-Off and Football have their own.

## Keys

`F8` opens the arena menu. The host starts matches; everyone picks a team or watches there.

## Settings

Start the game once, then edit `com.kyzanaa.muckello.cfg` in `BepInEx/config`: menu key, time for the equipment screen, menu size, amount of particles, sound volume.

## Good to know

- While a match runs, the clock of the world stands still and no new monsters appear.
- With [MuckTD](https://github.com/Seyidkilic/MuckTD) installed, a match cannot start during a wave, and its Core display is hidden for fighters.
- Not available in the game's own Versus mode.

## Install

Use a mod manager, or install BepInEx for Muck and copy `plugins/MuckEllo.dll` into `BepInEx/plugins`.

## Building from source

`dotnet build -c Release` builds the DLL and copies it into the game's plugins folder. If Muck is not in the default Steam folder, set `MuckDir` in `MuckEllo.csproj`. `package.ps1` makes the zip. The sounds are made by `Art/make_sounds.py`.

Made by Kyzanaa.
