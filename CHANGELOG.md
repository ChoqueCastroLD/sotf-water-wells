# Changelog

## 2.1.6
- Runs only on the official RedLoader. On the Modstoke loader it now stays off and says so in the log: "This mod requires official RedLoader, you can install it using the SOTF Mods Launcher at https://sotf-mods.com/launcher".

## 2.1.5
- Kelvin, Virginia, cannibals, animals and thralls walk around a well now, as they do around the game's own furniture. They used to walk right through the water.

## 2.1.4
- Fixed: wells stayed standing when you quit to the title and loaded another save, started a new game or joined a server without closing the game. They never got into a save.

## 2.1.3
- Fixed: a well (with its roof, windlass and wall) appeared in every shot of the ending cutscene. The blueprint templates were left visible at the centre of the map, where the game stages that cutscene.

## 2.1.2
- Drinking from a well or its bucket only takes E while you look at the water. On servers it took E from anything within a few metres of the well.

## 2.1.1
- Multiplayer: a player joining asks the host again (a few times) until everything has arrived, instead of missing it when the first answer gets lost.
- Multiplayer: changes to a well (digging, building, water level) are sent twice, so a lost message no longer leaves another player's well out of date.
- Multiplayer: fixed the "exception thrown while handling lost packet" errors that could fill the log during heavy network traffic.
- The host and every player need this version (the network messages changed).

## 2.1.0
- At a well with a windlass you now drink from the bucket. Cranking brings up three drinks of water from the well. Each drink, flask or pot you fill lowers the water in the bucket, and when it is empty you crank again.
- The trough is gone, and so is the bucket tipping into it. A trough already built is taken down when you load your game.
- The crank prompt shows only the key, without the stone picture.
- If a pot or flask can't be filled (for example a pot carrying compost from Garden Beds), no water is taken from the well or the bucket.

## 2.0.1
- Wells no longer make a constant background noise. The windlass used a creaking-wood ambience and a rope-slide loop that never stopped once started. It now plays short sounds only: the rope when the bucket goes down, a splash in the well, and water pouring into the trough.
- A trough blueprint saved at the moment it was finished no longer comes back as a finished blueprint with nothing built.

## 2.0.0
The well grows with your base. Each step is built in place, with what you hold in your hands, and each one makes the well more useful.

- **Stone wall** (10 stones). Stand at a finished well holding a stone and the blueprint of a stone wall appears around it. The wall replaces the log frame: the well holds twice the water (16 drinks), refills faster (one drink every 25 s) and no longer freezes in winter, because its water lies deep under the stones.
- **Windlass and roof** (3 logs, 4 sticks, 1 rope). Hold a log at a walled well. Two posts, a shingled roof, an axle and a bucket on a rope. The well holds 24 drinks and refills every 20 s.
- **Trough** (1 log). Hold a log at a well with a windlass. Look at the crank and press E: the bucket goes down, comes up full and is tipped into the trough.
  - **Animals:** deer, rabbits and other animals come to drink from a trough with water in it, as they would at a stream. Hunt from your doorstep.
  - **Gardens:** with Garden Beds 2.1.4 or later, garden beds within a few metres of the trough water themselves from it.
  - **Rain:** rain slowly fills the trough as well.
- **Winter:**
  - A plain log well freezes over: you cannot drink from it until spring. A stone well keeps giving water.
  - The trough freezes solid in winter: no animals, no garden water, no cranking.
- Blueprints appear only while you stand at the well holding the right material, and disappear a few seconds after you walk away if you did not start them. Started blueprints are kept with the save.
- Stones and logs drop into place as you add them. The axle turns and the rope plays out while the bucket goes down and up.
- New, hand-made models for every part: dressed stones with chinking, timber posts and roof, a wooden bucket and a bark-sided trough.
- Multiplayer and dedicated servers: every player sees the same upgrades, water levels, trough and bucket. Clients build, crank and drink like the host.

## 1.1.2
- Fixed a crash to desktop when cooking with a pot on a fire (or using any other water the game offers) while the mod was installed.
- Filling a pot or flask at a well works again: with one in hand, E fills it instead of drinking, and the fill always finishes.
- Pressing E away from a well no longer reaches it: a well only answers when you stand at it.

## 1.1.1
- Works on dedicated servers: install it on the server and on every player. The server now loads the mod, keeps the dig sites, blueprints and water levels, refills the wells and restores them from the save, and answers every player's digs and drinks.

## 1.1.0
- The well is now a ring of weathered stones inside the log frame, with the water sitting low inside it, so it reads as a real well from any distance.
- Wells can no longer be dug on top of stumps, rocks, buildings or other objects, only on open ground.
- Drinking or filling a flask picks the well you are standing at, even with two wells close together.
- Fixed a rare double drink when pressing E very fast.
- Fixed half-built wells sometimes saving the wrong number of logs.
- A hole dug next to an older blueprint no longer creates a second, overlapping site.
- Lighter on performance: the water template is looked up once instead of every frame until found.

## 1.0.0
- First release.
