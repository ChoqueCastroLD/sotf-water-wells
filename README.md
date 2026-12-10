# Water Wells

Dig a hole with the shovel until water seeps in, frame it with three logs, and you have a well: clean water to drink and to fill your flask or pot, wherever you decide to live. Then build it up, step by step, into a stone well with a roof, a windlass and a trough that waters your animals and your garden.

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

- A log well holds about eight drinks. Every drink or flask lowers the water, and you can see the level go down.
- Ground water seeps back in, one drink every 45 seconds, twice as fast while it rains.
- When the well is empty you cannot drink until some water is back.
- In winter a log well freezes over. You cannot drink from it until spring; build the stone wall to keep it open.

## Building it up

Each step is built in place. Stand at the well holding the material, and its blueprint appears. If you walk away without starting it, it goes away after a few seconds. Bring the rest of the material like any other structure.

| Step | Hold | Costs | What it gives |
|---|---|---|---|
| Stone wall | a stone | 10 stones | 16 drinks, one back every 25 s, never freezes |
| Windlass and roof | a log | 3 logs, 4 sticks, 1 rope | 24 drinks, one back every 20 s, a bucket on a rope |
| Trough | a log | 1 log | a trough you fill with the windlass |

![A roofed stone well with its windlass, tipping a bucket into the trough](screenshots/3-windlass.png)

**The trough.** Look at the windlass crank and press E. The bucket goes down into the well, comes back up full and is tipped into the trough. One bucket costs one drink from the well, and the trough holds six buckets. Rain fills it slowly too.

- **Animals** take a trough with water for a drinking place, like a stream, and come to drink from it. Each visit lowers the water.
- **Garden beds** within a few metres water themselves from the trough. This needs the Garden Beds mod 2.1.4 or later.
- **In winter** the trough freezes solid. Animals and beds cannot drink from it, and you cannot crank water into it, until spring.

Wells, their upgrades, half-built blueprints and the water in wells and troughs are saved with your game. A well is a structure like any other and can be destroyed.

## Multiplayer

The host decides where wells are dug, which blueprints appear and how much water wells and troughs hold, so every player sees the same holes, upgrades, water levels and bucket. Clients dig, build, crank and drink exactly like the host.

Works on dedicated servers: install it on the server and on every player.

## Install

Copy the contents of the zip into the game folder, so that `Mods/WaterWells.dll` and `Mods/WaterWells/manifest.json` end up in the game's `Mods` folder.

## Building

`dotnet build -c Release`. The project expects the game in the default Steam folder; pass `-p:GameDir=...` if yours is elsewhere. The release zip is written to `ReleaseBuild/`.

## License

MIT
