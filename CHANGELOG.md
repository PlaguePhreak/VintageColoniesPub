# Changelog

Newest first. Releases are named Beta 1.0, Beta 1.1, Beta 2.0 and so on.

## Beta 1.0.5 (1.0.5)
Fights, storms, hunting and the start of a colony: the fixes approved after Test 10 (bugs 5, 6, 7, 10, Q25, R1-R4).

Fighting back
- A settler that is caught while running (the attacker keeps up with it for 10 seconds) always turns and fights if it
  has a weapon, whatever its health or job. Before, a hurt Hunter or a badly hurt settler kept running and was cut
  down from behind. Creatures on the "never fight" list (the Deepsplit shiver) are still never fought.
- A creature that hits hard (a wolf that can kill in 3 bites) only keeps a settler from fighting it alone. Beside
  another armed settler, or when caught, it fights. A weak settler alone runs to the nearest armed settler, not home.
- A settler fighting alone that is losing (it would fall before the animal does) runs to the nearest armed settler
  and shouts for help: everyone armed within 48 blocks comes. Settings: CallForHelpWhenLosing, CallForHelpRadius.

Storms
- A settler that is hit during a storm fights back wherever it is. The "stay inside" rule only stops settlers going
  out to help or starting fights.
- Settlers hide in their bed's building, the Town Hall, their work hut, or else the nearest finished building of any
  kind. With no finished building at all, everyone gathers at the Town Hall and stays together, and the colony log
  says so once per storm.
- A settler that can't reach its shelter tries again every 30 seconds, moves on to the next shelter after 3 tries,
  and in the end joins the nearest group of settlers. Before, it crouched where it was for the whole storm.

Hunting
- The Hunter only hunts animals that fight back hard (boars) with a bow ready or with others near to help
  (setting HunterSafePrey). The animal it is hunting, if it turns on the Hunter, is fought to the end.
- A Hunter at half health or below goes home to rest and stops hunting until it is well.
- The Mayor is never the Hunter while another settler can be. A Mayor already hunting hands the place over to a
  settler without a job.

Start of a colony
- The opening always has the Farmer's Hut, seeds or not, and a Hunter's Hut right after it, for meat while the first
  crops grow. Before, with no seeds the Farmer's Hut was swapped for a Fisher's or Hunter's Hut.
- A Farmer with no seeds anywhere in the colony picks fully grown wild crops within 96 blocks of its hut for their
  seeds, then sows them (setting FarmerWildCropRadius).

Crafting
- The Craftsman can now make Primitive Survival cordage, snares and deadfalls from that mod's crafting grid recipes
  (with the mod installed). They were on its list, but a list entry that names a mod never matched anything, so no hut
  made them. The Hunter keeps hunting while it waits for snares.
- The download is named createacolony_B1.0.5.zip.

## Beta 1.0.4 (1.0.4)
- Settlers no longer sleep in traders' beds. A bed under a land claim that is not the colony's and belongs to no
  player (a trader's house) is never a settler's, even when the game's list of generated buildings misses the house.
- A bed outside the colony's own buildings only counts within 64 blocks of the Town Hall (setting BedMaxDistance).
  Settlers already in such a bed look for another.
- The download is named createacolony_B1.0.4.zip.

## Beta 1.0.3 (1.0.3)
- Settlers fight bears together. When a bear hurts a settler or walks onto colony land, every armed adult settler
  within 64 blocks drops their work and fights it; the player counts as one of the fighters. A settler alone still
  runs, and anyone under 30% health still breaks off and hides. Before, bears were on the "never fight" list, so
  settlers only ran and got caught. Settings: GroupFightCodes, GroupFightRadius (64), GroupFightMinFighters (2).
- The download is named createacolony_B1.0.3.zip.

## Beta 1.0.2 (1.0.2)
Fixes from the deep code review of Beta 1.0. The download is named createacolony_B1.0.2.zip. It has the 1.0.1
firewood recipes too.

Crashes and errors
- An error in one of the mod's timers no longer stalls the whole world: each colony and each step of its tick is
  checked on its own, and the log gets one line a minute about it.
- A settler whose task hits an error rests that task for a minute instead of failing every tick.
- Uses the game's current calls where it used ones the game marks as old, ready for the next game version.
- At world load the log lists any part of the game or another mod the mod could not find (doors, food shelves,
  bloomery, stone oven and so on), so a quietly missing feature has a clue.

Saves and settings
- A colony that cannot be loaded stays on the colony list with a copy of its data kept, so a later fix can bring it
  back. Players are told in chat.
- Quest progress that cannot be loaded is kept aside before a fresh quest book starts.
- A settings file with a typo is kept as a backup (createacolony.json.broken-date-time), the defaults are used, and
  players are told in chat. Before, the typo wiped every setting.
- Each colony saves on its own, so an error in one never stops the others being saved.
- New short settings file ModConfig/createacolony-main.json with the 52 settings players change most. Its values
  win over the same ones in createacolony.json, which still has every setting.

Settler jobs
- A worker the Bailiff lent out keeps its real job when it also goes part time or helps in a food emergency. The
  loan has its own saved note now (older saves move over on load).
- Lent workers go home when their time is up even with no Bailiff on duty.
- When a hut is taken down or removed, workers away from it (lent out or part time) let it go too, instead of
  coming back to a hut that is gone.
- Giving a settler a job by hand (or the Mayor or the Cook's apprentice rules doing it) ends any part time, so
  the new job sticks. Taking a part-timer off a hut takes only that part-time place.
- Food emergency places are saved, so they are taken back when the emergency ends, also after a reload.
- Bags follow a settler's real job: a Hunter away part time keeps its quiver.

Speed
- New Town Hall switch on Settings, Town: "Everyone works while you are away" (on). Off: only outdoor workers keep
  going when no player is near. At most 12 settlers work far out at once (FarWorkMaxSettlers), outdoor jobs first.
- The colony's chests, beds and fires are looked up once a second and shared, not once per check.
- Quests are checked once per refresh, and the quest book is only sent when something in it changed.
- Explorer cave lists and finished field trips are trimmed to their newest entries once a day. Ore sites, ruins
  and dead settlers are kept (miners, map markers, families and graves use them).

Tidying
- BerryGardenSize works: a Farmer's Hut plants up to 12 berry bushes along its fields and around the hut
  (0 = none). The unused MaxConcurrentPathRequestsPerColony setting is gone.
- One copy of each text line (1,347 repeated lines removed; what players see is unchanged).
- Unused code removed, and two code files named after tests renamed by what they do.

## Beta 1.0.1 (1.0.1)
- Firewood works in place of planks for the Town Hall, Warehouse, Royal Mint, Drop-off, Courier's Station,
  Healer's Station and Grave plot, like it already did for every worker hut. The plank recipes still work.
  The download is named createacolony_B1.0.1.zip.

## Beta 1.0 (1.0.0)
- First Beta release, single-player. The download is named createacolony_B1.0.0.zip (B for Beta).
- Raids and the Restless (zombies) are off in new colonies. Turn them on with the Raids button and the Restless
  button on the Town Hall's Settings tab. Colonies from older worlds keep their own settings.

## 0.229.0 (development build)
- The map marker icons are back to the earlier set made from game-icons.net pictures, credited in the README and
  THIRD_PARTY_NOTICES.md. The 0.228.0 icons are gone.

## 0.228.0 (development build)
- New map marker icons, all drawn for this mod: 24 simple pictures (pickaxe, paw, apple, skull...) with letters
  in the corner to tell things apart ("Cu" for copper, "W" for wolf). The old icons from game-icons.net are gone.
  Markers already on the map pick up the new icons.
- Buildings have no top level any more: they go as high as their build pack has level files (around 5 is
  recommended; the Boarding House stays at 2). Force upgrade still stops at level 5.
- Paintings taken out for now: the painting block, blank canvas, dye recipes and all 22 pictures are gone.
  Settlers and the priest no longer hang paintings; the other home decorations stay. Art comes back later.

## 0.227.0 (development build)
- Settlers, children, bandits and the Restless use only the game's own player model and animations. The old
  VS Village body files are gone (the mod is about 3 MB smaller). Settlers look and move as before.

## Before the Beta (development builds up to 0.226.0)
Everything listed under "In the Beta" in [ROADMAP.md](ROADMAP.md) was built during development and is being
tested for the first Beta release.
