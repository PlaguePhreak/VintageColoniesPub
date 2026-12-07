VINTAGE COLONIES - EXAMPLE BUILD PACK
=====================================

This folder shows how a build pack is laid out. It has no builds in it.

HOW TO MAKE YOUR OWN PACK
1. Copy the "examplepack" folder into:
       VintagestoryData\ModConfig\createacolony\blueprints\
2. Rename it to your pack's id. Use only small letters and numbers, no spaces
   (for example "mypack").
3. Open packinfo.json in Notepad and change the name, author and description.
   The name is what players see on the Builder's Wand.
4. Put your WorldEdit exports in the building folders, named level1.json,
   level2.json and so on. There is no top level; around 5 levels is
   recommended. No gaps: without level2.json the building stops at level 1.
   (The Boarding House has at most 2 levels.)
5. In game, type /colony reloadblueprints, open the Builder's Wand, go to
   Change pack and pick your pack.

MAKING A BUILD
- Turn on /colony handplace on, so you can put the hut block down by hand.
- Put the building's own hut block (or the Town Hall block) where it should sit.
- Level 1 only: bury a Ground floor marker in the ground layer of the yard or
  path, and put a Front of build marker at the outer end of the path to the
  front door. Both are in the creative inventory under Vintage Colonies.
- Leave chests empty.
- Export: /we ms at one bottom corner (include the ground layer), /we me at the
  opposite top corner, then /we export mybuild. The file goes to
  VintagestoryData\WorldEdit\mybuild.json.

BUILDING FOLDER NAMES
townhall, warehouse, builder, residence, boardinghouse, tavern, market,
farmer, forester, gatherer, hunter, fisher, composter,
chickencoop, piggery, shepherd, goatherd, herdsman, apiary,
sawmill, fletcher, cook, bakery, butcher,
charcoalburner, smelter, blacksmith, armourer, weaponsmith, mint,
potter, craftsman, stonemason, tannery, tailor, jeweller,
prospector, miner, quarry,
church, graveyard, archive, school, explorer, guardtower, barracks

OPTIONAL
- A second design of a building: a subfolder inside its folder, for example
  residence\medium\level1.json. Players pick it with Next type.
- Mine pieces: a "mineshaft" folder with entrance.json, level.json,
  straight.json, tee.json, corner.json and cross.json.
- Buildings your pack has no file for place just their hut block.

This folder is made again only if you delete it.
