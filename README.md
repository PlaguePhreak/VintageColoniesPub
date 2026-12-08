# Vintage Colonies

A Vintage Story mod inspired by MineColonies. Found a colony, recruit settlers, and watch what you started grow
on its own: settlers build, farm, hunt, craft, haul and stand guard, and a Mayor plans the town.

## Status
- **Beta, in testing.** The current release is Beta 1.0 (version 1.0.0). Later releases will be Beta 1.1, Beta 2.0 and so on.
- Most features are built but are still being tested in long games, so expect bugs.
- Single player comes first. Multiplayer is planned for later.

## What you need
- **Vintage Story 1.22**
- **VS Roofing** (required): the builds that come with the mod use its roofs.

## Suggested mods
Each one adds something extra. Install them yourself from their own pages.
- **Butchering**: needed for the Butcher's Hut. Without it the hut is turned off.
- **From Golden Combs**: the Beekeeper works its ceramic and Langstroth hives.
- **Coinage**: adds the Royal Mint, and one of your own coins can be the colony's money.

## Works with
- Better Ruins (the Explorer loots ruins)
- Primitive Survival (traps, fish traps and jerky)
- Stone Bake Oven, Food Shelves, Expanded Foods and A Culinary Artillery (the Cook uses them)
- Smithing Plus (the Blacksmith repairs tools; not fully tested)

The mod will not start alongside VS Village.

## Install
Download the mod from its mod page and put the zip in your Vintage Story `Mods` folder. Do not unzip it.
This GitHub page is where you can read the code and see what is planned.

## Getting started
1. Craft a **Builder's Wand**: flint on a stick.
2. Craft a **Town Hall**: 8 planks around a Builder's Wand (the wand is used up, so make a second one).
3. Right-click the ground with the wand, pick Town Hall and press Accept. This founds your colony and claims the
   land around it.
4. A few settlers arrive. One becomes the **Mayor**, who puts down the first buildings and gives everyone a job.
5. Builders put each building up from its design. Keep some food near the Town Hall for the first days.
6. Open the Town Hall to see your settlers, jobs, requests, the town map and the settings.

You can also place huts yourself with the Builder's Wand, and turn the Mayor's choices on or off.

## What's in the mod
**Settlers**
- Settlers eat real meals, sleep in beds, keep warm in winter and shelter from storms.
- Skills that grow with work, traits, happiness, families and children who grow up.
- They walk, swim and climb ladders like a player and carry a light in the dark.

**Jobs and huts**
- Over 40 jobs, from Builder, Farmer, Forester and Gatherer to Potter, Smelter, Blacksmith, Cook, Hunter,
  Beekeeper, herders, Teacher, priests and more.
- Each hut levels up with a new design, and every hut block shows a small scene of its job.
- Workers ask for what they need, couriers bring it, and huts make things for each other.

**The Mayor**
- Picks, places, staffs and upgrades buildings so the colony grows by itself.
- Paint zones on the town map (farming, industry, homes) and the Mayor builds inside them.

**Building**
- Builders build from WorldEdit designs, block by block, and gather or ask for the materials.
- Two build packs come with the mod, and you can add your own (see below).

**Food, farming and crafting**
- Fields you shape yourself, crop rotation, watering, gardens at home, animals and bees.
- Crafting you can watch: smithing on the anvil, knapping, clay forming and pit kilns.
- The colony works through the ages to its first copper tools and beyond.

**Defence**
- Guard towers, ranged guards, a Rally Banner, and settlers who fight back as a group.
- Raids by outlaws, wolves and the Restless (zombies). Turn them on or off in the Town Hall settings.

**Town life**
- Market, Tavern, Church, School, Graveyard, research at the Archive, and a quest book with hundreds of quests.

## Your own build packs
A build pack is a folder of WorldEdit designs. Put a folder with a `packinfo.json` (name, author and description)
in `ModConfig/createacolony/blueprints/` and it shows on the Builder's Wand. The mod copies an **Example pack**
to `ModConfig/createacolony/Example pack/` the first time it runs, with a read-me and the folder layout to copy.
Each building has one file per level (`level1.json`, `level2.json`, ...). There is no top level: a building
goes as high as its pack has files. Around 5 levels is recommended (the Boarding House has at most 2).
Type `/colony reloadblueprints` to load a new pack without restarting.

The mod comes with **Default Test 1** (the starting pack) and **Plague's Pack**.

## Settings
- Most choices are switches on the Town Hall's Settings tab, for each colony.
- The settings players change most are in `ModConfig/createacolony-main.json`. Its values win.
- Every setting is in `ModConfig/createacolony.json`.

## Report a bug
Open an issue on this page: [Issues](https://github.com/PlaguePhreak/VintageColoniesPub/issues). Please say what
happened and attach:
- the colony report: type `/colony report` in game, then attach the newest file from
  `VintagestoryData/ModData/createacolony/reports/`
- the game's server log from `VintagestoryData/Logs/`

## Credits and licence
- Made by PlaguePhreak.
- Player Corpse by DArkHekRoMaNT (MIT) is built in. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
- Map marker icons are made from icons by Lorc, Delapouite and others at [game-icons.net](https://game-icons.net),
  under [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
- The code will be released under the MIT licence with the Beta.

## More
- [ROADMAP.md](ROADMAP.md): what is in the Beta and what comes next.
- [CHANGELOG.md](CHANGELOG.md): what changed in each release.
