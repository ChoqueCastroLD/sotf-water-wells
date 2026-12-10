# Water Wells

Dig a hole with the shovel until water seeps in, frame it with three logs, and you have a well: clean water to drink and to fill your flask or pot, wherever you decide to live.

![A finished well](screenshots/1-well.png)

Single player and multiplayer. Every player needs the mod. Requires [RedLoader](https://github.com/ToniMacaroni/RedLoader) 0.8.6.

## How it works

1. **Dig.** Use the shovel on flat ground, several times in the same spot. The dirt you take out piles up beside the hole.
2. **Water seeps in.** After six digs the hole is deep enough: muddy water seeps into it, and the blueprint of the well appears over it.
3. **Frame it.** Bring three logs to the blueprint, like any other structure.
4. **Drink.** The logs go up around a ring of stones, and the well fills with clean water. Drink from it, or hold your flask or pot and fill it there.

![Water seeping into a fresh hole, with the blueprint of the well](screenshots/2-blueprint.png)

There is no new menu and no blueprint in the book: the well comes from digging. It only works where a well makes sense, so you cannot dig one in water, on a steep slope, on top of a stump, rock or building, or right next to another well. A hole you stop digging is forgotten after ten minutes, and cancelling the blueprint fills the hole back in.

## The water

- A full well holds about eight drinks. Every drink or flask lowers the water, and you can see the level go down inside the stones.
- Ground water seeps back in, one drink every 45 seconds, twice as fast while it rains.
- When the well is empty you cannot drink until some water is back.
- It never freezes. In winter, when rain catchers stop working, wells still give water.

Wells and half-built blueprints, with their water level, are saved with your game. A well is a structure like any other and can be destroyed.

## Multiplayer

The host decides where wells are dug and how much water they hold, so every player sees the same holes, the same blueprints and the same water level. Clients dig, build and drink exactly like the host.

Works on dedicated servers: install it on the server and on every player.

## Install

Copy the contents of the zip into the game folder, so that `Mods/WaterWells.dll` and `Mods/WaterWells/manifest.json` end up in the game's `Mods` folder.

## Building

`dotnet build -c Release`. The project expects the game in the default Steam folder; pass `-p:GameDir=...` if yours is elsewhere. The release zip is written to `ReleaseBuild/`.

## License

MIT
