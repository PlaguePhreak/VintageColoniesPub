"""
Hut blocks as small scenes of their job (design doc 8P4YdoDaViZh7DS3udEY4v, PlaguePhreak 2026-12-07: "each one is its own
unique design, which we can take one look at and instantly know what the hut is", like MineColonies' hut blocks).
Our own designs, built from the game's textures. The front of every scene faces south (+z), like the old models.

Writes assets/createacolony/shapes/block/<hut>.json and puts the same textures in the hut's block type, so the
block type and the shape agree. These replaced the old crate models (hut_models.py and friends, deleted). Markers,
graves and the carried bodies are in tools/models/marker_models.py, hand items in tools/models/item_models.py.

Usage: python3 tools/models/hut_scenes.py [hut ...]     (no names: all)
Preview: python3 tools/models/render_shape.py /tmp/huts.png assets/createacolony/shapes/block/<hut>.json ...
"""
import json, os, re, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from item_models import box, game_tex, recolour  # noqa: E402
import numpy as np  # noqa: E402
from PIL import Image  # noqa: E402

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SHAPES = os.path.join(REPO, "assets", "createacolony", "shapes", "block")
BLOCKTYPES = os.path.join(REPO, "assets", "createacolony", "blocktypes")

T = {  # the game textures the scenes use, by short name
    "tabletop": "game:block/wood/table/aged/top", "tableside": "game:block/wood/table/aged/sides",
    "legs": "game:block/wood/table/aged/legs", "planks": "game:block/wood/planks/aged1",
    "oak": "game:block/wood/planks/oak1", "debarked": "game:block/wood/debarked/oak",
    "aged": "game:block/wood/debarked/aged", "bark": "game:block/wood/bark/oak", "trunk": "game:block/wood/treetrunk/oak",
    "chest": "game:block/wood/chest/aged/sides", "chestlid": "game:block/wood/chest/aged/lid",
    "chestcorner": "game:block/wood/chest/aged/corners", "crate": "game:block/wood/crate/aged-sides",
    "label": "game:block/wood/crate/label-building", "barrellid": "game:block/wood/barrel/lid",
    "firewood": "game:block/wood/firewood/aged/side", "firewoodend": "game:block/wood/firewood/aged/north",
    "bucket": "game:block/wood/bucket/aged-sides", "bedside": "game:block/wood/bed/normal/side1",
    "bedtop": "game:block/wood/bed/normal/top1", "blanket": "game:block/wood/bed/normal/blanket/blueplaid-head",
    "greenblanket": "game:block/wood/bed/normal/blanket/greenplaid-head", "pillow": "game:block/wood/bed/normal/pillow",
    "mattress": "game:block/wood/bed/normal/matress", "hay": "game:block/hay/normal-side", "haytop": "game:block/hay/normal-top",
    "red": "game:block/cloth/linen/red", "blue": "game:block/cloth/linen/blue", "brown": "game:block/cloth/linen/brown",
    "white": "game:block/cloth/linen/white", "orange": "game:block/cloth/linen/orange", "green": "game:block/cloth/linen/green", "gray": "game:block/cloth/linen/gray",
    "leaf": "game:block/cloth/basic/green", "burlap": "game:block/cloth/burlap/sides",
    "burlapstitch": "game:block/cloth/burlap/sides-stiches", "paper": "game:block/cloth/paper/blank-small",
    "rope": "game:block/cloth/reedrope", "leather": "game:block/leather/plain",
    "stone": "game:block/stone/rock/granite1", "cobble": "game:block/stone/cobblestone/granite1",
    "flint": "game:block/stone/flint", "soil": "game:block/soil/fertmedium", "farmland": "game:block/soil/ferthigh",
    "candle": "game:block/candle", "iron": "game:block/metal/ingot/iron", "copper": "game:block/metal/ingot/copper",
    "brass": "game:block/metal/ingot/brass", "gold": "game:block/metal/ingot/gold", "ceramic": "game:block/clay/ceramic",
    "charcoal": "game:block/coal/charcoal", "ember": "game:block/coal/ember", "fur": "game:block/cloth/fur/brown",
    "rawhide": "game:block/cloth/rawhide", "pelt": "game:block/cloth/pelt", "ovenbase": "game:block/clay/oven/base",
    "oveninside": "game:block/clay/oven/inside", "ovenlintel": "game:block/clay/oven/lintel", "ash": "game:block/clay/oven/ashes",
    "redclay": "game:block/clay/redclay", "blueclay": "game:block/clay/blueclay", "fireclay": "game:block/clay/fireclay",
    "firebrick": "game:block/clay/brick/fire3", "peat": "game:block/soil/peat", "earth": "game:block/soil/fertlow",
    "bone": "game:block/creature/bone",
    "fish": "createacolony:block/scenes/fish",
    "bread": "createacolony:block/scenes/bread", "stew": "createacolony:block/scenes/stew", "banner": "createacolony:item/rallybanner/banner",
    "barrel": "game:block/wood/barrel/sides", "barreltop": "game:block/wood/barrel/top-lid",
    "rawmeat": "game:item/food/meat/raw", "smoked": "game:item/food/meat/smoked",
    "bloombase": "game:block/clay/bloomery/base", "bloomfront": "game:block/clay/bloomery/front",
    "bloomchimney": "game:block/clay/bloomery/chimney",
    "anvil": "game:block/metal/anvil/iron", "grind": "game:block/stone/grindstone/sandstone",
    "chain": "game:block/metal/armor-generic/chain-iron", "plate": "game:block/metal/armor-generic/iron",
    "emerald": "game:block/stone/gem/emerald", "ruby": "game:block/stone/gem/ruby", "quartz": "game:block/stone/gem/quartz",
    "polished": "game:block/stone/polishedrock/granite", "limestone": "game:block/stone/polishedrock/limestone",
    "cutstone": "game:block/stone/brick/granite1", "andesite": "game:block/stone/rock/andesite1",
    "rubble": "game:block/stone/rubble", "gravel": "game:block/stone/gravel/granite", "ore": "createacolony:block/scenes/ore",
    "wool": "game:block/cloth/wool/white1", "egg": "game:block/wood/henbox/egg", "henbox": "game:block/wood/henbox/sides",
    "trough": "game:block/wood/trough/large/wood", "feed": "game:block/wood/trough/large/grain-mixed",
    "pig": "createacolony:block/scenes/pig", "pinkdark": "createacolony:block/scenes/pig-dark", "black": "game:block/black",
    "yellow": "game:block/cloth/linen/yellow", "skep": "game:block/reed/beehive/hive-reed", "honey": "game:block/reed/beehive/honeycomb",
    "map": "createacolony:block/scenes/map", "rust": "createacolony:block/scenes/rust",
    "bandage": "game:item/medicine/linen/plain", "slate": "game:block/stone/rock/slate1",
    "altarfront": "game:block/stone/altar/front", "altartop": "game:block/stone/altar/top", "altarside": "game:block/stone/altar/left",
    "shelf1": "game:block/wood/bookshelves/shelf1", "shelf2": "game:block/wood/bookshelves/shelf2",
    "shelfside": "game:block/wood/bookshelves/sides", "shelftop": "game:block/wood/bookshelves/updown",
    "ledgercover": "createacolony:item/books/ledger-cover", "pages": "createacolony:item/books/pages",
}

B = box


def legs4(x1, z1, x2, z2, y2, w=1.2, tex="legs", y1=0, name="Leg"):
    return [B(f"{name}{i}", (x, y1, z), (x + w, y2, z + w), tex)
            for i, (x, z) in enumerate([(x1, z1), (x2 - w, z1), (x1, z2 - w), (x2 - w, z2 - w)])]


def town_hall():
    # A lectern with the open colony ledger, a small bell in a frame, and the colony banner on a pole.
    tilt = ((8, 11.5, 8), 18, 0, 0)
    return [
        B("Foot", (4.5, 0, 5), (11.5, 1, 11), "planks"),
        B("Post", (6.8, 1, 7), (9.2, 11, 9.4), "aged"),
        B("Brace", (5.5, 1, 7.6), (10.5, 2, 8.8), "aged"),
        B("Desk", (3.5, 11, 4.5), (12.5, 11.8, 12), {"*": "tableside", "up": "tabletop"}, rot=tilt),
        B("Lip", (3.5, 11.8, 11.4), (12.5, 12.4, 12), "tableside", rot=tilt),
        B("LedgerLeft", (4.3, 11.8, 5.4), (8, 12.3, 11), {"*": "ledgercover", "up": "pages"}, rot=tilt,
          uv={"up": [0, 0, 16, 16]}),
        B("LedgerRight", (8, 11.8, 5.4), (11.7, 12.3, 11), {"*": "ledgercover", "up": "pages"}, rot=tilt,
          uv={"up": [0, 0, 16, 16]}),
        B("Ribbon", (7.8, 12.3, 10.6), (8.2, 12.35, 12.6), "red", rot=tilt),
        # bell frame, back right
        B("BellPostL", (10.6, 0, 1.4), (11.4, 14, 2.2), "aged"),
        B("BellPostR", (14.6, 0, 1.4), (15.4, 14, 2.2), "aged"),
        B("BellBeam", (10.2, 14, 1.2), (15.8, 15, 2.4), "aged"),
        B("BellTop", (12.2, 12.6, 1.0), (13.8, 13.6, 2.6), "brass"),
        B("Bell", (11.7, 10.4, 0.6), (14.3, 12.6, 3.0), "brass"),
        B("BellLip", (11.4, 9.9, 0.3), (14.6, 10.4, 3.3), "brass"),
        B("Clapper", (12.75, 9.3, 1.55), (13.25, 9.9, 2.05), "iron"),
        B("BellHook", (12.8, 13.6, 1.6), (13.2, 14, 2.0), "iron"),
        # banner pole, back left
        B("PoleFoot", (0.6, 0, 0.6), (3.0, 1, 3.0), "cobble"),
        B("Pole", (1.3, 1, 1.3), (2.3, 21, 2.3), "aged"),
        B("PoleTip", (1.5, 21, 1.5), (2.1, 22.2, 2.1), "gold"),
        B("Bar", (2.3, 19.6, 1.4), (8.4, 20.3, 2.2), "aged"),
        B("Banner", (2.6, 12.6, 1.65), (8.2, 19.6, 1.95), {"north": "banner", "south": "banner", "*": "red"},
          uv={"north": [16, 0, 0, 16], "south": [0, 0, 16, 16]}),
    ]


def builder():
    # A workbench with a plan pinned on its back board, a hammer and a saw on top, planks on the shelf below.
    return [
        *legs4(1, 3, 15, 13, 10),
        B("Shelf", (1.6, 3, 3.6), (14.4, 3.8, 12.4), "planks"),
        B("Top", (0.5, 10, 2.5), (15.5, 11.2, 13.5), {"*": "tableside", "up": "tabletop"}),
        B("BoardPostL", (1, 11.2, 2.6), (2.2, 21, 3.8), "legs"),
        B("BoardPostR", (13.8, 11.2, 2.6), (15, 21, 3.8), "legs"),
        B("Board", (2.2, 12.5, 2.9), (13.8, 20.5, 3.5), "oak"),
        B("Plan", (3.2, 13.4, 3.5), (10.6, 19.6, 3.6), "paper", uv={"south": [0, 0, 16, 14]}),
        B("PinA", (3.6, 19, 3.6), (4.2, 19.6, 3.8), "copper"),
        B("PinB", (9.6, 19, 3.6), (10.2, 19.6, 3.8), "copper"),
        B("SquareUp", (11.4, 14.2, 3.5), (12.1, 19.4, 3.8), "brass"),
        B("SquareArm", (12.1, 14.2, 3.5), (13.4, 14.9, 3.8), "brass"),
        B("HookA", (11.5, 19.4, 3.4), (12.0, 19.9, 3.9), "iron"),
        B("HammerHandle", (3, 11.2, 9), (9, 11.8, 9.7), "debarked", rot=((6, 11.5, 9.35), 0, -20, 0)),
        B("HammerHead", (8.3, 11.2, 8), (9.6, 12.6, 11.6), "iron", rot=((6, 11.5, 9.35), 0, -20, 0)),
        B("SawBlade", (9.5, 11.2, 5.2), (14.6, 11.4, 8.6), "iron"),
        B("SawHandle", (13.8, 11.2, 5.4), (15.4, 12.2, 8.4), "oak"),
        B("Pencil", (4, 11.2, 5), (7.5, 11.6, 5.4), "debarked"),
        B("Plank1", (2, 3.8, 5), (14, 4.8, 8), "oak"),
        B("Plank2", (2, 4.8, 5.2), (14, 5.8, 8.2), "planks"),
        B("Plank3", (2.4, 3.8, 8.4), (13.6, 4.8, 11.4), "planks"),
        B("Nails", (10.6, 4.8, 8.8), (12.8, 6.2, 11), "bucket"),
    ]


def residence():
    # A small bed with a plaid quilt and a pillow, a stool with a candle beside it.
    return [
        B("Headboard", (0.6, 0, 1), (11.4, 9, 2.2), "bedside"),
        B("Footboard", (0.6, 0, 13.8), (11.4, 6, 15), "bedside"),
        B("RailL", (0.6, 1.5, 2.2), (1.6, 4.5, 13.8), "bedside"),
        B("RailR", (10.4, 1.5, 2.2), (11.4, 4.5, 13.8), "bedside"),
        B("Mattress", (1.6, 3, 2.2), (10.4, 6, 13.8), {"*": "mattress"}),
        B("Quilt", (1.3, 4.5, 6), (10.7, 6.8, 13.9), {"*": "blanket", "up": "blanket"}, uv={"up": [0, 0, 16, 16]}),
        B("Pillow", (2.6, 6, 2.6), (9.4, 7.8, 5.6), "white"),
        B("StoolTop", (11.8, 5.5, 9.2), (15.6, 6.4, 13), "planks"),
        *legs4(12, 9.4, 15.4, 12.8, 5.5, w=0.8, tex="planks", name="StoolLeg"),
        B("Holder", (12.9, 6.4, 10.3), (14.5, 6.9, 11.9), "brass"),
        B("Candle", (13.3, 6.9, 10.7), (14.1, 9.6, 11.5), "candle"),
        B("Wick", (13.6, 9.6, 11.0), (13.8, 10.1, 11.2), "charcoal"),
        B("Rug", (11.5, 0, 1.5), (15.5, 0.2, 8.5), "red"),
    ]


def warehouse():
    # A big chest with a crate on top, a tied sack, and a tally board on a post.
    return [
        B("Chest", (0.8, 0, 5), (11.2, 6.5, 13.5), {"*": "chest", "up": "chestlid"}),
        B("ChestLid", (0.6, 6.5, 4.8), (11.4, 8.5, 13.7), {"*": "chestlid"}),
        B("Latch", (5.3, 5, 13.5), (6.7, 7.2, 13.9), "iron"),
        B("BandL", (2.2, 0, 4.9), (2.8, 8.6, 13.8), "iron"),
        B("BandR", (9.2, 0, 4.9), (9.8, 8.6, 13.8), "iron"),
        B("Crate", (2, 8.5, 6), (9.5, 14.5, 12.5), {"*": "crate", "south": "label"}, uv={"south": [0, 0, 16, 16]}),
        B("Sack", (11.6, 0, 9), (15.6, 6, 14), {"*": "burlapstitch", "up": "burlap"}),
        B("SackNeck", (12.6, 6, 10.5), (14.6, 7.2, 12.5), "burlap"),
        B("SackTie", (12.4, 6.6, 10.3), (14.8, 7, 12.7), "rope"),
        B("SackTop", (12.2, 7.2, 10), (15, 7.8, 13), "burlap"),
        B("TallyPost", (13, 0, 2.2), (14, 13, 3.2), "aged"),
        B("TallyBoard", (10.6, 8, 3.2), (15.6, 13.5, 3.7), "oak"),
        B("TallyPaper", (11.1, 8.6, 3.7), (15.1, 13, 3.8), "paper", uv={"south": [0, 0, 16, 16]}),
        B("Barrel", (1, 0, 0.6), (5.4, 7, 4.6), {"*": "bucket", "up": "barrellid"}),
        B("BarrelHoop", (0.8, 4.6, 0.4), (5.6, 5.2, 4.8), "iron"),
    ]


def gatherer():
    # A stump with a wicker basket full of berries, mushrooms and flowers; a few more mushrooms by the stump.
    bx1, bx2, bz1, bz2 = 3.5, 12.5, 4.5, 11.5
    berries = [B(f"Berry{i}", (x, 10.3, z), (x + 1.2, 11.5, z + 1.2), c)
               for i, (x, z, c) in enumerate([(4.6, 5.6, "red"), (6, 6.4, "red"), (5, 7.6, "blue"), (6.6, 8.2, "red"),
                                             (4.8, 9.4, "blue"), (6.4, 9.8, "red"), (7.6, 5.4, "blue")])]
    return [
        B("Stump", (2.5, 0, 3), (13.5, 6, 13), {"*": "bark", "up": "trunk"}, uv={"up": [0, 0, 16, 16]}),
        B("Root1", (1.5, 0, 6), (2.5, 2, 9), "bark"), B("Root2", (13.5, 0, 7), (14.5, 1.5, 10), "bark"),
        B("BasketFloor", (bx1, 6, bz1), (bx2, 7, bz2), "rope"),
        B("BasketN", (bx1, 7, bz1), (bx2, 11, bz1 + 0.6), "rope"), B("BasketS", (bx1, 7, bz2 - 0.6), (bx2, 11, bz2), "rope"),
        B("BasketW", (bx1, 7, bz1), (bx1 + 0.6, 11, bz2), "rope"), B("BasketE", (bx2 - 0.6, 7, bz1), (bx2, 11, bz2), "rope"),
        B("Rim", (bx1 - 0.2, 10.6, bz1 - 0.2), (bx2 + 0.2, 11.2, bz2 + 0.2), "aged", skip=("down",)),
        B("HandleL", (7.6, 11, bz1 - 0.1), (8.4, 16, bz1 + 0.5), "aged"),
        B("HandleR", (7.6, 11, bz2 - 0.5), (8.4, 16, bz2 + 0.1), "aged"),
        B("HandleTop", (7.6, 16, bz1 - 0.1), (8.4, 16.8, bz2 + 0.1), "aged"),
        B("Fill", (bx1 + 0.6, 7, bz1 + 0.6), (bx2 - 0.6, 10.3, bz2 - 0.6), "leaf"),
        *berries,
        B("MushStem1", (9.4, 10.3, 6), (10.2, 11.8, 6.8), "white"), B("MushCap1", (8.8, 11.8, 5.4), (10.8, 12.6, 7.4), "brown"),
        B("MushStem2", (10.4, 10.3, 8.6), (11.0, 11.4, 9.2), "white"), B("MushCap2", (9.9, 11.4, 8.1), (11.5, 12.0, 9.7), "red"),
        B("FlowerStem", (9.3, 10.3, 9.9), (9.6, 13.6, 10.2), "leaf"), B("Flower", (8.8, 13.6, 9.4), (10.1, 14.4, 10.7), "gold"),
        B("GroundStem1", (12.8, 0, 13.6), (13.6, 1.8, 14.4), "white"), B("GroundCap1", (12.2, 1.8, 13), (14.2, 2.8, 15), "brown"),
        B("GroundStem2", (14.4, 0, 12), (15, 1.2, 12.6), "white"), B("GroundCap2", (13.9, 1.2, 11.5), (15.5, 1.8, 13.1), "red"),
    ]


def forester():
    # A chopping stump with an axe in it, split firewood, and an oak sapling in a pot.
    axe = ((7.5, 9, 8), 0, 0, -28)
    return [
        B("Stump", (2, 0, 3), (12, 8, 13), {"*": "bark", "up": "trunk"}, uv={"up": [0, 0, 16, 16]}),
        B("Root1", (1, 0, 5), (2, 2.5, 9), "bark"), B("Root2", (12, 0, 8), (13, 2, 12), "bark"),
        B("AxeHandle", (7, 7.5, 7.5), (8, 19, 8.5), "debarked", rot=axe),
        B("AxeHead", (5, 7.2, 7.6), (8.8, 9.6, 8.4), "iron", rot=axe),
        B("AxeEdge", (4.5, 7.0, 7.7), (5.2, 9.8, 8.3), "iron", rot=axe),
        B("Log1", (12.4, 0, 1), (15.6, 3.2, 9.4), {"*": "bark", "north": "trunk", "south": "trunk"},
          uv={"north": [0, 0, 16, 16], "south": [0, 0, 16, 16]}),
        B("Log2", (12.6, 3.2, 2.2), (15.4, 6, 8.6), {"*": "bark", "north": "trunk", "south": "trunk"},
          uv={"north": [0, 0, 16, 16], "south": [0, 0, 16, 16]}),
        B("Split1", (0.4, 0, 13.4), (7.8, 2.4, 15.6), {"*": "debarked", "up": "bark"}),
        B("Split2", (1.2, 2.4, 13.8), (7.2, 4.4, 15.4), {"*": "debarked", "south": "bark"}),
        B("Pot", (10.6, 0, 11), (15, 4, 15.4), "ceramic"),
        B("PotRim", (10.3, 4, 10.7), (15.3, 4.6, 15.7), "ceramic", skip=("down",)),
        B("PotSoil", (11, 4.0, 11.4), (14.6, 4.5, 15), "soil"),
        B("Sapling", (12.5, 4.5, 12.9), (13.1, 10.5, 13.5), "debarked"),
        B("Leaves1", (11, 8.4, 11.6), (14.6, 10.6, 14.8), "leaf"),
        B("Leaves2", (11.8, 10.6, 12.2), (13.8, 12.2, 14.2), "leaf"),
        B("Leaves3", (13.6, 6.8, 12.2), (15.2, 8.4, 13.8), "leaf"),
    ]


def craftsman():
    # A low knapping stone with a flint core, flakes and a finished axe head; a hafted stone axe leaning on it and a
    # stone-tipped spear on the ground in front.
    axe = ((13.2, 0, 8), 0, 0, 24)
    spear = ((8, 0.5, 14.3), 0, -8, 0)
    return [
        B("Slab", (1.5, 0, 2.5), (11.5, 3.5, 11.5), {"*": "stone", "up": "cobble"}),
        B("SlabTop", (2.5, 3.5, 3.5), (10.5, 4.3, 10.5), "stone"),
        B("Core", (3.5, 4.3, 4.5), (6.5, 6.6, 7.5), "charcoal"),
        B("CoreTop", (4.2, 6.6, 5.2), (5.8, 7.4, 6.8), "charcoal"),
        B("Flake1", (7.2, 4.3, 4.6), (8.8, 4.6, 5.8), "charcoal", rot=((8, 4.4, 5.2), 0, 30, 0)),
        B("Flake2", (6.8, 4.3, 7.6), (7.8, 4.55, 8.8), "charcoal"),
        B("Flake3", (3.6, 4.3, 8.4), (4.8, 4.55, 9.2), "charcoal"),
        B("AxeHead", (6.6, 4.3, 8.4), (10, 5.1, 10.2), "charcoal", rot=((8.3, 4.7, 9.3), 0, -20, 0)),
        B("HammerStone", (8.4, 4.3, 3.8), (10.4, 6.1, 5.8), "cobble"),
        B("AxeHandle", (12.8, 0, 7.6), (13.6, 13, 8.4), "debarked", rot=axe),
        B("AxeStone", (13.6, 10, 7.5), (16, 12.4, 8.5), "charcoal", rot=axe),
        B("AxeTie", (12.6, 10.4, 7.4), (13.8, 12, 8.6), "rope", rot=axe),
        B("SpearShaft", (0.5, 0, 13.9), (13.5, 0.8, 14.7), "debarked", rot=spear),
        B("SpearHead", (13.5, -0.1, 13.6), (15.8, 0.9, 15), "charcoal", rot=spear),
        B("SpearTie", (12.9, -0.1, 13.7), (13.7, 1.0, 14.9), "rope", rot=spear),
    ]


def farmer():
    # A small raised bed of ripening crops, a seed sack, a hoe leaning on a hay bale.
    plants = []
    for i, x in enumerate((2.4, 5.4, 8.4)):
        for j, z in enumerate((5.2, 8.6, 12)):
            h = 3.2 + ((i * 2 + j) % 3) * 0.9
            plants += [
                B(f"Stalk{i}{j}", (x + 0.7, 3, z - 0.15), (x + 1.0, 3 + h, z + 0.15), "leaf"),
                B(f"LeafA{i}{j}", (x, 3.6, z - 0.1), (x + 1.7, 3.9 + h * 0.4, z + 0.1), "leaf"),
                B(f"LeafB{i}{j}", (x + 0.75, 4.2, z - 0.8), (x + 0.95, 4.4 + h * 0.35, z + 0.8), "leaf"),
                B(f"Ear{i}{j}", (x + 0.55, 3 + h, z - 0.3), (x + 1.15, 4.6 + h, z + 0.3), "haytop"),
            ]
    hoe = ((13.6, 0, 11.2), -14, 0, 0)
    return [
        B("Bed", (1, 0, 3.4), (11, 3, 14), {"*": "soil", "up": "farmland"}),
        B("EdgeN", (0.6, 0, 3), (11.4, 3.4, 3.6), "planks"), B("EdgeS", (0.6, 0, 13.8), (11.4, 3.4, 14.4), "planks"),
        B("EdgeW", (0.6, 0, 3.6), (1.2, 3.4, 13.8), "planks"), B("EdgeE", (10.8, 0, 3.6), (11.4, 3.4, 13.8), "planks"),
        *plants,
        B("Bale", (11.8, 0, 1.4), (15.8, 5, 9.6), {"*": "hay", "up": "haytop"}),
        B("BaleTie1", (11.6, 0, 3.4), (16, 5.2, 4.0), "rope"),
        B("BaleTie2", (11.6, 0, 7.0), (16, 5.2, 7.6), "rope"),
        B("HoeHandle", (13.2, 0, 10.8), (14.0, 14, 11.6), "debarked", rot=hoe),
        B("HoeBlade", (12.4, 12.6, 9.0), (14.8, 13.2, 11.0), "iron", rot=hoe),
        B("Sack", (11.8, 0, 11.6), (15.6, 4.6, 15.4), {"*": "burlapstitch", "up": "burlap"}),
        B("SackFold", (11.6, 4.0, 11.4), (15.8, 4.8, 15.6), "burlap"),
        B("Seeds", (12.2, 4.8, 12.0), (15.2, 5.2, 15.0), "haytop"),
    ]


def R(name, f, t, tex, region, **kw):
    """A box with the same part of the texture on every face (for item textures made of several pictures)."""
    return B(name, f, t, tex, uv={k: list(region) for k in ("north", "east", "south", "west", "up", "down")}, **kw)


def ring(name, x1, z1, x2, z2, y1, y2, w, tex):
    """Four thin walls: a rim or a box with an open top."""
    return [B(name + "N", (x1, y1, z1), (x2, y2, z1 + w), tex), B(name + "S", (x1, y1, z2 - w), (x2, y2, z2), tex),
            B(name + "W", (x1, y1, z1 + w), (x1 + w, y2, z2 - w), tex), B(name + "E", (x2 - w, y1, z1 + w), (x2, y2, z2 - w), tex)]


FLESH, MARBLED = (0, 0, 8, 8), (8, 0, 16, 8)   # parts of the game's meat textures


def hunter():
    # A rack with a big hunting bow and antlers, a quiver of arrows leaning on it, and a deer pelt on the ground.
    z1, z2 = 4.4, 5.2
    bow = [
        B("BowGrip", (3.6, 8.4, z1 - 0.1), (4.5, 10.6, z2 + 0.1), "leather"),
        B("BowUp1", (3.6, 10.6, z1), (4.4, 13.3, z2), "debarked", rot=((4, 10.6, 4.8), 0, 0, -12)),
        B("BowUp2", (4.16, 13.2, z1), (4.96, 16.2, z2), "debarked", rot=((4.56, 13.2, 4.8), 0, 0, -36)),
        B("BowLo1", (3.6, 5.7, z1), (4.4, 8.4, z2), "debarked", rot=((4, 8.4, 4.8), 0, 0, 12)),
        B("BowLo2", (4.16, 2.8, z1), (4.96, 5.8, z2), "debarked", rot=((4.56, 5.8, 4.8), 0, 0, 36)),
        B("BowString", (6.15, 3.4, 4.72), (6.3, 15.6, 4.88), "white"),
    ]
    q = ((11.2, 0, 5.4), 0, 0, 12)
    arrows = []
    for i, (x, z) in enumerate([(10.4, 4.6), (11.2, 5.4), (10.8, 6.0)]):
        arrows += [B(f"Arrow{i}", (x, 8.5, z), (x + 0.4, 12.6, z + 0.4), "debarked", rot=q),
                   B(f"Fletch{i}", (x - 0.2, 11.6, z - 0.1), (x + 0.6, 13.2, z + 0.5), "red" if i == 1 else "white", rot=q)]
    pelt = ((8.6, 0, 11.8), 0, 12, 0)
    return [
        B("RackPostL", (0.8, 0, 3), (1.8, 15, 4), "aged"), B("RackPostR", (7.6, 0, 3), (8.6, 15, 4), "aged"),
        B("RackFootL", (0.6, 0, 1.6), (2, 0.8, 5.4), "aged"), B("RackFootR", (7.4, 0, 1.6), (8.8, 0.8, 5.4), "aged"),
        B("RackBarLow", (0.4, 2.2, 3.1), (9, 3.0, 3.9), "aged"), B("RackBarTop", (0.4, 14, 3.1), (9, 15, 3.9), "aged"),
        B("PegTop", (3.4, 12.4, 3.9), (4.0, 13.0, 5.4), "aged"), B("PegLow", (3.4, 6.0, 3.9), (4.0, 6.6, 5.4), "aged"),
        *bow,
        B("AntlerBase", (3.6, 15, 3.1), (5.8, 16, 3.9), "bone"),
        B("AntlerL", (1.8, 15.6, 3.3), (4.4, 16.3, 3.7), "bone", rot=((4.4, 15.8, 3.5), 0, 0, -28)),
        B("AntlerL2", (2.2, 16.6, 3.3), (2.8, 18.4, 3.7), "bone"), B("AntlerL3", (3.2, 16.8, 3.3), (3.7, 17.9, 3.7), "bone"),
        B("AntlerR", (5.0, 15.6, 3.3), (7.6, 16.3, 3.7), "bone", rot=((5.0, 15.8, 3.5), 0, 0, 28)),
        B("AntlerR2", (6.6, 16.6, 3.3), (7.2, 18.4, 3.7), "bone"), B("AntlerR3", (5.7, 16.8, 3.3), (6.2, 17.9, 3.7), "bone"),
        B("Quiver", (10, 0, 4.2), (12.6, 9.4, 6.8), "leather", rot=q),
        B("QuiverBand", (9.8, 7.6, 4.0), (12.8, 8.4, 7.0), "brass", rot=q),
        B("QuiverBandLow", (9.8, 1.6, 4.0), (12.8, 2.2, 7.0), "brass", rot=q),
        *arrows,
        B("Pelt", (4.4, 0, 9.0), (12.8, 0.5, 14.6), {"*": "fur", "up": "fur"}, rot=pelt),
        B("PeltLegFL", (3.0, 0, 13.4), (4.4, 0.4, 15.4), "fur", rot=pelt),
        B("PeltLegFR", (12.8, 0, 13.4), (14.2, 0.4, 15.4), "fur", rot=pelt),
        B("PeltLegBL", (3.0, 0, 8.2), (4.4, 0.4, 10.2), "fur", rot=pelt),
        B("PeltLegBR", (12.8, 0, 8.2), (14.2, 0.4, 10.2), "fur", rot=pelt),
        B("PeltNeck", (7.6, 0, 14.6), (9.6, 0.45, 15.8), "fur", rot=pelt),
        B("Knife", (13.0, 0, 3.2), (15.6, 0.3, 3.8), "iron"), B("KnifeHandle", (14.4, 0, 3.1), (15.8, 0.6, 3.9), "oak"),
    ]


def fisher():
    # A barrel with fish on its lid, a rod propped on a forked stick with a fish on the line, and a creel of fish.
    rod = ((12.9, 0, 2.7), 34, 0, 0)
    return [
        B("Barrel", (1.4, 0, 1.4), (9.4, 11, 9.4), {"*": "barrel", "up": "barreltop"}, uv={"up": [0, 0, 16, 16]}),
        B("FishBody", (2.8, 11, 4.2), (7.6, 12.6, 6.2), "fish", uv={"up": [0, 0, 16, 8], "north": [0, 8, 16, 14], "south": [0, 8, 16, 14]}),
        B("FishHead", (2.0, 11, 4.4), (2.8, 12.3, 6.0), "fish", uv={"north": [0, 12, 3, 16], "south": [0, 12, 3, 16], "up": [0, 12, 3, 16]}),
        B("FishTail", (7.6, 11.1, 4.4), (9.0, 12.9, 6.0), "fish", uv={"north": [12, 0, 16, 4], "south": [12, 0, 16, 4], "up": [12, 0, 16, 4]}),
        B("Fish2Body", (4.0, 11, 6.6), (8.2, 12.4, 8.4), "fish", uv={"up": [0, 0, 16, 8], "north": [0, 8, 16, 14], "south": [0, 8, 16, 14]},
          rot=((6, 11, 7.5), 0, -14, 0)),
        B("Fish2Tail", (3.0, 11.1, 6.8), (4.0, 12.6, 8.2), "fish", uv={"north": [12, 0, 16, 4], "south": [12, 0, 16, 4], "up": [12, 0, 16, 4]},
          rot=((6, 11, 7.5), 0, -14, 0)),
        B("RodButt", (12.5, 0, 2.3), (13.3, 3, 3.1), "leather", rot=rod),
        B("Rod", (12.6, 3, 2.4), (13.2, 20, 3.0), "debarked", rot=rod),
        B("Reel", (13.2, 3.6, 2.2), (14.0, 4.8, 3.2), "brass", rot=rod),
        B("Prop", (12.6, 0, 7.6), (13.2, 7.0, 8.2), "aged"),
        B("PropForkL", (12.0, 6.6, 7.6), (12.6, 8.4, 8.2), "aged"), B("PropForkR", (13.2, 6.6, 7.6), (13.8, 8.4, 8.2), "aged"),
        B("Line", (12.85, 6.4, 13.4), (13.0, 16.6, 13.55), "white"),
        B("HungFish", (12.3, 2.6, 13.1), (13.6, 6.4, 13.9), "fish", uv={"north": [0, 0, 16, 8], "south": [0, 0, 16, 8], "east": [0, 8, 16, 14],
                                                                       "west": [0, 8, 16, 14]}),
        B("HungTail", (12.4, 1.6, 13.2), (13.5, 2.6, 13.8), "fish", uv={"north": [12, 0, 16, 4], "south": [12, 0, 16, 4]}),
        B("CreelFloor", (1.2, 0, 10.6), (7.2, 0.6, 15.4), "rope"),
        *ring("Creel", 1.2, 10.6, 7.2, 15.4, 0.6, 4.6, 0.5, "rope"),
        B("CreelFish1", (1.9, 3.4, 11.4), (6.4, 4.7, 12.9), "fish"),
        B("CreelFish2", (2.2, 3.2, 13.0), (6.0, 4.4, 14.6), "fish"),
        B("StrapL", (1.6, 4.6, 12.7), (2.1, 7.2, 13.3), "leather"), B("StrapR", (6.3, 4.6, 12.7), (6.8, 7.2, 13.3), "leather"),
        B("StrapTop", (1.6, 6.7, 12.7), (6.8, 7.2, 13.3), "leather"),
    ]


def cook():
    # A ring of stones with a fire, a clay pot of stew hung from a crossbar, a ladle, and carrots on a board.
    import math
    stones = []
    for i in range(8):
        a = math.radians(i * 45)
        cx, cz = 8 + 4.6 * math.cos(a), 7.6 + 4.6 * math.sin(a)
        h = (2.0, 2.4, 1.8, 2.2)[i % 4]
        stones.append(B(f"Stone{i}", (round(cx - 1.2, 2), 0, round(cz - 1.2, 2)), (round(cx + 1.2, 2), h, round(cz + 1.2, 2)), "cobble"))
    return [
        *stones,
        B("Ash", (4.4, 0, 4.0), (11.6, 0.4, 11.2), "ash"),
        B("Log1", (4.4, 0.4, 6.8), (11.6, 1.8, 8.2), {"*": "bark", "east": "trunk", "west": "trunk"}, rot=((8, 1, 7.5), 0, 30, 0)),
        B("Log2", (4.4, 0.4, 6.8), (11.6, 1.8, 8.2), {"*": "bark", "east": "trunk", "west": "trunk"}, rot=((8, 1, 7.5), 0, -30, 0)),
        B("Embers", (5.6, 0.4, 5.4), (10.4, 1.4, 9.8), "ember"),
        B("PostL", (0.6, 0, 7.1), (1.6, 13.6, 8.1), "aged"), B("PostR", (14.4, 0, 7.1), (15.4, 13.6, 8.1), "aged"),
        B("ForkL", (1.4, 12.6, 7.2), (2.0, 15, 8.0), "aged", rot=((1.6, 12.6, 7.6), 0, 0, -20)),
        B("ForkR", (14.0, 12.6, 7.2), (14.6, 15, 8.0), "aged", rot=((14.4, 12.6, 7.6), 0, 0, 20)),
        B("Bar", (0, 13.6, 7.2), (16, 14.4, 8.0), "debarked"),
        B("Chain", (7.8, 9.8, 7.4), (8.2, 13.6, 7.8), "iron"),
        B("Bail", (4.8, 9.4, 7.4), (11.2, 9.8, 7.8), "iron"),
        B("BailL", (4.8, 8.2, 7.4), (5.2, 9.4, 7.8), "iron"), B("BailR", (10.8, 8.2, 7.4), (11.2, 9.4, 7.8), "iron"),
        B("Pot", (5.2, 3.2, 4.8), (10.8, 7.6, 10.4), "ceramic"),
        B("PotBelly", (4.8, 4.0, 4.4), (11.2, 6.6, 10.8), "ceramic"),
        *ring("PotRim", 5.0, 4.6, 11.0, 10.6, 7.6, 8.4, 0.6, "ceramic"),
        B("Stew", (5.6, 7.0, 5.2), (10.4, 7.8, 10.0), "stew"),
        B("LadleBowl", (8.4, 7.4, 6.0), (9.8, 8.0, 7.4), "copper"),
        B("Ladle", (8.8, 7.8, 6.4), (9.4, 13.0, 7.0), "debarked", rot=((9.1, 7.8, 6.7), 0, 0, -24)),
        B("Board", (10.4, 0, 13.4), (15.8, 0.8, 15.8), "oak"),
        B("Carrot1", (10.8, 0.8, 13.7), (13.8, 1.6, 14.5), "orange"), B("CarrotTop1", (13.8, 0.8, 13.8), (14.8, 1.5, 14.4), "leaf"),
        B("Carrot2", (11.0, 0.8, 14.7), (13.4, 1.5, 15.4), "orange"), B("CarrotTop2", (13.4, 0.8, 14.7), (14.3, 1.4, 15.4), "leaf"),
        B("KnifeBlade", (12.4, 0.8, 13.5), (15.0, 1.0, 13.9), "iron", rot=((13.5, 0.9, 14.6), 0, -30, 0)),
        B("KnifeHandle", (15.0, 0.8, 13.45), (16.0, 1.2, 13.95), "oak", rot=((13.5, 0.9, 14.6), 0, -30, 0)),
    ]


def loaf(name, x, y, z, w=3.0, d=1.8):
    return [B(name, (x, y, z), (x + w, y + 1.5, z + d), "bread"),
            B(name + "Top", (x + 0.4, y + 1.5, z + 0.3), (x + w - 0.4, y + 2.1, z + d - 0.3), "bread")]


def bakery():
    # A domed clay bread oven glowing inside, firewood, a sack of flour, and a basket of fresh loaves.
    return [
        B("Plinth", (1, 0, 1), (12, 2, 11), "cobble"),
        B("Oven", (1.5, 2, 1.5), (11.5, 8, 10.5), "ovenbase"),
        B("Dome1", (2.4, 8, 2.4), (10.6, 9.8, 9.6), "ovenbase"),
        B("Dome2", (3.6, 9.8, 3.6), (9.4, 11.0, 8.4), "ovenbase"),
        B("Chimney", (5.4, 11.0, 3.6), (7.6, 12.8, 5.8), "ovenbase"),
        B("Mouth", (4.4, 2.0, 10.45), (8.6, 6.0, 10.6), "charcoal"),
        B("Glow", (4.8, 2.0, 10.4), (8.2, 2.8, 10.65), "ember"),
        B("Arch", (3.8, 6.0, 10.4), (9.2, 7.0, 10.9), "ovenlintel"),
        B("ArchL", (3.8, 2.0, 10.4), (4.4, 6.0, 10.9), "ovenlintel"), B("ArchR", (8.6, 2.0, 10.4), (9.2, 6.0, 10.9), "ovenlintel"),
        B("Wood1", (0.4, 0, 12.0), (6.0, 1.6, 13.6), {"*": "bark", "east": "trunk", "west": "trunk"}),
        B("Wood2", (0.4, 0, 13.8), (6.0, 1.6, 15.4), {"*": "bark", "east": "trunk", "west": "trunk"}),
        B("Wood3", (0.8, 1.6, 12.9), (6.4, 3.2, 14.5), {"*": "bark", "east": "trunk", "west": "trunk"}),
        B("Sack", (12.4, 0, 1.4), (15.6, 5.2, 5.0), "white"),
        B("SackTop", (13.0, 5.2, 2.0), (15.0, 6.2, 4.4), "white"), B("SackTie", (12.8, 5.0, 1.8), (15.2, 5.5, 4.6), "rope"),
        B("BasketFloor", (9.8, 0, 11.4), (15.6, 0.5, 15.6), "rope"),
        *ring("Basket", 9.8, 11.4, 15.6, 15.6, 0.5, 2.8, 0.5, "rope"),
        *loaf("Loaf1", 10.6, 1.8, 12.0), *loaf("Loaf2", 11.4, 1.8, 13.6), *loaf("Loaf3", 12.2, 3.4, 12.6, 2.6, 1.6),
    ]


def butcher():
    # A chopping block with a cleaver stuck in it and a cut of meat, hams and sausages hanging from a rack behind.
    def ham(name, x, tex, region, top=13.4):
        return [R(name, (x, top - 5.2, 0.8), (x + 3.4, top - 1.2, 3.6), tex, region),
                R(name + "Shank", (x + 0.8, top - 1.2, 1.4), (x + 2.6, top, 3.0), tex, region),
                B(name + "Bone", (x + 1.3, top, 1.9), (x + 2.1, top + 0.9, 2.5), "bone"),
                B(name + "Hook", (x + 1.5, top + 0.9, 2.0), (x + 1.9, 16, 2.4), "iron")]
    return [
        B("Block", (2, 0, 5), (11, 8, 14), {"*": "bark", "up": "trunk"}, uv={"up": [0, 0, 16, 16]}),
        R("Cut", (2.8, 8, 5.8), (7.0, 9.4, 9.4), "rawmeat", FLESH),
        R("CutFat", (2.8, 8, 9.4), (7.0, 9.0, 10.0), "rawmeat", (8, 8, 16, 16)),
        B("CleaverBlade", (6.4, 6.6, 11.2), (10.4, 10.4, 11.6), "iron"),
        B("CleaverHandle", (10.4, 9.0, 11.1), (13.6, 10.0, 11.7), "oak"),
        B("RackL", (0.4, 0, 1.2), (1.4, 17, 2.2), "aged"), B("RackR", (14.6, 0, 1.2), (15.6, 17, 2.2), "aged"),
        B("RackBar", (0.2, 16, 1.6), (15.8, 17, 2.6), "aged"),
        *ham("Ham1", 2.0, "smoked", FLESH), *ham("Ham2", 10.4, "rawmeat", MARBLED, top=12.6),
        *[R(f"Sausage{i}", (7.4, 14.6 - i * 1.7, 1.5), (8.6, 16 - i * 1.7, 2.7), "smoked", FLESH) for i in range(4)],
        B("Bucket", (11.8, 0, 10.4), (15.4, 4, 14.0), "bucket"),
        B("Bones", (12.2, 3.0, 10.8), (15.0, 4.2, 13.6), "bone"),
    ]


def tannery():
    # A hide laced into a pole frame, a fleshing knife, a tub of tanning liquor and rolled leather.
    lace = [B(f"Lace{i}", (x, y, 5.1), (x + 0.8, y + 0.8, 5.9), "rope")
            for i, (x, y) in enumerate([(1.9, 3.2), (13.3, 3.2), (1.9, 13.9), (13.3, 13.9), (7.6, 3.0), (7.6, 14.1),
                                         (1.9, 8.6), (13.3, 8.6)])]
    return [
        B("PoleL", (1, 0, 5), (2, 16.5, 6), "aged"), B("PoleR", (14, 0, 5), (15, 16.5, 6), "aged"),
        B("BarTop", (0.6, 15, 5), (15.4, 16, 6), "aged"), B("BarLow", (0.6, 2, 5), (15.4, 3, 6), "aged"),
        B("FootL", (0.4, 0, 3.4), (2.6, 0.8, 7.6), "aged"), B("FootR", (13.4, 0, 3.4), (15.6, 0.8, 7.6), "aged"),
        B("Hide", (2.6, 3.6, 5.3), (13.4, 14.4, 5.7), {"*": "rawhide", "south": "rawhide", "north": "fur"},
          uv={"south": [0, 0, 16, 16], "north": [0, 0, 16, 16]}),
        *lace,
        B("KnifeBlade", (3.4, 0, 9.4), (8.8, 0.4, 10.6), "iron"),
        B("KnifeGripL", (2.0, 0, 9.5), (3.4, 0.8, 10.5), "oak"), B("KnifeGripR", (8.8, 0, 9.5), (10.2, 0.8, 10.5), "oak"),
        *ring("Tub", 9.8, 9.4, 15.6, 15.2, 0, 4.6, 0.6, "barrel"),
        B("TubFloor", (10.4, 0, 10.0), (15.0, 0.4, 14.6), "barrel"),
        B("Liquor", (10.4, 0.4, 10.0), (15.0, 3.8, 14.6), "peat"),
        B("Roll", (1, 0, 11.6), (8, 2.6, 14.2), {"*": "leather", "east": "brown", "west": "brown"}),
        B("RollTie", (4.2, -0.1, 11.4), (4.8, 2.7, 14.4), "rope"),
    ]


def jar(name, x, z, w, h, tex="ceramic"):
    n = round(w * 0.45, 2)
    o = round((w - n) / 2, 2)
    return [B(name, (x, 0, z), (x + w, h, z + w), tex),
            B(name + "Shoulder", (x + 0.4, h, z + 0.4), (x + w - 0.4, h + 0.7, z + w - 0.4), tex),
            B(name + "Neck", (x + o, h + 0.7, z + o), (x + o + n, h + 1.6, z + o + n), tex),
            *ring(name + "Lip", x + o - 0.3, z + o - 0.3, x + o + n + 0.3, z + o + n + 0.3, h + 1.6, h + 2.1, 0.4, tex)]


def potter():
    # A kick wheel with a clay pot being thrown on it, a lump of clay, a water bucket and finished pots.
    return [
        B("Frame", (3, 0, 3), (13, 1, 13), "planks"),
        B("KickA", (4, 1, 4), (12, 2, 12), "oak"),
        B("KickB", (4, 1, 4), (12, 2, 12), "oak", rot=((8, 1.5, 8), 0, 45, 0)),
        B("Shaft", (7.4, 2, 7.4), (8.6, 7, 8.6), "debarked"),
        B("HeadA", (5, 7, 5), (11, 7.8, 11), "oak"),
        B("HeadB", (5, 7, 5), (11, 7.8, 11), "oak", rot=((8, 7.4, 8), 0, 45, 0)),
        B("PotBody", (6, 7.8, 6), (10, 11.2, 10), "redclay"),
        B("PotShoulder", (6.5, 11.2, 6.5), (9.5, 12.0, 9.5), "redclay"),
        B("PotNeck", (7.1, 12.0, 7.1), (8.9, 12.8, 8.9), "redclay"),
        *ring("PotLip", 6.7, 6.7, 9.3, 9.3, 12.8, 13.4, 0.5, "redclay"),
        B("Lump", (0.8, 0, 12), (3.6, 2.2, 14.8), "blueclay"),
        B("Lump2", (1.4, 2.2, 12.6), (3.0, 3.0, 14.2), "blueclay"),
        *jar("Jar1", 12.2, 11.8, 3.4, 3.6), *jar("Jar2", 13.0, 8.4, 2.4, 2.4),
        B("Bowl", (12.4, 0, 1.0), (15.4, 0.4, 4.0), "ceramic"),
        *ring("BowlRim", 12.4, 1.0, 15.4, 4.0, 0.4, 1.6, 0.4, "ceramic"),
        B("WaterBucket", (0.6, 0, 1), (3.8, 3.4, 4.2), "bucket"),
        B("Water", (0.9, 2.6, 1.3), (3.5, 3.2, 3.9), "blue"),
    ]


def sawmill():
    # A log on two sawhorses with a two-man saw in a half-finished cut, sawdust below and a cut plank.
    horses = []
    for i, x in enumerate((1.5, 12)):
        horses += [B(f"Beam{i}", (x, 6.4, 4), (x + 2.5, 7.4, 12), "aged"),
                   B(f"LegA{i}", (x + 0.6, 0, 4.6), (x + 1.8, 6.6, 5.6), "aged", rot=((x + 1.2, 6.4, 5.1), 18, 0, 0)),
                   B(f"LegB{i}", (x + 0.6, 0, 10.4), (x + 1.8, 6.6, 11.4), "aged", rot=((x + 1.2, 6.4, 10.9), -18, 0, 0))]
    return [
        *horses,
        B("LogL", (0, 7.4, 5.4), (7.2, 12.4, 10.6), {"*": "bark", "east": "trunk", "west": "trunk"},
          uv={"east": [0, 0, 16, 16], "west": [0, 0, 16, 16]}),
        B("LogR", (7.6, 7.4, 5.4), (16, 12.4, 10.6), {"*": "bark", "east": "trunk", "west": "trunk"},
          uv={"east": [0, 0, 16, 16], "west": [0, 0, 16, 16]}),
        B("LogCore", (7.2, 7.4, 5.4), (7.6, 9.6, 10.6), "debarked"),
        B("SawBlade", (7.25, 9.2, 0.6), (7.55, 13.2, 15.4), "iron"),
        B("SawGripN", (6.9, 10, 0), (7.9, 15, 0.8), "debarked"), B("SawGripS", (6.9, 10, 15.2), (7.9, 15, 16), "debarked"),
        B("Sawdust", (5.2, 0, 5.4), (9.6, 0.5, 10.2), "haytop"),
        B("Sawdust2", (6.2, 0.5, 6.6), (8.6, 0.9, 9.2), "haytop"),
        B("Plank", (3, 0, 12.6), (15, 1, 15.4), "oak"),
        B("Plank2", (3.6, 1, 12.9), (14.4, 2, 15.1), "oak"),
    ]


def charcoal_burner():
    # An earth-covered charcoal mound smoking from its vent, glowing at its foot, a shovel and a heap of charcoal.
    shovel = ((14, 0, 6.4), 0, 0, 14)
    mound = []
    for i, r in enumerate((6.0, 5.6, 5.0, 4.2, 3.2, 2.0)):   # a square and a turned square per layer: a rounder mound
        y = round(i * 1.4, 2)
        mound += [B(f"Mound{i}", (round(7 - r, 2), y, round(7.2 - r, 2)), (round(7 + r, 2), y + 1.4, round(7.2 + r, 2)), "earth"),
                  B(f"Mound{i}b", (round(7 - r * 0.8, 2), y, round(7.2 - r * 0.8, 2)), (round(7 + r * 0.8, 2), y + 1.4,
                    round(7.2 + r * 0.8, 2)), "earth", rot=((7, y, 7.2), 0, 45, 0))]
    smoke = [B(f"Smoke{i}", (x, y, z), (x + w, y + w, z + w), "gray")
             for i, (x, y, z, w) in enumerate([(6.3, 8.6, 6.5, 1.4), (6.8, 10.2, 6.8, 1.2), (6.2, 11.6, 7.1, 1.0),
                                               (6.7, 12.9, 6.7, 0.8)])]
    return [
        *mound,
        B("Vent", (6.2, 8.4, 6.4), (7.8, 8.5, 8.0), "charcoal"),
        *smoke,
        B("GlowFront", (2.4, 0.3, 13.15), (4.8, 1.3, 13.25), "ember"),
        B("GlowFront2", (9.6, 0.3, 13.15), (11.0, 1.0, 13.25), "ember"),
        B("GlowSide", (12.95, 0.3, 10.0), (13.05, 1.2, 12.0), "ember"),
        B("ShovelHandle", (13.6, 2.6, 6), (14.4, 15, 6.8), "debarked", rot=shovel),
        B("ShovelGrip", (13.0, 14.6, 6), (15.0, 15.4, 6.8), "debarked", rot=shovel),
        B("ShovelBlade", (12.8, 0, 5.6), (15.2, 3.2, 7.2), "iron", rot=shovel),
        B("Heap1", (11, 0, 11.6), (15.6, 1.6, 15.6), "charcoal"),
        B("Heap2", (11.8, 1.6, 12.4), (14.8, 2.8, 15.0), "charcoal"),
        B("Lump1", (9.4, 0, 14.2), (10.6, 1, 15.4), "charcoal"),
    ]


def smelter():
    # A brick bloomery glowing at its mouth and top, a leather bellows, a crucible of molten copper and fresh ingots.
    return [
        B("Base", (3, 0, 3), (11, 6, 11), {"*": "bloombase", "south": "bloomfront"}, uv={"south": [0, 0, 16, 16]}),
        B("Mouth", (6.1, 0.2, 10.95), (7.9, 1.4, 11.05), "ember"),
        B("Chimney", (3.8, 6, 3.8), (10.2, 11, 10.2), "bloomchimney"),
        B("Top", (4.8, 11, 4.8), (9.2, 14, 9.2), "bloomchimney"),
        *ring("TopRim", 4.6, 4.6, 9.4, 9.4, 14, 14.8, 0.8, "bloomchimney"),
        B("Throat", (5.4, 13.6, 5.4), (8.6, 14.1, 8.6), "ember"),
        B("Bellows", (0.4, 0, 5.4), (3.0, 2.6, 10), "leather"),
        B("BellowsBoard", (0.2, 2.6, 5.2), (3.2, 3.2, 10.2), "planks"),
        B("BellowsHandle", (1.2, 3.2, 9.6), (2.0, 3.8, 12.4), "planks"),
        B("Nozzle", (2.8, 0.8, 7.2), (3.4, 1.6, 8.0), "iron"),
        B("Crucible", (11.8, 0, 7.2), (15.0, 3.0, 10.4), "ceramic"),
        *ring("CrucibleRim", 11.6, 7.0, 15.2, 10.6, 3.0, 3.6, 0.5, "ceramic"),
        B("Melt", (12.1, 2.6, 7.5), (14.7, 3.3, 10.1), "ember"),
        B("Mould", (10.4, 0, 12.2), (15.6, 1.2, 15.4), "ceramic"),
        B("Ingot", (11.2, 1.2, 12.9), (14.8, 1.9, 14.7), "copper"),
        B("Ingot2", (12.0, 0, 3.4), (15.2, 0.8, 4.8), "copper"),
        B("Ingot3", (12.4, 0.8, 3.6), (14.8, 1.5, 4.6), "copper"),
        B("Tongs", (4.2, 0, 12.6), (9.6, 0.4, 13.2), "iron"), B("Tongs2", (4.2, 0, 13.4), (9.6, 0.4, 14.0), "iron"),
    ]



def pick(name, x, z, length=13, rot=None, head="iron", y=0):
    """A pickaxe standing on its handle end, head at the top (lean it with rot)."""
    return [B(name + "Handle", (x, y, z), (x + 0.8, y + length, z + 0.8), "debarked", rot=rot),
            B(name + "Head", (x - 2.6, y + length - 1.2, z - 0.1), (x + 3.4, y + length - 0.1, z + 0.9), head, rot=rot),
            B(name + "TipL", (x - 3.6, y + length - 1.8, z + 0.05), (x - 2.6, y + length - 0.8, z + 0.75), head, rot=rot),
            B(name + "TipR", (x + 3.4, y + length - 1.8, z + 0.05), (x + 4.4, y + length - 0.8, z + 0.75), head, rot=rot)]


def blacksmith():
    # An anvil on a stump with a glowing bar held in tongs, a hammer, and a quench bucket.
    return [
        B("Stump", (3, 0, 4), (11, 5, 12), {"*": "bark", "up": "trunk"}, uv={"up": [0, 0, 16, 16]}),
        B("AnvilFoot", (4, 5, 6), (10, 6.4, 10), "anvil"),
        B("AnvilWaist", (5.2, 6.4, 6.8), (8.8, 8.4, 9.2), "anvil"),
        B("AnvilFace", (3.4, 8.4, 6.2), (10.6, 10.4, 9.8), "anvil"),
        B("AnvilHeel", (2.4, 9.0, 6.6), (3.4, 10.4, 9.4), "anvil"),
        B("AnvilHorn", (10.6, 8.8, 6.7), (12.4, 10.2, 9.3), "anvil"),
        B("AnvilHornTip", (12.4, 9.2, 7.3), (13.8, 10.0, 8.7), "anvil"),
        B("HotBar", (4.6, 10.4, 7.5), (8.4, 11.0, 8.5), "ember"),
        B("TongsA", (8.0, 10.5, 7.6), (13.4, 10.9, 8.0), "iron", rot=((8, 10.7, 8), 0, -12, 0)),
        B("TongsB", (8.0, 10.5, 8.0), (13.4, 10.9, 8.4), "iron", rot=((8, 10.7, 8), 0, 4, 0)),
        B("HammerHandle", (1.4, 0, 12.8), (7.6, 0.8, 13.6), "oak"),
        B("HammerHead", (0.4, 0, 12.0), (2.0, 1.8, 14.4), "iron"),
        B("Bucket", (11.4, 0, 1.2), (15.2, 4.2, 5.0), "barrel"),
        B("Water", (11.8, 3.4, 1.6), (14.8, 3.9, 4.6), "blue"),
        B("Coal", (11.6, 0, 11.4), (15.4, 1.2, 15.2), "charcoal"), B("Coal2", (12.4, 1.2, 12.2), (14.6, 2.0, 14.4), "charcoal"),
    ]


GRIND_FACE, GRIND_EDGE = (4, 2, 15.5, 14), (0, 0, 4, 16)


def weaponsmith():
    # A grindstone in a wooden trough with a crank, a sword leaning on it and a shield behind.
    shield = ((6, 0, 2), -8, 0, 0)
    return [
        B("ShieldBoard", (2, 1, 1.4), (11, 13, 2.4), {"*": "planks", "south": "red"}, rot=shield),
        B("ShieldBand", (5.8, 1, 2.4), (7.2, 13, 2.7), "white", rot=shield),
        B("ShieldRimT", (2, 12.4, 2.4), (11, 13, 2.8), "iron", rot=shield),
        B("ShieldRimB", (2, 1, 2.4), (11, 1.6, 2.8), "iron", rot=shield),
        B("ShieldBoss", (5.4, 6.0, 2.6), (7.6, 8.2, 3.4), "iron", rot=shield),
        B("LegFL", (4.0, 0, 6.0), (5.0, 6.0, 7.0), "aged"), B("LegFR", (13.0, 0, 6.0), (14.0, 6.0, 7.0), "aged"),
        B("LegBL", (4.0, 0, 11.0), (5.0, 6.0, 12.0), "aged"), B("LegBR", (13.0, 0, 11.0), (14.0, 6.0, 12.0), "aged"),
        B("TroughFloor", (4.4, 4.0, 6.4), (13.6, 4.6, 11.6), "planks"),
        *ring("Trough", 4.0, 6.0, 14.0, 12.0, 4.6, 7.2, 0.6, "planks"),
        B("Water", (4.6, 6.2, 6.6), (13.4, 6.6, 11.4), "blue"),
        B("Wheel", (6.0, 5.2, 8.2), (12.0, 11.2, 9.8), "grind", uv={"north": list(GRIND_FACE), "south": list(GRIND_FACE),
          "east": list(GRIND_EDGE), "west": list(GRIND_EDGE), "up": list(GRIND_EDGE), "down": list(GRIND_EDGE)}),
        B("Axle", (8.6, 7.8, 5.4), (9.4, 8.6, 12.6), "iron"),
        B("PostN", (8.4, 4.6, 5.6), (9.6, 9.0, 6.4), "aged"), B("PostS", (8.4, 4.6, 11.6), (9.6, 9.0, 12.4), "aged"),
        B("Crank", (8.6, 6.0, 12.6), (9.4, 8.6, 13.2), "iron"),
        B("CrankGrip", (8.6, 5.4, 13.2), (9.4, 6.2, 14.6), "oak"),
        B("SwordBlade", (1.4, 0, 12.6), (2.4, 10.4, 13.0), "iron", rot=((1.9, 0, 12.8), 0, 0, -10)),
        B("SwordGuard", (0.2, 10.4, 12.5), (3.6, 11.0, 13.1), "brass", rot=((1.9, 0, 12.8), 0, 0, -10)),
        B("SwordGrip", (1.5, 11.0, 12.5), (2.3, 13.2, 13.1), "leather", rot=((1.9, 0, 12.8), 0, 0, -10)),
        B("SwordPommel", (1.3, 13.2, 12.4), (2.5, 14.0, 13.2), "brass", rot=((1.9, 0, 12.8), 0, 0, -10)),
    ]


def armourer():
    # An armour stand dressed in a chain shirt with plates on the shoulders and a helmet, and a small anvil of rivets.
    return [
        B("FootA", (3.6, 0, 7.4), (12.4, 0.8, 8.6), "aged"), B("FootB", (7.4, 0, 3.6), (8.6, 0.8, 12.4), "aged"),
        B("Pole", (7.4, 0.8, 7.4), (8.6, 14, 8.6), "aged"),
        B("ShoulderBar", (3.2, 12.2, 7.4), (12.8, 13.0, 8.6), "aged"),
        B("Shirt", (4.6, 5.6, 6.0), (11.4, 12.6, 10.0), "chain"),
        B("Hem", (4.4, 5.0, 5.8), (11.6, 5.6, 10.2), "chain"),
        B("SleeveL", (3.0, 9.0, 6.4), (4.6, 12.6, 9.6), "chain"), B("SleeveR", (11.4, 9.0, 6.4), (13.0, 12.6, 9.6), "chain"),
        B("Belt", (4.4, 7.2, 5.8), (11.6, 8.0, 10.2), "leather"), B("Buckle", (7.4, 7.0, 10.2), (8.6, 8.2, 10.5), "brass"),
        B("PauldronL", (2.8, 12.2, 6.0), (6.4, 13.6, 10.0), "plate"), B("PauldronR", (9.6, 12.2, 6.0), (13.2, 13.6, 10.0), "plate"),
        B("Neck", (7.0, 12.6, 7.0), (9.0, 13.8, 9.0), "aged"),
        B("Helm", (5.6, 13.8, 5.8), (10.4, 16.6, 10.2), "plate"),
        B("HelmTop", (6.4, 16.6, 6.6), (9.6, 17.4, 9.4), "plate"),
        B("HelmBand", (5.4, 13.8, 5.6), (10.6, 14.4, 10.4), "brass"),
        B("NoseGuard", (7.6, 13.0, 10.2), (8.4, 15.6, 10.6), "plate"),
        B("Block", (12, 0, 11.4), (15.6, 3.4, 15.2), {"*": "bark", "up": "trunk"}),
        B("Rivets", (12.6, 3.4, 12.0), (15.0, 3.9, 14.4), "brass"),
        B("Greave1", (1.0, 0, 11.6), (3.0, 4.6, 13.6), "plate"), B("Greave2", (3.4, 0, 12.0), (5.4, 4.6, 14.0), "plate"),
    ]


def tailor():
    # A small upright loom with a half-woven cloth, folded cloth and spools of thread.
    warp = [B(f"Warp{i}", (2.9 + i * 1.1, 8.8, 5.5), (3.05 + i * 1.1, 13.0, 5.65), "white") for i in range(10)]
    spools = []
    for i, (x, z, c) in enumerate([(2.0, 11.0, "blue"), (4.0, 11.4, "red"), (2.8, 13.2, "white")]):
        spools += [B(f"Spool{i}", (x, 0.4, z), (x + 1.4, 2.4, z + 1.4), c),
                   B(f"SpoolBase{i}", (x - 0.2, 0, z - 0.2), (x + 1.6, 0.4, z + 1.6), "oak"),
                   B(f"SpoolTop{i}", (x - 0.2, 2.4, z - 0.2), (x + 1.6, 2.8, z + 1.6), "oak")]
    return [
        B("PostL", (1.2, 0, 5), (2.2, 15, 6.2), "oak"), B("PostR", (13.8, 0, 5), (14.8, 15, 6.2), "oak"),
        B("FootL", (0.8, 0, 3.0), (2.6, 0.8, 8.2), "oak"), B("FootR", (13.4, 0, 3.0), (15.2, 0.8, 8.2), "oak"),
        B("BeamTop", (0.8, 13.0, 4.9), (15.2, 14.2, 6.3), "oak"),
        B("BeamLow", (0.8, 3.0, 4.9), (15.2, 4.2, 6.3), "oak"),
        B("Cloth", (2.6, 4.2, 5.2), (13.4, 8.8, 5.9), "blue"),
        B("Stripe1", (2.6, 5.4, 5.15), (13.4, 5.9, 5.95), "white"), B("Stripe2", (2.6, 7.2, 5.15), (13.4, 7.7, 5.95), "red"),
        *warp,
        B("Shuttle", (5.0, 8.8, 5.1), (10.6, 9.5, 6.0), "debarked"),
        B("Bobbin", (7.2, 8.9, 5.0), (8.4, 9.4, 6.1), "red"),
        *spools,
        B("Folded1", (8.4, 0, 10.0), (15.2, 1.0, 15.0), "red"),
        B("Folded2", (8.8, 1.0, 10.4), (14.8, 2.0, 14.6), "blue"),
        B("Folded3", (9.2, 2.0, 10.8), (14.4, 2.8, 14.2), "white"),
        B("Scissors", (10.4, 2.8, 12.0), (13.4, 3.0, 12.5), "iron", rot=((11.9, 2.9, 12.3), 0, 20, 0)),
        B("Scissors2", (10.4, 2.8, 12.0), (13.4, 3.0, 12.5), "iron", rot=((11.9, 2.9, 12.3), 0, -20, 0)),
    ]


def jeweller():
    # A small table with a velvet cloth, a cut gem, a gold ring with a ruby, a magnifier on a stand and a jewel box.
    ring_y = 9.4
    return [
        B("Top", (1.6, 8, 3), (14.4, 9, 13), {"*": "tableside", "up": "tabletop"}),
        *legs4(2.2, 3.6, 13.8, 12.4, 8),
        B("Velvet", (3, 9, 5.4), (10.4, 9.3, 11.8), "blue"),
        B("Gem", (4.4, 9.3, 6.4), (6.4, 11.0, 8.4), "emerald", rot=((5.4, 10, 7.4), 0, 45, 0)),
        B("GemTop", (4.9, 11.0, 6.9), (5.9, 11.6, 7.9), "emerald", rot=((5.4, 10, 7.4), 0, 45, 0)),
        *ring("Ring", 6.6, 8.8, 9.0, 11.2, ring_y, ring_y + 0.6, 0.5, "gold"),
        B("RingStone", (7.3, ring_y + 0.4, 9.5), (8.3, ring_y + 1.2, 10.5), "ruby"),
        B("Gem2", (3.6, 9.3, 9.6), (4.8, 10.2, 10.8), "ruby"),
        B("StandFoot", (10.6, 9, 4), (13.0, 9.4, 6.4), "brass"),
        B("StandArm", (11.4, 9.4, 4.8), (12.2, 15.0, 5.6), "brass"),
        B("LensArm", (9.2, 14.2, 4.8), (11.4, 14.8, 5.6), "brass"),
        *[B(f"LensRim{i}", f, t, "brass") for i, (f, t) in enumerate([((6.0, 11.2, 4.8), (9.6, 11.8, 5.6)),
                                                                      ((6.0, 14.8, 4.8), (9.6, 15.4, 5.6)),
                                                                      ((6.0, 11.8, 4.8), (6.6, 14.8, 5.6)),
                                                                      ((9.0, 11.8, 4.8), (9.6, 14.8, 5.6))])],
        B("Lens", (6.6, 11.8, 5.0), (9.0, 14.8, 5.4), "quartz"),
        B("Box", (10.4, 9, 9.4), (14.0, 11.2, 12.4), "chest"),
        B("BoxGems", (10.8, 10.6, 9.8), (13.6, 11.3, 12.0), "ruby"),
        B("BoxLid", (10.4, 11.2, 9.0), (14.0, 14.4, 9.6), "chestlid"),
        B("Candle", (2.4, 9, 3.4), (3.4, 11.6, 4.4), "candle"), B("Flame", (2.75, 11.6, 3.75), (3.05, 12.2, 4.05), "ember"),
    ]


def stonemason():
    # A block of stone being cut into a step, a chisel in the cut, a wooden mallet, chips, and a finished pillar.
    chisel = ((8.6, 6, 9.6), -20, 0, 0)
    return [
        B("Stone", (2.4, 0, 4), (10.8, 6, 12.4), "polished"),
        B("StoneBack", (2.4, 6, 4), (10.8, 9, 8.4), "polished"),
        B("ChiselBlade", (8.2, 6, 9.2), (8.9, 8.6, 9.9), "iron", rot=chisel),
        B("ChiselGrip", (8.0, 8.6, 9.0), (9.1, 11.6, 10.1), "leather", rot=chisel),
        B("MalletHead", (10.6, 0, 11.6), (14.2, 2.6, 14.0), {"*": "bark", "east": "trunk", "west": "trunk"}),
        B("MalletHandle", (11.9, 0.9, 14.0), (12.9, 1.7, 16.0), "debarked"),
        B("Chips", (3.6, 0, 12.4), (8.6, 0.4, 14.6), "gravel"),
        B("Chip1", (5.0, 0.4, 12.8), (6.0, 1.0, 13.6), "polished"), B("Chip2", (7.2, 0.4, 13.2), (8.0, 0.9, 14.0), "polished"),
        B("PillarBase", (11.6, 0, 1.4), (15.4, 1.2, 5.2), "limestone"),
        B("Pillar", (12.2, 1.2, 2.0), (14.8, 8.2, 4.6), "limestone"),
        B("PillarCap", (11.6, 8.2, 1.4), (15.4, 9.4, 5.2), "limestone"),
        B("Square", (0.6, 0, 13.2), (3.0, 0.3, 13.8), "iron"), B("Square2", (0.6, 0, 13.2), (1.2, 0.3, 15.6), "iron"),
    ]


def fletcher():
    # A tall basket of finished arrows, a bow stave leaning on the wall, feathers and shafts on a stump, a tied bundle.
    arrows = []
    for i, (x, z, c) in enumerate([(3.0, 4.0, "white"), (4.2, 4.6, "red"), (3.4, 5.4, "white"), (5.0, 3.6, "white"),
                                   (4.6, 5.8, "red"), (2.6, 3.0, "gray")]):
        arrows += [B(f"Shaft{i}", (x, 5, z), (x + 0.4, 11.6 + (i % 3) * 0.5, z + 0.4), "debarked"),
                   B(f"Fletch{i}", (x - 0.25, 9.6 + (i % 3) * 0.5, z - 0.1), (x + 0.65, 11.4 + (i % 3) * 0.5, z + 0.5), c)]
    stave = ((9.1, 0, 3.6), 0, 0, 14)   # leans on the basket rim
    return [
        B("BasketFloor", (1.4, 0, 2.0), (7.0, 0.5, 7.6), "rope"),
        *ring("Basket", 1.4, 2.0, 7.0, 7.6, 0.5, 6.4, 0.5, "rope"),
        B("BasketBand", (1.2, 4.6, 1.8), (7.2, 5.2, 7.8), "leather"),
        *arrows,
        B("Stave", (8.6, 0, 3.1), (9.6, 15.0, 4.1), "oak", rot=stave),
        B("StaveGrip", (8.5, 6.6, 3.0), (9.7, 8.6, 4.2), "leather", rot=stave),
        B("Stump", (8.6, 0, 8.6), (14.6, 4.2, 14.6), {"*": "bark", "up": "trunk"}, uv={"up": [0, 0, 16, 16]}),
        B("Feather1", (9.4, 4.2, 9.4), (12.4, 4.5, 10.4), "white"), B("Feather2", (10.0, 4.2, 10.8), (13.0, 4.5, 11.6), "gray"),
        B("Feather3", (9.6, 4.5, 9.9), (12.0, 4.8, 10.8), "red"),
        B("Knife", (11.0, 4.2, 12.6), (14.0, 4.5, 13.2), "iron"), B("KnifeGrip", (9.4, 4.2, 12.5), (11.0, 4.7, 13.3), "oak"),
        *[B(f"Bundle{i}", (1.0, 0.0 + (i // 3) * 0.7, 10.6 + (i % 3) * 0.7), (8.0, 0.6 + (i // 3) * 0.7, 11.2 + (i % 3) * 0.7),
            "debarked") for i in range(5)],
        B("BundleTie", (4.0, -0.1, 10.4), (4.8, 1.5, 12.8), "rope"),
        B("BundleTips", (0.4, 0.1, 10.8), (1.0, 1.2, 12.4), "flint"),
    ]


def miner():
    # A mine cart full of copper ore on a short piece of track, a pickaxe leaning on it and a lantern.
    wheels = [B(f"Wheel{i}", (x, 0.6, z), (x + 3.2, 3.8, z + 0.8), "anvil")
              for i, (x, z) in enumerate([(2.6, 3.2), (10.2, 3.2), (2.6, 12.0), (10.2, 12.0)])]
    sleepers = [B(f"Sleeper{i}", (x, 0, 2.0), (x + 1.8, 0.4, 14.0), "aged") for i, x in enumerate((0.6, 5.0, 9.4, 13.8))]
    return [
        *sleepers,
        B("RailN", (0, 0.4, 3.0), (16, 0.8, 3.6), "iron"), B("RailS", (0, 0.4, 12.4), (16, 0.8, 13.0), "iron"),
        *wheels,
        B("CartFloor", (1.6, 2.6, 4.0), (14.4, 3.4, 12.0), "planks"),
        *ring("Cart", 1.2, 3.6, 14.8, 12.4, 3.4, 9.0, 0.7, "planks"),
        B("BandN", (1.0, 5.6, 3.4), (15.0, 6.4, 3.7), "iron"), B("BandS", (1.0, 5.6, 12.3), (15.0, 6.4, 12.6), "iron"),
        B("Ore", (1.9, 3.4, 4.3), (14.1, 8.4, 11.7), "ore"),
        B("Lump1", (3.0, 8.4, 5.0), (6.4, 10.0, 8.4), "ore"), B("Lump2", (7.0, 8.4, 6.6), (10.6, 9.6, 10.6), "ore"),
        B("Lump3", (10.4, 8.4, 4.8), (13.2, 9.8, 7.6), "ore"),
        *pick("Pick", 13.8, 13.6, 12, rot=((14.2, 0, 14), 0, 0, 14)),
    ]


def mineshaft_entrance():
    # A stone collar round a dark shaft, a timber frame with a pulley and rope, and a ladder coming up out of the hole.
    return [
        *ring("Collar", 1, 1, 15, 15, 0, 2.2, 2.4, "cobble"),
        B("Hole", (3.4, 0, 3.4), (12.6, 1.6, 12.6), "charcoal"),
        B("PostL", (1.6, 0, 7.4), (2.8, 15, 8.6), "aged"), B("PostR", (13.2, 0, 7.4), (14.4, 15, 8.6), "aged"),
        B("BraceL", (1.4, 0, 5.4), (2.4, 8, 6.2), "aged", rot=((1.9, 8, 5.8), -26, 0, 0)),
        B("BraceR", (13.6, 0, 5.4), (14.6, 8, 6.2), "aged", rot=((14.1, 8, 5.8), -26, 0, 0)),
        B("Beam", (1, 14, 7.2), (15, 15.4, 8.8), "aged"),
        B("Pulley", (7.4, 11.6, 6.8), (8.6, 14.0, 9.2), "oak"), B("PulleyAxle", (7.2, 12.5, 6.4), (8.8, 13.1, 9.6), "iron"),
        B("Rope", (7.8, 5.0, 9.1), (8.2, 12.8, 9.5), "rope"),
        B("Bucket", (6.6, 2.4, 8.2), (9.4, 5.0, 11.0), "bucket"),
        B("BucketOre", (7.0, 4.6, 8.6), (9.0, 5.4, 10.6), "ore"),
        B("Handle", (6.8, 5.0, 9.4), (9.2, 5.4, 9.8), "iron"),
        B("LampHook", (2.0, 12.9, 8.6), (2.4, 13.4, 10.4), "iron"),
        B("LampTop", (1.3, 12.4, 9.3), (3.1, 12.9, 11.1), "iron"),
        B("Lamp", (1.5, 10.8, 9.5), (2.9, 12.4, 10.9), "candle"),
        B("LampBase", (1.3, 10.4, 9.3), (3.1, 10.8, 11.1), "iron"),
        B("LadderL", (3.6, 0, 4.0), (4.4, 7.6, 4.8), "aged", rot=((5, 0, 4.4), -12, 0, 0)),
        B("LadderR", (6.0, 0, 4.0), (6.8, 7.6, 4.8), "aged", rot=((5, 0, 4.4), -12, 0, 0)),
        *[B(f"Rung{i}", (4.4, y, 4.1), (6.0, y + 0.5, 4.7), "aged", rot=((5, 0, 4.4), -12, 0, 0)) for i, y in enumerate((2.6, 4.4, 6.2))],
    ]


def prospector():
    # A stump with rock samples and a sieve, a pan of gravel with copper bits, a prospecting pick and a sample sack.
    ppick = ((3.4, 0, 13.6), 0, 0, -16)
    return [
        B("Stump", (1.4, 0, 1.6), (8.4, 6, 8.6), {"*": "bark", "up": "trunk"}, uv={"up": [0, 0, 16, 16]}),
        B("Sample1", (2.0, 6, 2.2), (3.8, 7.4, 4.0), "stone"), B("Sample2", (4.4, 6, 2.0), (5.8, 7.0, 3.4), "andesite"),
        B("Sample3", (6.2, 6, 2.4), (7.8, 7.6, 4.0), "ore"),
        B("SieveFloor", (2.2, 6.2, 4.6), (7.8, 6.5, 8.2), "rope"),
        *ring("Sieve", 2.0, 4.4, 8.0, 8.4, 6.0, 7.4, 0.5, "oak"),
        B("Pan", (8.8, 0, 8.6), (15.2, 0.5, 15.0), "copper"),
        *ring("PanRim", 8.6, 8.4, 15.4, 15.2, 0.5, 1.6, 0.6, "copper"),
        B("PanGravel", (9.2, 0.5, 9.0), (14.8, 1.0, 14.6), "gravel"),
        B("Nugget1", (10.4, 1.0, 10.2), (11.2, 1.5, 11.0), "copper"), B("Nugget2", (12.6, 1.0, 12.0), (13.2, 1.4, 12.6), "copper"),
        B("Nugget3", (11.4, 1.0, 13.0), (12.0, 1.4, 13.6), "gold"),
        B("PickHandle", (3.0, 0, 13.2), (3.8, 10, 14.0), "debarked", rot=ppick),
        B("PickHead", (1.0, 9.0, 13.1), (6.4, 10.0, 14.1), "iron", rot=ppick),
        B("PickPoint", (0.2, 8.4, 13.3), (1.0, 9.6, 13.9), "iron", rot=ppick),
        B("Sack", (10.2, 0, 2.0), (14.6, 4.6, 6.0), {"*": "burlap", "south": "burlapstitch"}),
        B("SackTop", (10.8, 4.6, 2.6), (14.0, 5.6, 5.4), "burlap"),
        B("SackOre", (11.4, 5.4, 3.2), (13.4, 6.0, 4.8), "ore"),
    ]


def quarry():
    # A stack of cut stone blocks, a pickaxe leaning on it, iron wedges and a pile of rubble.
    return [
        B("Block1", (0.6, 0, 2.0), (7.8, 5.6, 9.4), "cutstone"),
        B("Block2", (8.2, 0, 2.0), (15.4, 5.6, 9.4), "cutstone"),
        B("Block3", (3.6, 5.6, 2.6), (11.4, 11.0, 9.0), "cutstone"),
        B("Rubble1", (1.0, 0, 11.0), (4.4, 1.8, 14.6), "rubble"), B("Rubble2", (2.0, 1.8, 11.8), (3.8, 2.8, 13.6), "rubble"),
        B("Gravel", (0.4, 0, 10.2), (6.4, 0.5, 15.6), "gravel"),
        B("Wedge1", (6.6, 0, 12.0), (7.6, 2.2, 12.8), "iron"), B("Wedge2", (8.2, 0, 12.6), (9.2, 1.8, 13.4), "iron"),
        B("Sledge", (6.0, 0, 14.0), (14.6, 0.8, 14.8), "debarked"), B("SledgeHead", (13.4, 0, 13.4), (15.6, 2.0, 15.4), "iron"),
        *pick("Pick", 11.6, 10.4, 12, rot=((12, 0, 10.8), -14, 0, 0)),
    ]



# ---------------------------------------------------------------- animals, town buildings and stations

def lantern(name, x, y, z, w=1.8, h=2.6):
    return [B(name + "Base", (x, y, z), (x + w, y + 0.4, z + w), "iron"),
            B(name + "Glass", (x + 0.2, y + 0.4, z + 0.2), (x + w - 0.2, y + h - 0.5, z + w - 0.2), "candle"),
            B(name + "Top", (x, y + h - 0.5, z), (x + w, y + h, z + w), "iron"),
            B(name + "Ring", (x + w / 2 - 0.2, y + h, z + w / 2 - 0.2), (x + w / 2 + 0.2, y + h + 0.5, z + w / 2 + 0.2), "iron")]


def fence(name, z, x1=0.6, x2=15.4, h=8.0):
    return [B(name + "PostL", (x1, 0, z), (x1 + 1.2, h, z + 1.2), "aged"),
            B(name + "PostR", (x2 - 1.2, 0, z), (x2, h, z + 1.2), "aged"),
            B(name + "RailHigh", (x1, h - 2.2, z + 0.2), (x2, h - 1.2, z + 0.9), "aged"),
            B(name + "RailLow", (x1, h - 5.4, z + 0.2), (x2, h - 4.4, z + 0.9), "aged")]


def gear(name, x, y, z, r, h=0.7, tex="rust"):
    out = [B(name, (x - r * 0.72, y, z - r * 0.72), (x + r * 0.72, y + h, z + r * 0.72), tex),
           B(name + "b", (x - r * 0.72, y, z - r * 0.72), (x + r * 0.72, y + h, z + r * 0.72), tex, rot=((x, y, z), 0, 45, 0)),
           B(name + "Hole", (x - 0.35, y + h, z - 0.35), (x + 0.35, y + h + 0.05, z + 0.35), "black")]
    for i, a in enumerate((0, 45, 90, 135)):
        out.append(B(f"{name}Teeth{i}", (x - r, y, z - 0.35), (x + r, y + h, z + 0.35), tex, rot=((x, y, z), 0, a, 0)))
    return out


def chicken_coop():
    # A little coop with a ramp, a hen in front, and a nest box with eggs in the hay.
    ramp = ((5, 0.6, 8), -18, 0, 0)
    eggs = [B(f"Egg{i}", (x, 2.0, z), (x + 0.9, 3.1, z + 1.1), "egg") for i, (x, z) in enumerate([(11.2, 10.4), (12.6, 11.2), (11.8, 12.2)])]
    return [
        B("Coop", (1, 0, 1), (9, 7, 8), "henbox"),
        B("Roof", (0.4, 7, 0.4), (9.6, 7.8, 8.8), "planks"),
        B("Ridge", (0.8, 7.8, 3.6), (9.2, 8.6, 5.6), "planks"),
        B("Door", (3.6, 0.6, 7.95), (6.4, 4.4, 8.1), "black"),
        B("Ramp", (3.8, 0.4, 8), (6.2, 0.8, 12), "planks", rot=ramp),
        *[B(f"Cleat{i}", (3.8, 0.8, 8.8 + i * 1.2), (6.2, 1.1, 9.1 + i * 1.2), "aged", rot=ramp) for i in range(3)],
        B("NestFloor", (10, 0, 9), (15, 0.6, 14), "planks"),
        *ring("Nest", 10, 9, 15, 14, 0.6, 2.6, 0.5, "planks"),
        B("NestHay", (10.5, 0.6, 9.5), (14.5, 2.0, 13.5), "haytop"),
        *eggs,
        B("HenBody", (1.4, 1.0, 10.0), (4.0, 3.2, 13.4), "wool"),
        B("HenWingL", (1.1, 1.6, 10.4), (1.4, 2.8, 12.8), "wool"), B("HenWingR", (4.0, 1.6, 10.4), (4.3, 2.8, 12.8), "wool"),
        B("HenTail", (1.9, 2.4, 9.2), (3.5, 4.4, 10.2), "wool"),
        B("HenHead", (2.0, 3.0, 12.6), (3.4, 4.8, 13.8), "wool"),
        B("HenBeak", (2.4, 3.8, 13.8), (3.0, 4.2, 14.4), "orange"),
        B("HenComb", (2.4, 4.8, 12.8), (3.0, 5.4, 13.6), "red"), B("HenWattle", (2.5, 3.2, 13.8), (2.9, 3.8, 14.1), "red"),
        B("HenLegL", (2.0, 0, 11.4), (2.4, 1.0, 11.8), "orange"), B("HenLegR", (3.0, 0, 11.4), (3.4, 1.0, 11.8), "orange"),
        *[B(f"Grain{i}", (x, 0, z), (x + 0.5, 0.2, z + 0.5), "haytop") for i, (x, z) in enumerate([(5.4, 13.0), (6.6, 14.2), (7.4, 12.6), (5.8, 15.0)])],
    ]


def piggery():
    # A feed trough and a piglet in front of it.
    legs = [B(f"Leg{i}", (x, 0, z), (x + 1.2, 1.6, z + 1.2), "pig") for i, (x, z) in enumerate([(4.4, 8.4), (4.4, 11.2), (8.4, 8.4), (8.4, 11.2)])]
    return [
        B("TroughFloor", (2, 0, 2), (14, 0.8, 6), "trough"),
        *ring("Trough", 1.6, 1.6, 14.4, 6.4, 0.8, 3.4, 0.6, "trough"),
        B("TroughLegL", (1.2, 0, 1.2), (2.4, 2.0, 6.8), "trough"), B("TroughLegR", (13.6, 0, 1.2), (14.8, 2.0, 6.8), "trough"),
        B("Feed", (2.2, 0.8, 2.2), (13.8, 2.6, 5.8), "feed", uv={"up": [0, 0, 16, 8]}),
        *legs,
        B("Body", (3.8, 1.4, 8.0), (10.2, 5.6, 12.8), "pig"),
        B("Head", (10.2, 2.2, 8.6), (12.8, 5.4, 12.2), "pig"),
        B("Snout", (12.8, 2.8, 9.6), (13.6, 4.2, 11.2), "pinkdark"),
        B("Nostrils", (13.6, 3.2, 10.0), (13.65, 3.8, 10.8), "black"),
        B("EyeL", (12.82, 4.3, 9.0), (12.9, 4.8, 9.5), "black"), B("EyeR", (12.82, 4.3, 11.3), (12.9, 4.8, 11.8), "black"),
        B("EarL", (10.6, 5.4, 8.8), (11.6, 6.4, 9.8), "pinkdark"), B("EarR", (10.6, 5.4, 11.0), (11.6, 6.4, 12.0), "pinkdark"),
        B("Tail", (3.2, 4.4, 10.0), (3.8, 5.4, 10.8), "pinkdark"),
        B("Mud", (2.0, 0, 13.6), (8.0, 0.2, 15.6), "earth"),
    ]


def shepherd():
    # A pile of fresh wool and a pair of shears by a piece of fence, a basket of wool beside it.
    return [
        *fence("Fence", 2.0),
        B("Wool1", (3.0, 0, 6.0), (11.0, 2.4, 12.4), "wool"),
        B("Wool2", (4.0, 2.4, 6.8), (9.6, 4.0, 11.4), "wool"),
        B("Wool3", (5.0, 4.0, 7.6), (8.2, 5.0, 10.2), "wool"),
        B("Wool4", (9.6, 2.4, 9.0), (11.4, 3.4, 11.8), "wool"),
        B("ShearBladeA", (10.6, 0, 12.6), (14.6, 0.4, 13.3), "iron", rot=((12.6, 0.2, 13), 0, 14, 0)),
        B("ShearBladeB", (10.6, 0.4, 12.6), (14.6, 0.8, 13.3), "iron", rot=((12.6, 0.2, 13), 0, -14, 0)),
        B("ShearSpring", (14.4, 0, 12.2), (15.4, 0.8, 13.8), "iron"),
        B("BasketFloor", (12.0, 0, 5.0), (15.6, 0.4, 9.0), "rope"),
        *ring("Basket", 12.0, 5.0, 15.6, 9.0, 0.4, 3.0, 0.5, "rope"),
        B("BasketWool", (12.5, 2.2, 5.5), (15.1, 3.6, 8.5), "wool"),
    ]


def goatherd():
    # A milking stool with a cheese on it, a pail of milk, a bell hung on a piece of fence.
    return [
        *fence("Fence", 2.0),
        B("Bell", (3.2, 3.4, 3.2), (4.6, 5.0, 4.6), "brass"), B("BellStrap", (3.6, 5.0, 3.4), (4.2, 6.0, 4.4), "leather"),
        B("StoolTop", (3.4, 4.2, 7.0), (8.6, 5.0, 12.0), "oak"),
        B("StoolLeg1", (3.8, 0, 7.4), (4.8, 4.2, 8.4), "oak"), B("StoolLeg2", (7.2, 0, 7.4), (8.2, 4.2, 8.4), "oak"),
        B("StoolLeg3", (5.5, 0, 10.6), (6.5, 4.2, 11.6), "oak"),
        B("Cheese", (4.2, 5.0, 8.0), (7.6, 6.8, 11.2), "yellow"),
        B("CheeseCut", (6.4, 5.0, 8.0), (7.6, 6.8, 9.2), "white"),
        B("Pail", (9.6, 0, 8.4), (14.0, 4.6, 12.8), "barrel"),
        B("Milk", (10.0, 3.8, 8.8), (13.6, 4.3, 12.4), "white"),
        B("PailHandle", (9.4, 4.6, 10.4), (14.2, 5.2, 10.8), "iron"),
        B("Rope", (10.6, 0, 13.4), (14.6, 0.5, 14.2), "rope"),
    ]


def herdsman():
    # A hay bale with a shepherd's crook leaning on it, a cow bell and a coiled halter rope.
    crook = ((13, 0, 7), 0, 0, 8)
    return [
        B("Bale", (1.6, 0, 3.0), (11.6, 7.0, 10.4), {"*": "hay", "up": "haytop", "down": "haytop"}),
        B("Band1", (3.6, -0.05, 2.9), (4.4, 7.05, 10.5), "rope"), B("Band2", (8.8, -0.05, 2.9), (9.6, 7.05, 10.5), "rope"),
        B("Staff", (12.6, 0, 6.6), (13.4, 15.0, 7.4), "oak", rot=crook),
        B("HookTop", (12.6, 15.0, 6.6), (15.4, 15.8, 7.4), "oak", rot=crook),
        B("HookDown", (14.6, 13.2, 6.6), (15.4, 15.0, 7.4), "oak", rot=crook),
        B("Bell", (2.4, 7.0, 4.4), (4.4, 9.0, 6.4), "brass"), B("BellMouth", (2.2, 7.0, 4.2), (4.6, 7.4, 6.6), "brass"),
        B("BellStrap", (4.4, 7.0, 4.8), (8.4, 7.3, 5.8), "leather"),
        *ring("Coil", 3.0, 11.6, 8.6, 15.4, 0, 0.8, 0.8, "rope"),
        *ring("Coil2", 3.6, 12.2, 8.0, 14.8, 0.8, 1.4, 0.7, "rope"),
    ]


def apiary():
    # A woven straw skep on a little stand, bees about it, a honey pot and a honeycomb.
    bees = [B(f"Bee{i}", (x, y, z), (x + 0.5, y + 0.4, z + 0.4), "yellow") for i, (x, y, z) in
            enumerate([(11.0, 9.4, 12.0), (12.4, 11.6, 9.4), (2.6, 12.4, 10.4), (9.8, 13.6, 6.0)])]
    stripes = [B(f"BeeStripe{i}", (x + 0.2, y - 0.01, z - 0.01), (x + 0.3, y + 0.41, z + 0.41), "black") for i, (x, y, z) in
               enumerate([(11.0, 9.4, 12.0), (12.4, 11.6, 9.4), (2.6, 12.4, 10.4), (9.8, 13.6, 6.0)])]
    return [
        B("StandTop", (2.4, 4, 3.4), (11.6, 5, 12.6), "planks"),
        *legs4(2.8, 3.8, 11.2, 12.2, 4, w=1.2, tex="aged"),
        B("Skep1", (3.4, 5, 4.4), (10.6, 7.4, 11.6), "skep"),
        B("Skep2", (3.8, 7.4, 4.8), (10.2, 9.4, 11.2), "skep"),
        B("Skep3", (4.6, 9.4, 5.6), (9.4, 11.0, 10.4), "skep"),
        B("Skep4", (5.6, 11.0, 6.6), (8.4, 12.0, 9.4), "skep"),
        B("Entrance", (6.2, 5.0, 11.55), (7.8, 6.2, 11.7), "black"),
        *bees, *stripes,
        B("Pot", (12.0, 0, 10.4), (15.4, 3.6, 13.8), "ceramic"),
        B("Honey", (12.4, 3.2, 10.8), (15.0, 3.8, 13.4), "honey"),
        B("Dipper", (13.4, 3.4, 11.8), (14.0, 6.6, 12.4), "oak", rot=((13.7, 3.4, 12.1), 0, 0, -16)),
        B("Comb", (12.0, 0, 3.6), (15.2, 0.8, 7.6), "honey"),
    ]


def composter():
    # A slatted bin full of scraps and earth, a pitchfork leaning on it and a bucket of peelings.
    fork = ((13.6, 0, 6), 0, 0, 10)
    slats = []
    for i, y in enumerate((0.4, 2.8, 5.2)):
        slats += ring(f"Slat{i}", 1.4, 2.0, 12.0, 12.6, y, y + 1.8, 0.6, "planks")
    return [
        B("PostA", (1.0, 0, 1.6), (2.0, 7.6, 2.6), "aged"), B("PostB", (11.4, 0, 1.6), (12.4, 7.6, 2.6), "aged"),
        B("PostC", (1.0, 0, 12.0), (2.0, 7.6, 13.0), "aged"), B("PostD", (11.4, 0, 12.0), (12.4, 7.6, 13.0), "aged"),
        *slats,
        B("Compost", (2.0, 0, 2.6), (11.4, 6.4, 12.0), "earth"),
        B("Scrap1", (3.0, 6.4, 4.0), (5.4, 7.0, 6.0), "leaf"), B("Scrap2", (7.0, 6.4, 7.4), (9.0, 7.0, 8.6), "orange"),
        B("Scrap3", (4.6, 6.4, 9.0), (6.6, 6.9, 10.6), "haytop"), B("Scrap4", (8.4, 6.4, 3.6), (10.2, 6.8, 5.2), "leaf"),
        B("ForkHandle", (13.2, 2.4, 5.6), (14.0, 15.4, 6.4), "debarked", rot=fork),
        B("ForkBar", (12.0, 2.0, 5.6), (15.2, 2.6, 6.4), "iron", rot=fork),
        *[B(f"Tine{i}", (x, 0, 5.7), (x + 0.5, 2.0, 6.3), "iron", rot=fork) for i, x in enumerate((12.0, 13.35, 14.7))],
        B("Bucket", (12.4, 0, 10.4), (15.6, 3.4, 13.6), "bucket"),
        B("Peel", (12.8, 3.0, 10.8), (15.2, 3.6, 13.2), "orange"),
    ]


def guard_tower():
    # A chest with a map spread on it and a horn, a spear rack with a shield, and a lantern on a pole.
    shield = ((12.4, 0, 6.2), -10, 0, 0)
    return [
        B("Chest", (1.0, 0, 8.4), (8.6, 5.0, 14.4), {"*": "chest", "up": "chestlid"}),
        B("ChestLid", (0.8, 5.0, 8.2), (8.8, 6.2, 14.6), "chestlid"),
        B("Lock", (4.2, 3.2, 14.4), (5.4, 4.8, 14.7), "iron"),
        B("Map", (1.6, 6.2, 9.0), (8.0, 6.35, 13.8), "map", uv={"up": [0, 0, 16, 16]}),
        B("Horn", (5.6, 6.35, 9.6), (8.4, 7.4, 10.6), "bone"), B("HornTip", (4.8, 6.35, 9.8), (5.6, 7.0, 10.4), "brass"),
        B("RackPostL", (9.0, 0, 2.0), (10.0, 13.0, 3.0), "aged"), B("RackPostR", (14.6, 0, 2.0), (15.6, 13.0, 3.0), "aged"),
        B("RackBar", (8.8, 10.6, 2.0), (15.8, 11.4, 3.4), "aged"), B("RackLow", (8.8, 1.6, 2.0), (15.8, 2.4, 3.4), "aged"),
        B("Spear1", (10.8, 0.4, 3.4), (11.4, 15.0, 4.0), "debarked"), B("Spear1Head", (10.6, 15.0, 3.3), (11.6, 17.0, 4.1), "iron"),
        B("Spear2", (13.0, 0.4, 3.4), (13.6, 14.4, 4.0), "debarked"), B("Spear2Head", (12.8, 14.4, 3.3), (13.8, 16.4, 4.1), "iron"),
        B("Shield", (9.6, 0.4, 5.4), (15.2, 8.4, 6.4), {"*": "planks", "south": "blue"}, rot=shield),
        B("ShieldBoss", (11.6, 3.4, 6.4), (13.2, 5.0, 7.0), "iron", rot=shield),
        B("ShieldRim", (9.6, 7.8, 6.4), (15.2, 8.4, 6.7), "iron", rot=shield),
        B("Pole", (1.6, 0, 2.0), (2.6, 15.6, 3.0), "aged"),
        B("PoleArm", (2.6, 14.4, 2.0), (6.0, 15.2, 3.0), "aged"),
        B("Chain", (4.6, 12.6, 2.3), (5.0, 14.4, 2.7), "iron"),
        *lantern("Lantern", 3.9, 9.6, 1.6, 1.8, 2.6),
    ]


def barracks():
    # A wall rack with two painted shields over crossed spears, and a straw training dummy.
    sp1 = ((5, 8, 1.6), 0, 0, 38)
    sp2 = ((5, 8, 1.6), 0, 0, -38)
    return [
        B("RackPostL", (0.4, 0, 0.6), (1.4, 15, 1.6), "aged"), B("RackPostR", (8.6, 0, 0.6), (9.6, 15, 1.6), "aged"),
        B("RackTop", (0.2, 14, 0.6), (9.8, 15, 1.8), "aged"), B("RackLow", (0.2, 2.0, 0.6), (9.8, 3.0, 1.8), "aged"),
        B("SpearA", (4.7, 1.0, 1.7), (5.3, 15.0, 2.3), "debarked", rot=sp1),
        B("SpearAHead", (4.5, 15.0, 1.6), (5.5, 17.0, 2.4), "iron", rot=sp1),
        B("SpearB", (4.7, 1.0, 1.7), (5.3, 15.0, 2.3), "debarked", rot=sp2),
        B("SpearBHead", (4.5, 15.0, 1.6), (5.5, 17.0, 2.4), "iron", rot=sp2),
        B("Shield1", (1.2, 4.6, 2.4), (4.8, 10.8, 3.2), {"*": "planks", "south": "red"}),
        B("Shield1Band", (2.7, 4.6, 3.2), (3.3, 10.8, 3.4), "white"), B("Shield1Boss", (2.4, 7.0, 3.3), (3.6, 8.2, 3.8), "iron"),
        B("Shield2", (5.2, 4.6, 2.4), (8.8, 10.8, 3.2), {"*": "planks", "south": "blue"}),
        B("Shield2Band", (5.2, 7.4, 3.2), (8.8, 8.0, 3.4), "white"), B("Shield2Boss", (6.4, 7.0, 3.3), (7.6, 8.2, 3.8), "iron"),
        B("DummyFootA", (9.6, 0, 9.6), (15.6, 0.8, 10.6), "aged"), B("DummyFootB", (12.1, 0, 7.1), (13.1, 0.8, 13.1), "aged"),
        B("DummyPost", (12.1, 0.8, 9.6), (13.1, 7.0, 10.6), "aged"),
        B("DummyBody", (10.6, 6.0, 8.6), (14.6, 12.0, 11.6), {"*": "burlap", "south": "burlapstitch"}),
        B("DummyArms", (8.8, 10.2, 9.6), (16.0, 11.0, 10.6), "aged"),
        B("DummyHead", (11.4, 12.0, 9.0), (13.8, 14.4, 11.2), "burlap"),
        B("DummyStraw", (11.8, 14.4, 9.4), (13.4, 15.0, 10.8), "haytop"),
    ]


def healer():
    # A table with a mortar of herbs, bandage rolls, a jar of salve, and bundles of herbs drying on a rack behind.
    herbs = []
    for i, x in enumerate((3.0, 7.0, 11.0)):
        herbs += [B(f"Herb{i}", (x, 10.4, 2.6), (x + 1.8, 14.2, 4.0), "leaf"),
                  B(f"HerbTie{i}", (x + 0.3, 14.2, 2.9), (x + 1.5, 14.8, 3.7), "rope")]
    return [
        B("RackPostL", (1.0, 0, 2.8), (2.0, 16, 3.8), "aged"), B("RackPostR", (14.0, 0, 2.8), (15.0, 16, 3.8), "aged"),
        B("RackBar", (0.8, 14.8, 2.8), (15.2, 15.8, 3.8), "aged"),
        *herbs,
        B("Top", (1.4, 7, 5.0), (14.6, 8, 14.0), {"*": "tableside", "up": "tabletop"}),
        *legs4(2.0, 5.6, 14.0, 13.4, 7),
        B("Mortar", (2.6, 8, 6.6), (6.2, 10.2, 10.2), "stone"),
        B("MortarHerbs", (3.0, 9.8, 7.0), (5.8, 10.3, 9.8), "leaf"),
        B("Pestle", (4.2, 9.4, 8.0), (5.0, 13.0, 8.8), "stone", rot=((4.6, 9.4, 8.4), 0, 0, -20)),
        B("Bandage1", (7.0, 8, 10.2), (10.2, 9.6, 11.8), "bandage"),
        B("Bandage2", (7.4, 8, 12.0), (9.8, 9.2, 13.4), "bandage"),
        B("BandageTail", (10.2, 8, 10.6), (12.8, 8.1, 11.4), "bandage"),
        B("Jar", (10.6, 8, 6.4), (13.2, 11.0, 9.0), "ceramic"), B("JarLid", (10.4, 11.0, 6.2), (13.4, 11.6, 9.2), "planks"),
        B("Bowl", (7.2, 8, 6.4), (10.0, 8.4, 9.2), "ceramic"),
        *ring("BowlRim", 7.2, 6.4, 10.0, 9.2, 8.4, 9.4, 0.4, "ceramic"),
        B("BowlWater", (7.6, 8.4, 6.8), (9.6, 9.0, 8.8), "blue"),
    ]


def church():
    # A carved stone altar with a white cloth, two tall candles, an open book, and a kneeling bench.
    return [
        B("Altar", (2.4, 0, 3.6), (13.6, 8.6, 9.6), {"*": "altarside", "south": "altarfront", "up": "altartop"},
          uv={"south": [0, 0, 16, 16]}),
        B("Cloth", (2.0, 8.6, 3.2), (14.0, 9.0, 10.0), "white"),
        B("ClothFront", (5.0, 5.0, 9.8), (11.0, 9.0, 10.1), "red"),
        B("ClothTrim", (5.0, 5.0, 10.1), (11.0, 5.6, 10.2), "gold"),
        B("Holder1", (2.8, 9.0, 4.6), (4.4, 9.6, 6.2), "brass"), B("Candle1", (3.1, 9.6, 4.9), (4.1, 14.0, 5.9), "candle"),
        B("Flame1", (3.45, 14.0, 5.25), (3.75, 14.8, 5.55), "ember"),
        B("Holder2", (11.6, 9.0, 4.6), (13.2, 9.6, 6.2), "brass"), B("Candle2", (11.9, 9.6, 4.9), (12.9, 14.0, 5.9), "candle"),
        B("Flame2", (12.25, 14.0, 5.25), (12.55, 14.8, 5.55), "ember"),
        B("BookL", (5.2, 9.0, 5.2), (8.0, 9.6, 8.8), {"*": "pages", "down": "ledgercover"}, rot=((8, 9, 7), 0, 0, 8)),
        B("BookR", (8.0, 9.0, 5.2), (10.8, 9.6, 8.8), {"*": "pages", "down": "ledgercover"}, rot=((8, 9, 7), 0, 0, -8)),
        B("Ribbon", (7.8, 6.6, 8.6), (8.2, 9.4, 8.8), "red"),
        B("Bench", (2.4, 2.4, 12.0), (13.6, 3.4, 14.6), "oak"),
        B("BenchLegL", (3.0, 0, 12.4), (4.0, 2.4, 14.2), "oak"), B("BenchLegR", (12.0, 0, 12.4), (13.0, 2.4, 14.2), "oak"),
        B("Cushion", (4.4, 3.4, 12.4), (11.6, 4.0, 14.2), "red"),
    ]


def graveyard():
    # A grave mound with a wooden cross and flowers, a spade stuck in a pile of earth, and a lantern.
    return [
        B("Mound", (3.0, 0, 5.0), (11.0, 1.4, 15.0), {"*": "earth", "up": "soil"}),
        B("MoundTop", (3.8, 1.4, 5.8), (10.2, 2.2, 14.2), {"*": "earth", "up": "soil"}),
        B("Cross", (6.4, 0, 3.4), (7.6, 12.0, 4.6), "aged"),
        B("CrossBar", (3.8, 8.0, 3.4), (10.2, 9.2, 4.6), "aged"),
        B("Wreath", (6.0, 8.0, 4.6), (8.0, 9.2, 4.9), "leaf"),
        *[B(f"Flower{i}", (x, 2.2, z), (x + 0.8, 3.0, z + 0.8), c) for i, (x, z, c) in
          enumerate([(5.0, 7.0, "red"), (6.4, 6.6, "white"), (7.8, 7.2, "yellow"), (8.8, 6.4, "red")])],
        *[B(f"Stem{i}", (x + 0.3, 2.2, z + 0.3), (x + 0.5, 2.6, z + 0.5), "leaf") for i, (x, z) in
          enumerate([(5.0, 7.0), (6.4, 6.6), (7.8, 7.2), (8.8, 6.4)])],
        B("Dirt", (11.6, 0, 9.4), (15.6, 1.6, 13.6), "earth"),
        B("SpadeBlade", (12.6, 0.6, 11.2), (14.6, 3.8, 11.6), "iron"),
        B("SpadeHandle", (13.2, 3.8, 11.0), (14.0, 12.6, 11.8), "debarked"),
        B("SpadeGrip", (12.4, 12.6, 11.0), (14.8, 13.4, 11.8), "debarked"),
        *lantern("Lantern", 12.4, 0, 2.6, 2.2, 3.4),
    ]


def school():
    # A slate board on an easel with chalk writing, a bench with an open book and a slate, and chalk.
    chalk = [B(f"Chalk{i}", (x, y, 4.85), (x + w, y + 0.4, 4.95), "white") for i, (x, y, w) in
             enumerate([(3.4, 12.4, 4.0), (8.0, 12.4, 2.4), (3.4, 10.8, 6.6), (3.4, 9.2, 3.0), (7.0, 9.2, 4.6), (3.4, 7.6, 5.2)])]
    return [
        B("LegL", (2.2, 0, 4.4), (3.2, 15.0, 5.2), "oak", rot=((2.7, 0, 4.8), -8, 0, 0)),
        B("LegR", (12.8, 0, 4.4), (13.8, 15.0, 5.2), "oak", rot=((13.3, 0, 4.8), -8, 0, 0)),
        B("LegBack", (7.6, 0, 0.6), (8.4, 14.4, 1.4), "oak", rot=((8, 0, 1), 12, 0, 0)),
        B("Board", (2.4, 6.4, 4.0), (13.6, 14.2, 4.8), "slate"),
        B("FrameTop", (2.0, 14.2, 3.8), (14.0, 14.8, 5.0), "oak"), B("FrameBot", (2.0, 5.8, 3.8), (14.0, 6.4, 5.0), "oak"),
        B("Tray", (2.0, 5.6, 4.8), (14.0, 6.0, 5.8), "oak"),
        B("ChalkStick", (10.6, 6.0, 5.0), (12.0, 6.4, 5.4), "white"),
        *chalk,
        B("BenchTop", (2.0, 3.6, 10.0), (14.0, 4.6, 13.4), "oak"),
        B("BenchLegL", (2.8, 0, 10.4), (4.0, 3.6, 13.0), "oak"), B("BenchLegR", (12.0, 0, 10.4), (13.2, 3.6, 13.0), "oak"),
        B("BookL", (3.6, 4.6, 10.6), (6.2, 5.2, 13.0), {"*": "pages", "down": "ledgercover"}, rot=((6.2, 4.6, 11.8), 0, 0, 8)),
        B("BookR", (6.2, 4.6, 10.6), (8.8, 5.2, 13.0), {"*": "pages", "down": "ledgercover"}, rot=((6.2, 4.6, 11.8), 0, 0, -8)),
        B("Slate", (9.8, 4.6, 10.6), (13.2, 4.9, 13.0), "slate"),
        B("SlateFrame", (9.6, 4.6, 10.4), (13.4, 4.8, 13.2), "oak"),
    ]


def archive():
    # A bookshelf full of books with scrolls and a candle on top, and a crate of rolled scrolls.
    scrolls = [B(f"Scroll{i}", (x, y, z), (x + 0.9, y + h, z + 0.9), "paper") for i, (x, y, z, h) in
               enumerate([(11.6, 0, 10.8, 5.6), (12.8, 0, 11.4, 6.4), (13.6, 0, 10.6, 5.2), (12.2, 0, 12.6, 6.0)])]
    return [
        B("Lower", (1, 0, 3.6), (15, 7.4, 8.0), {"*": "shelfside", "south": "shelf1", "up": "shelftop", "down": "shelftop"},
          uv={"south": [0, 0, 16, 16]}),
        B("Upper", (1, 7.4, 3.6), (15, 14.8, 8.0), {"*": "shelfside", "south": "shelf2", "up": "shelftop", "down": "shelftop"},
          uv={"south": [0, 0, 16, 16]}),
        B("TopScroll1", (2.0, 14.8, 4.4), (8.0, 15.8, 5.4), "paper"), B("TopScroll2", (3.0, 14.8, 5.6), (9.4, 15.8, 6.6), "paper"),
        B("ScrollTie", (4.8, 14.75, 4.3), (5.3, 15.9, 6.7), "red"),
        B("Holder", (11.2, 14.8, 4.8), (12.8, 15.3, 6.4), "brass"), B("Candle", (11.5, 15.3, 5.1), (12.5, 18.0, 6.1), "candle"),
        B("Flame", (11.85, 18.0, 5.45), (12.15, 18.7, 5.75), "ember"),
        B("CrateFloor", (11.0, 0, 10.0), (15.4, 0.4, 14.4), "planks"),
        *ring("Crate", 11.0, 10.0, 15.4, 14.4, 0.4, 3.4, 0.5, "crate"),
        *scrolls,
        B("Seal", (12.9, 5.6, 12.0), (13.5, 6.0, 12.6), "red"),
        B("Ink", (2.0, 0, 10.8), (4.2, 2.0, 13.0), "ceramic"), B("Quill", (3.0, 1.8, 11.6), (3.4, 6.4, 12.0), "white",
                                                                 rot=((3.2, 1.8, 11.8), 14, 0, 10)),
    ]


def tavern():
    # A barrel with a brass tap and two foaming mugs on it, a stool with another mug beside it.
    def mug(name, x, y, z):
        return [B(name, (x, y, z), (x + 2.0, y + 2.6, z + 2.0), "oak"),
                B(name + "Band", (x - 0.1, y + 0.6, z - 0.1), (x + 2.1, y + 1.1, z + 2.1), "iron"),
                B(name + "Foam", (x + 0.1, y + 2.6, z + 0.1), (x + 1.9, y + 3.0, z + 1.9), "white"),
                B(name + "Handle", (x + 2.0, y + 0.6, z + 0.7), (x + 2.8, y + 2.2, z + 1.3), "oak")]
    return [
        B("Barrel", (2.0, 0, 2.0), (11.0, 11.0, 11.0), {"*": "barrel", "up": "barreltop"}, uv={"up": [0, 0, 16, 16]}),
        B("Tap", (6.0, 2.4, 11.0), (7.4, 3.4, 12.6), "brass"),
        B("Spout", (6.3, 1.6, 12.0), (7.1, 2.4, 12.6), "brass"),
        B("TapHandle", (6.4, 3.4, 11.6), (7.0, 4.8, 12.2), "brass"),
        B("Drip", (6.5, 0, 11.8), (6.9, 0.1, 12.6), "honey"),
        *mug("Mug1", 3.0, 11.0, 4.4), *mug("Mug2", 6.6, 11.0, 6.4),
        B("StoolTop", (10.6, 5.0, 10.4), (15.4, 5.8, 15.2), "oak"),
        *legs4(11.0, 10.8, 15.0, 14.8, 5.0, w=0.9, tex="oak"),
        *mug("Mug3", 12.0, 5.8, 11.6),
        B("Dice1", (13.6, 5.8, 13.8), (14.4, 6.6, 14.6), "bone"), B("Dice2", (12.0, 5.8, 14.0), (12.8, 6.6, 14.8), "bone"),
    ]


def market():
    # A market stall: a counter with goods, a striped awning on posts, and a crate of produce below.
    stripes = [B(f"Awning{i}", (1.0 + i * 2.35, 13.6, 1.6), (3.35 + i * 2.35, 14.1, 13.2), "red" if i % 2 == 0 else "white",
                 rot=((8, 13.85, 1.6), 16, 0, 0)) for i in range(6)]
    return [
        B("PostBL", (1.0, 0, 1.6), (2.0, 14.0, 2.6), "aged"), B("PostBR", (14.0, 0, 1.6), (15.0, 14.0, 2.6), "aged"),
        B("PostFL", (1.0, 7.0, 11.4), (1.8, 10.8, 12.2), "aged"), B("PostFR", (14.2, 7.0, 11.4), (15.0, 10.8, 12.2), "aged"),
        *stripes,
        B("Counter", (1.0, 0, 6.4), (15.0, 7.0, 12.4), {"*": "planks", "up": "tabletop"}),
        B("BasketFloor", (2.0, 7.0, 7.4), (6.4, 7.4, 11.4), "rope"),
        *ring("Basket", 2.0, 7.4, 6.4, 11.4, 7.4, 8.8, 0.4, "rope"),
        *[B(f"Apple{i}", (x, 8.0, z), (x + 1.2, 9.2, z + 1.2), "red") for i, (x, z) in
          enumerate([(2.6, 8.0), (3.9, 8.2), (4.8, 9.6), (3.0, 9.8), (3.8, 8.9)])],
        B("Cabbage1", (7.0, 7.0, 7.8), (9.4, 9.2, 10.2), "leaf"), B("Cabbage2", (7.4, 7.0, 10.0), (9.4, 8.8, 11.8), "leaf"),
        B("Loaf", (10.0, 7.0, 7.6), (13.2, 8.6, 9.6), "bread"), B("LoafTop", (10.4, 8.6, 8.0), (12.8, 9.2, 9.2), "bread"),
        B("Cheese", (10.4, 7.0, 10.0), (13.4, 8.4, 11.8), "yellow"),
        B("Scale", (11.8, 7.0, 6.6), (12.4, 11.0, 7.2), "brass"), B("ScaleBar", (10.0, 10.8, 6.6), (14.2, 11.2, 7.2), "brass"),
        B("PanL", (9.6, 9.0, 6.4), (11.0, 9.3, 7.4), "brass"), B("PanR", (13.2, 9.0, 6.4), (14.6, 9.3, 7.4), "brass"),
        B("Sack", (2.0, 0, 12.8), (5.6, 3.8, 15.6), {"*": "burlap", "south": "burlapstitch"}),
        B("SackGrain", (2.4, 3.8, 13.2), (5.2, 4.2, 15.2), "haytop"),
    ]


def mint():
    # A screw press striking gears, a stack of finished rusty gears and a few loose ones.
    return [
        B("Base", (2.6, 0, 3.6), (11.4, 3.0, 10.4), "aged"),
        B("Anvil", (5.0, 3.0, 5.0), (9.0, 4.4, 9.0), "anvil"),
        B("PostL", (2.8, 3.0, 6.0), (4.4, 14.0, 8.0), "aged"), B("PostR", (9.6, 3.0, 6.0), (11.2, 14.0, 8.0), "aged"),
        B("Beam", (2.2, 12.6, 5.4), (11.8, 14.6, 8.6), "aged"),
        B("Screw", (6.4, 6.2, 6.4), (7.6, 15.6, 7.6), "iron"),
        *[B(f"Thread{i}", (6.2, y, 6.2), (7.8, y + 0.3, 7.8), "iron") for i, y in enumerate((8.0, 9.2, 10.4, 11.6))],
        B("Plate", (5.2, 5.4, 5.2), (8.8, 6.2, 8.8), "iron"),
        B("Bar", (1.0, 15.0, 6.6), (13.0, 15.6, 7.4), "iron"),
        B("KnobL", (0.4, 14.8, 6.4), (1.2, 15.8, 7.6), "iron"), B("KnobR", (12.8, 14.8, 6.4), (13.6, 15.8, 7.6), "iron"),
        *gear("Gear1", 13.0, 0, 13.0, 2.4), *gear("Gear2", 13.0, 0.7, 13.0, 2.2),
        *gear("Gear3", 13.0, 1.4, 13.0, 2.4), *gear("Gear4", 13.2, 2.1, 12.8, 2.0),
        *gear("Gear5", 4.0, 0, 13.4, 1.8), *gear("Gear6", 7.0, 4.4, 7.0, 1.6, 0.5),
        B("Blank", (8.8, 0, 12.0), (10.6, 0.5, 13.8), "iron"),
    ]


def explorer():
    # A backpack with a bedroll, a map case of rolled maps, an unrolled map with a compass, and a walking stick.
    stick = ((14.6, 0, 3.0), 0, 0, 10)
    return [
        B("Pack", (1.4, 0, 2.4), (7.4, 8.0, 6.8), "leather"),
        B("PackFlap", (1.2, 5.6, 6.6), (7.6, 8.2, 7.2), "leather"),
        B("PackPocket", (2.6, 1.4, 6.8), (6.2, 4.4, 7.6), "leather"),
        B("Buckle", (4.0, 5.6, 7.2), (4.8, 6.6, 7.4), "brass"),
        B("Bedroll", (0.8, 8.0, 3.0), (8.0, 10.6, 5.8), "red"),
        B("BedrollTie", (2.6, 7.9, 2.8), (3.2, 10.7, 6.0), "leather"), B("BedrollTie2", (5.6, 7.9, 2.8), (6.2, 10.7, 6.0), "leather"),
        B("Case", (9.0, 0, 2.4), (12.0, 7.4, 5.4), "leather"),
        B("CaseBand", (8.8, 5.6, 2.2), (12.2, 6.2, 5.6), "brass"),
        B("Roll1", (9.4, 6.0, 2.8), (10.4, 10.0, 3.8), "paper"), B("Roll2", (10.6, 6.0, 3.4), (11.6, 9.4, 4.4), "paper"),
        B("Roll3", (9.8, 6.0, 4.2), (10.8, 8.8, 5.2), "paper"),
        B("Map", (2.0, 0, 9.2), (11.4, 0.15, 15.4), "map", uv={"up": [0, 0, 16, 16]}),
        B("MapRollL", (1.4, 0, 9.0), (2.2, 0.8, 15.6), "paper"),
        B("Compass", (7.6, 0.15, 11.0), (10.0, 0.8, 13.4), "brass"),
        B("CompassFace", (7.9, 0.8, 11.3), (9.7, 0.85, 13.1), "white"),
        B("Needle", (8.7, 0.85, 11.5), (8.9, 0.95, 12.2), "red"), B("Needle2", (8.7, 0.85, 12.2), (8.9, 0.95, 12.9), "iron"),
        B("Stick", (14.2, 0, 2.6), (15.0, 15.6, 3.4), "debarked", rot=stick),
        B("StickTop", (14.0, 15.6, 2.4), (15.2, 16.4, 3.6), "leather", rot=stick),
    ]


def boarding_house():
    # A bunk bed with a blanket on each bunk, and a ladder up to the top one.
    posts = [B(f"Post{i}", (x, 0, z), (x + 1, 15.4, z + 1), "bedside") for i, (x, z) in enumerate([(1, 3), (14, 3), (1, 10), (14, 10)])]

    def bunk(name, y, blanket):
        return [B(name + "Frame", (1, y, 3), (15, y + 1.2, 11), "bedside"),
                B(name + "Mattress", (2, y + 1.2, 3.6), (14, y + 2.4, 10.4), "mattress"),
                B(name + "Blanket", (5.4, y + 2.0, 3.4), (14.2, y + 2.8, 10.6), blanket),
                B(name + "Pillow", (2.2, y + 2.4, 4.6), (4.8, y + 3.4, 9.4), "pillow")]
    return [
        *posts,
        *bunk("Low", 2.0, "blanket"), *bunk("High", 9.6, "greenblanket"),
        B("Rail", (1, 13.4, 10.2), (15, 14.2, 11), "bedside"),
        B("LadderL", (10.6, 0, 11.0), (11.4, 13.0, 11.8), "oak"), B("LadderR", (13.6, 0, 11.0), (14.4, 13.0, 11.8), "oak"),
        *[B(f"Rung{i}", (11.4, y, 11.1), (13.6, y + 0.6, 11.7), "oak") for i, y in enumerate((2.6, 5.2, 7.8, 10.4))],
        B("Chest", (1.6, 0, 11.6), (8.0, 2.2, 15.4), {"*": "chest", "up": "chestlid"}),
    ]


def courier_station():
    # A two-wheeled hand cart loaded with crates and a sack, resting on its legs, ready for deliveries.
    def wheel(name, x):
        return [B(name, (x, 0.6, 4.6), (x + 1.0, 8.8, 12.8), "aged"),
                B(name + "b", (x, 0.6, 4.6), (x + 1.0, 8.8, 12.8), "aged", rot=((x + 0.5, 4.7, 8.7), 45, 0, 0)),
                B(name + "Hub", (x - 0.3, 3.9, 7.9), (x + 1.3, 5.5, 9.5), "iron")]
    return [
        *wheel("WheelL", 1.0), *wheel("WheelR", 15.0),
        B("Axle", (1.6, 4.3, 8.3), (15.4, 5.1, 9.1), "iron"),
        B("Bed", (2.4, 4.4, 2.6), (14.0, 5.4, 12.6), "planks"),
        *ring("Side", 2.4, 2.6, 14.0, 12.6, 5.4, 6.8, 0.5, "planks"),
        B("HandleL", (3.0, 4.6, 12.6), (3.8, 5.4, 16.0), "aged"), B("HandleR", (12.6, 4.6, 12.6), (13.4, 5.4, 16.0), "aged"),
        B("LegL", (3.0, 0, 14.6), (3.8, 4.6, 15.4), "aged"), B("LegR", (12.6, 0, 14.6), (13.4, 4.6, 15.4), "aged"),
        B("Crate1", (3.2, 5.4, 3.2), (8.6, 10.8, 8.6), {"*": "crate", "up": "planks"}),
        B("Crate1Label", (4.6, 7.2, 8.6), (7.2, 8.8, 8.7), "label"),
        B("Crate2", (9.0, 5.4, 3.6), (13.2, 9.6, 7.8), {"*": "crate", "up": "planks"}),
        B("Crate3", (4.0, 10.8, 3.8), (7.8, 13.6, 7.6), {"*": "crate", "up": "planks"}),
        B("Sack", (8.8, 5.4, 8.4), (13.0, 9.4, 12.0), {"*": "burlap", "south": "burlapstitch"}),
        B("SackTie", (9.4, 9.4, 9.0), (12.4, 10.2, 11.4), "rope"),
        B("Parcel", (3.6, 5.4, 9.0), (7.6, 7.4, 12.0), "paper"), B("ParcelString", (5.3, 5.35, 8.9), (5.9, 7.45, 12.1), "rope"),
    ]


def healer_station():
    # A folding cot with a pillow and a folded blanket, a basin and bandages beside it.
    def xlegs(name, x):
        return [B(name + "A", (x, 0, 7.2), (x + 0.8, 7.0, 7.8), "debarked", rot=((x + 0.4, 3.0, 7.5), 34, 0, 0)),
                B(name + "B", (x, 0, 7.2), (x + 0.8, 7.0, 7.8), "debarked", rot=((x + 0.4, 3.0, 7.5), -34, 0, 0))]
    return [
        *xlegs("LegsL", 2.0), *xlegs("LegsR", 13.2),
        B("RailN", (1.0, 5.2, 4.0), (15.0, 6.0, 4.8), "debarked"), B("RailS", (1.0, 5.2, 10.2), (15.0, 6.0, 11.0), "debarked"),
        B("Canvas", (1.4, 5.6, 4.6), (14.6, 6.0, 10.4), "white"),
        B("Pillow", (1.8, 6.0, 5.2), (4.6, 7.2, 9.8), "pillow"),
        B("Blanket", (9.4, 6.0, 4.4), (14.4, 7.4, 10.6), "greenblanket"),
        B("Basin", (1.0, 0, 12.0), (4.6, 1.0, 15.6), "ceramic"),
        *ring("BasinRim", 1.0, 12.0, 4.6, 15.6, 1.0, 1.8, 0.4, "ceramic"),
        B("Water", (1.4, 1.0, 12.4), (4.2, 1.5, 15.2), "blue"),
        B("Bandage1", (6.0, 0, 12.4), (8.6, 1.6, 14.0), "bandage"), B("Bandage2", (8.8, 0, 13.0), (11.0, 1.4, 14.4), "bandage"),
        B("Satchel", (11.6, 0, 11.6), (15.4, 3.2, 14.6), "leather"),
        B("SatchelCross", (12.9, 1.0, 14.6), (14.1, 2.6, 14.75), "red"), B("SatchelCross2", (12.3, 1.6, 14.6), (14.7, 2.0, 14.75), "red"),
    ]


TEXTURES = os.path.join(REPO, "assets", "createacolony", "textures")


def save(img, rel):
    path = os.path.join(TEXTURES, rel + ".png")
    os.makedirs(os.path.dirname(path), exist_ok=True)
    Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(path)


# ---------------------------------------------------------------- the few textures the game has no block for

def make_scene_textures():
    """Food the scenes show that the game has no fitting block texture for (fish, bread, stew). Grain from game textures, recoloured; 32x32 like the game's."""
    rng = np.random.default_rng(7)
    yy, xx = np.mgrid[0:32, 0:32]

    fish = recolour(game_tex("block/cloth/linen/white"), (150, 162, 166), (210, 216, 212), 1.0)
    back = recolour(game_tex("block/cloth/linen/blue"), (52, 70, 82), (104, 124, 134), 1.2)
    fish[:16] = back[:16]
    fish[(yy < 16) & ((xx + (yy % 4 < 2) * 2) % 4 == 0) & (yy % 4 == 1), :3] *= 0.75   # scales on the back
    fish[16:18, :, :3] = np.array([92, 112, 120]) / 255                                    # side stripe
    fish[24:32, 0:6, :3] = np.array([176, 186, 186]) / 255                                  # head
    fish[25:28, 1:4, :3] = np.array([230, 230, 220]) / 255                                  # eye
    fish[26:27, 2:3, :3] = np.array([16, 16, 18]) / 255
    fish[24:32, 5:6, :3] = np.array([120, 92, 96]) / 255                                    # gill
    save(fish, "block/scenes/fish")

    bread = recolour(game_tex("block/hay/normal-top"), (150, 92, 38), (214, 160, 86), 0.9)
    score = ((xx - yy) % 11 == 0) & (yy > 3) & (yy < 28) & (xx > 3) & (xx < 28)
    bread[score, :3] = np.array([226, 196, 130]) / 255
    bread[((xx - yy) % 11 == 1) & (yy > 3) & (yy < 28) & (xx > 3) & (xx < 28), :3] *= 0.75
    save(bread, "block/scenes/bread")

    stew = recolour(game_tex("block/soil/fertlow"), (104, 54, 24), (176, 104, 48), 1.1)
    bits = rng.random((32, 32))
    stew[bits > 0.94, :3] = np.array([214, 120, 40]) / 255      # carrot
    stew[bits < 0.04, :3] = np.array([92, 120, 44]) / 255       # herbs
    stew[(bits > 0.5) & (bits < 0.53), :3] = np.array([220, 200, 150]) / 255  # turnip
    save(stew, "block/scenes/stew")

    ore = game_tex("block/stone/rock/granite1")                       # the game's copper ore: its overlay on granite
    bits = game_tex("block/stone/ore/nativecopper1")
    a = bits[..., 3:4]
    ore[..., :3] = ore[..., :3] * (1 - a) + bits[..., :3] * a
    save(ore, "block/scenes/ore")

    pig = recolour(game_tex("block/cloth/linen/white"), (206, 138, 128), (240, 184, 172), 0.9)
    save(pig, "block/scenes/pig")
    save(recolour(game_tex("block/cloth/linen/white"), (170, 98, 96), (208, 132, 126), 0.9), "block/scenes/pig-dark")

    rust = recolour(game_tex("block/metal/ingot/iron"), (92, 48, 26), (168, 96, 52), 1.2)
    spots = np.random.default_rng(11).random((32, 32)) > 0.9
    rust[spots, :3] = np.array([120, 104, 92]) / 255
    save(rust, "block/scenes/rust")

    m = recolour(game_tex("block/cloth/paper/blank-small"), (196, 178, 140), (232, 220, 186), 0.8)  # an old map
    land = (np.sin(xx / 4.0) + np.cos(yy / 5.0) + np.sin((xx + yy) / 6.0)) > 0.6
    m[land & (xx > 2) & (xx < 29) & (yy > 2) & (yy < 29), :3] *= np.array([0.78, 0.9, 0.7])
    water = (np.sin(xx / 3.0 + 1) * 3 + 16 - yy) ** 2 < 2.2
    m[water & (xx > 2) & (xx < 29), :3] = np.array([92, 120, 150]) / 255
    for i in range(6, 26, 2):                                                   # a dotted red path
        m[int(8 + i * 0.6), i, :3] = np.array([150, 40, 32]) / 255
    m[24:27, 22:25, :3] = np.array([150, 40, 32]) / 255                         # the X
    m[(xx < 2) | (xx > 29) | (yy < 2) | (yy > 29), :3] *= 0.8
    save(m, "block/scenes/map")
    print("wrote scene textures")


SCENES = {
    "townhall": ("townhall", town_hall),
    "hut-builder": ("hut-builder", builder),
    "hut-residence": ("hut-residence", residence),
    "hut-warehouse": ("warehouse", warehouse),
    "hut-gatherer": ("hut-gatherer", gatherer),
    "hut-forester": ("hut-forester", forester),
    "hut-craftsman": ("hut-craftsman", craftsman),
    "hut-farmer": ("hut-farmer", farmer),
    "hut-hunter": ("hut-hunter", hunter),
    "hut-fisher": ("hut-fisher", fisher),
    "hut-cook": ("hut-cook", cook),
    "hut-bakery": ("hut-bakery", bakery),
    "hut-butcher": ("hut-butcher", butcher),
    "hut-tannery": ("hut-tannery", tannery),
    "hut-potter": ("hut-potter", potter),
    "hut-sawmill": ("hut-sawmill", sawmill),
    "hut-charcoalburner": ("hut-charcoalburner", charcoal_burner),
    "hut-smelter": ("hut-smelter", smelter),
    "hut-blacksmith": ("hut-blacksmith", blacksmith),
    "hut-weaponsmith": ("hut-weaponsmith", weaponsmith),
    "hut-armourer": ("hut-armourer", armourer),
    "hut-tailor": ("hut-tailor", tailor),
    "hut-jeweller": ("hut-jeweller", jeweller),
    "hut-stonemason": ("hut-stonemason", stonemason),
    "hut-fletcher": ("hut-fletcher", fletcher),
    "hut-miner": ("hut-miner", miner),
    "hut-mineshaftentrance": ("hut-mineshaftentrance", mineshaft_entrance),
    "hut-prospector": ("hut-prospector", prospector),
    "hut-quarry": ("hut-quarry", quarry),
    "hut-chickencoop": ("hut-chickencoop", chicken_coop),
    "hut-piggery": ("hut-piggery", piggery),
    "hut-shepherd": ("hut-shepherd", shepherd),
    "hut-goatherd": ("hut-goatherd", goatherd),
    "hut-herdsman": ("hut-herdsman", herdsman),
    "hut-apiary": ("hut-apiary", apiary),
    "hut-composter": ("hut-composter", composter),
    "hut-guardtower": ("hut-guardtower", guard_tower),
    "hut-barracks": ("hut-barracks", barracks),
    "hut-healer": ("hut-healer", healer),
    "hut-church": ("hut-church", church),
    "hut-graveyard": ("hut-graveyard", graveyard),
    "hut-school": ("hut-school", school),
    "hut-archive": ("hut-archive", archive),
    "hut-tavern": ("hut-tavern", tavern),
    "hut-market": ("hut-market", market),
    "hut-mint": ("hut-mint", mint),
    "hut-explorer": ("hut-explorer", explorer),
    "hut-boardinghouse": ("hut-boardinghouse", boarding_house),
    "workstation-courier": ("workstation-courier", courier_station),
    "workstation-healer": ("workstation-healer", healer_station),
}


def used_keys(elements):
    keys = set()
    for el in elements:
        for f in el["faces"].values():
            keys.add(f["texture"].lstrip("#"))
        keys |= used_keys(el.get("children", []))
    return keys


def set_blocktype_textures(blocktype, textures):
    set_textures(os.path.join(BLOCKTYPES, blocktype + ".json"), textures)


def set_textures(path, textures):
    """Swaps a block or item type's top-level "textures" for these, keeping the rest of the file (and its comments)."""
    text = open(path, encoding="utf-8").read()
    m = re.search(r'\n[ \t]"textures": \{', text)   # one level in: the type's own textures
    if not m:
        raise SystemExit(f"{path}: no top-level textures block")
    depth, i = 0, m.end() - 1
    while True:
        depth += {"{": 1, "}": -1}.get(text[i], 0)
        if depth == 0:
            break
        i += 1
    end = i + 1
    while text[end] in " \t":
        end += 1
    if text[end] == ",":
        end += 1
    lines = ",\n".join(f'\t\t"{k}": {{ "base": "{v}" }}' for k, v in sorted(textures.items()))
    new = f'\n\t"textures": {{\n{lines}\n\t}},'
    open(path, "w", encoding="utf-8").write(text[:m.start()] + new + text[end:])


def write(name):
    blocktype, fn = SCENES[name]
    elements = fn()
    keys = used_keys(elements)
    textures = {k: T[k] for k in sorted(keys)}
    shape = {"textureWidth": 16, "textureHeight": 16, "textures": textures, "elements": elements}
    with open(os.path.join(SHAPES, name + ".json"), "w") as fh:
        json.dump(shape, fh, indent="\t")
    set_blocktype_textures(blocktype, textures)
    print("wrote", name)


if __name__ == "__main__":
    make_scene_textures()
    for n in (sys.argv[1:] or SCENES):
        write(n)
