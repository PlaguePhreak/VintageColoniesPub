"""
Markers, graves and the two bodies settlers carry (0.225.0, design doc 8P4YdoDaViZh7DS3udEY4v, PlaguePhreak 2026-12-07).

- Field marker: a scarecrow two blocks tall on a pole, with a square hay bale head, a leather jacket and a straw
  hat (PlaguePhreak 05:45 + 05:47).
- Grave plot, wooden grave marker, headstone: the head of the grave is north, as before (the block turns with
  the plot).
- Waypoints and the Courier drop-off stay plain cubes (builds bury waypoints in the ground), with new textures: a
  marker post with a coloured cloth band, and a cloth top with a symbol for each kind.
- Shrouded body: the item the Undertaker carries. (Our carcass item is gone: the Butcher only works with the Butchering
  mod, whose own dead animal settlers carry. PlaguePhreak 2026-12-07 06:42.)

Writes the shapes and textures and puts the same textures in each block or item type.
Usage: python3 tools/models/marker_models.py      (needs VS_ASSETS, see render_shape.py, for the source textures)
"""
import json, os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from hut_scenes import B, T, used_keys, set_textures, save, REPO  # noqa: E402
from item_models import game_tex, recolour  # noqa: E402
import numpy as np  # noqa: E402

SHAPES = os.path.join(REPO, "assets", "createacolony", "shapes")
TYPES = os.path.join(REPO, "assets", "createacolony")

TX = {**T,
      "straw": "createacolony:block/scenes/straw",
      "aged": "game:block/wood/debarked/aged",
      "linenwhite": "game:block/cloth/linen/white"}

# ---------------------------------------------------------------- field marker

def scarecrow():
    # Two blocks tall (32). The pole carries a crossbar; the jacket hangs on it, hay hands stick out of the
    # sleeves, a hay bale head on top with a stitched face, and a straw hat with a red band, tipped a little.
    hat = ((8, 28.6, 8), 0, 0, 6)
    mouth_stitches = [B(f"Stitch{i}", (x, 23.1, 11.4), (x + 0.3, 24.3, 11.5), "black") for i, x in enumerate((6.4, 7.5, 8.6, 9.7))]
    straws = [B(f"Straw{i}", (x, y, z), (x + 0.6, 11.4, z + 0.6), "hay")
              for i, (x, y, z) in enumerate([(5.4, 9.6, 9.0), (6.8, 10.2, 9.3), (8.6, 9.2, 9.1), (10.0, 10.0, 8.8),
                                            (5.8, 10.4, 6.4), (9.6, 9.8, 6.6), (7.6, 10.6, 9.4)])]
    return [
        # pole in the ground, with two stones
        B("Pole", (7.2, 0, 7.2), (8.8, 27, 8.8), "aged"),
        B("StoneA", (5.2, 0, 7.6), (7.2, 1.2, 9.6), "cobble"),
        B("StoneB", (8.8, 0, 6.4), (10.6, 1.0, 8.2), "cobble"),
        B("Bar", (0.8, 19.6, 7.3), (15.2, 21.0, 8.7), "aged"),
        # leather jacket
        B("Jacket", (4.4, 12.4, 5.6), (11.6, 21.6, 10.4), "leather"),
        B("Collar", (5.0, 21.6, 6.0), (11.0, 22.6, 10.0), "leather"),
        B("Shirt", (7.0, 18.8, 10.4), (9.0, 21.6, 10.5), "burlap"),
        B("LapelL", (6.4, 18.4, 10.4), (7.0, 21.6, 10.6), "leather"),
        B("LapelR", (9.0, 18.4, 10.4), (9.6, 21.6, 10.6), "leather"),
        *[B(f"Button{i}", (7.6, y, 10.4), (8.4, y + 0.8, 10.75), "brass") for i, y in enumerate((14.8, 16.4))],
        B("Belt", (4.2, 13.0, 5.4), (11.8, 13.8, 10.6), "rope"),
        B("BeltKnot", (5.2, 12.2, 10.6), (6.2, 13.8, 10.9), "rope"),
        B("Patch", (9.4, 15.2, 10.4), (11.0, 17.4, 10.5), "burlapstitch"),
        B("SleeveL", (1.6, 18.4, 6.4), (4.4, 21.8, 9.6), "leather"),
        B("SleeveR", (11.6, 18.4, 6.4), (14.4, 21.8, 9.6), "leather"),
        B("CuffL", (1.4, 18.2, 6.2), (2.2, 22.0, 9.8), "leather"),
        B("CuffR", (13.8, 18.2, 6.2), (14.6, 22.0, 9.8), "leather"),
        B("ElbowPatch", (12.4, 21.8, 7.0), (13.8, 21.9, 9.0), "burlapstitch"),
        # hay hands and hay out of the bottom of the jacket
        B("HandL", (0.0, 18.0, 6.8), (1.4, 21.2, 9.2), {"*": "hay", "west": "haytop"}),
        B("HandR", (14.6, 18.0, 6.8), (16.0, 21.2, 9.2), {"*": "hay", "east": "haytop"}),
        B("TuftL", (0.3, 16.4, 7.4), (1.1, 18.0, 8.6), "hay"),
        B("TuftR", (14.9, 16.6, 7.2), (15.7, 18.0, 8.4), "hay"),
        B("Hem", (4.9, 11.2, 6.1), (11.1, 12.4, 9.9), {"*": "hay", "down": "haytop"}),
        *straws,
        # square hay bale head: twine round the sides, a charcoal face on the front
        B("Head", (4.6, 22.2, 4.6), (11.4, 28.6, 11.4), {"*": "hay", "up": "haytop", "down": "haytop"}),
        *[B(f"Twine{s}{i}", (x, 22.2, z), (x + 0.15, 28.6, z + 0.5), "brown")
          for s, x in (("W", 4.45), ("E", 11.4)) for i, z in enumerate((6.0, 9.5))],
        B("EyeL", (5.8, 25.4, 11.4), (7.0, 26.6, 11.5), "black"),
        B("EyeR", (9.0, 25.4, 11.4), (10.2, 26.6, 11.5), "black"),
        B("Mouth", (6.0, 23.55, 11.4), (10.4, 23.85, 11.48), "black"),
        *mouth_stitches,
        # straw hat with a red band, tipped to one side
        B("Brim", (2.4, 28.3, 2.4), (13.6, 28.9, 13.6), "straw", rot=hat),
        B("Crown", (5.0, 28.9, 5.0), (11.0, 31.4, 11.0), "straw", rot=hat),
        B("CrownTop", (5.5, 31.4, 5.5), (10.5, 32.0, 10.5), "straw", rot=hat),
        B("Band", (4.85, 28.9, 4.85), (11.15, 29.8, 11.15), "red", skip=("up", "down"), rot=hat),
    ]


# ---------------------------------------------------------------- graves (head of the grave = north, z 0)

def flower(name, x, z, h, petals, y=0.0):
    return [B(name + "Stem", (x, y, z), (x + 0.3, y + h, z + 0.3), "leaf"),
            B(name + "Leaf", (x - 0.5, y + h * 0.35, z), (x + 0.1, y + h * 0.35 + 0.3, z + 0.3), "leaf"),
            B(name + "Bloom", (x - 0.45, y + h, z - 0.45), (x + 0.75, y + h + 0.9, z + 0.75), petals),
            B(name + "Heart", (x - 0.05, y + h + 0.9, z - 0.05), (x + 0.35, y + h + 1.0, z + 0.35), "yellow")]


def mound():
    return [B("Mound", (3.0, 0, 3.8), (13.0, 1.2, 15.0), "earth"),
            B("MoundMid", (3.8, 1.2, 4.6), (12.2, 2.1, 14.2), "earth"),
            B("MoundTop", (4.8, 2.1, 5.6), (11.2, 2.6, 13.2), "earth"),
            B("Grass1", (3.2, 1.2, 12.4), (4.0, 1.9, 13.0), "leaf"), B("Grass2", (11.8, 1.2, 6.0), (12.6, 1.8, 6.6), "leaf"),
            B("Grass3", (12.2, 1.2, 13.4), (12.8, 1.7, 14.0), "leaf")]


def graveplot():
    # A plot not yet dug: turned earth roped off between four stakes, a taller stake with a white flag at the head.
    sx, sz = (1.0, 14.1), (0.6, 14.5)
    stakes = [B(f"Stake{i}", (x, 0, z), (x + 0.9, 3.4, z + 0.9), "aged") for i, (x, z) in enumerate((a, b) for a in sx for b in sz)]
    return [
        B("Earth", (1.8, 0, 1.6), (14.2, 0.5, 14.4), "earth"),
        B("Clod1", (4.0, 0.5, 9.0), (5.4, 0.9, 10.2), "earth"), B("Clod2", (10.2, 0.5, 4.4), (11.4, 0.8, 5.4), "earth"),
        *stakes,
        B("RopeN", (1.9, 2.4, 0.85), (14.1, 2.8, 1.25), "rope"), B("RopeS", (1.9, 2.4, 14.75), (14.1, 2.8, 15.15), "rope"),
        B("RopeW", (1.25, 2.4, 1.5), (1.65, 2.8, 14.5), "rope"), B("RopeE", (14.35, 2.4, 1.5), (14.75, 2.8, 14.5), "rope"),
        B("HeadStake", (7.3, 0, 0.4), (8.7, 8.4, 1.8), "aged"),
        B("HeadTop", (7.5, 8.4, 0.6), (8.5, 8.9, 1.6), "aged"),
        B("Flag", (8.7, 5.4, 1.0), (12.4, 8.0, 1.2), "white"),
        B("FlagTie", (8.6, 7.4, 0.9), (8.9, 8.1, 1.3), "rope"),
    ]


def gravemarker_wood():
    # A weathered wooden cross with a name board, lashed with rope, over a mound with a few flowers.
    return [
        *mound(),
        B("Post", (7.1, 0, 1.6), (8.9, 15.0, 3.0), "aged"),
        B("Bar", (3.8, 10.0, 1.6), (12.2, 11.6, 3.0), "aged"),
        B("LashA", (6.9, 9.6, 1.4), (9.1, 10.0, 3.2), "rope"), B("LashB", (6.9, 11.6, 1.4), (9.1, 12.0, 3.2), "rope"),
        B("Board", (5.9, 6.2, 3.0), (10.1, 9.2, 3.3), "oak"),
        B("Name", (6.5, 8.0, 3.3), (9.5, 8.3, 3.35), "black"), B("Dates", (6.9, 7.0, 3.3), (9.1, 7.3, 3.35), "black"),
        B("Nail1", (6.2, 8.6, 3.3), (6.6, 9.0, 3.45), "iron"), B("Nail2", (9.4, 8.6, 3.3), (9.8, 9.0, 3.45), "iron"),
        *flower("FlowerA", 6.0, 5.2, 2.2, "white", y=2.6), *flower("FlowerB", 9.6, 5.8, 1.8, "red", y=2.6),
        *flower("FlowerC", 7.8, 6.8, 2.6, "blue", y=2.6),
    ]


def gravemarker_stone():
    # A polished headstone with a rounded top on a plinth, a carved cross and name, a mound with flowers.
    return [
        *mound(),
        B("Plinth", (2.6, 0, 0.6), (13.4, 1.2, 4.0), "cobble"),
        B("Stone", (3.6, 1.2, 1.4), (12.4, 11.4, 3.2), "polished"),
        B("Round1", (4.4, 11.4, 1.4), (11.6, 12.5, 3.2), "polished"),
        B("Round2", (5.6, 12.5, 1.4), (10.4, 13.3, 3.2), "polished"),
        B("Round3", (6.8, 13.3, 1.4), (9.2, 13.7, 3.2), "polished"),
        B("CrossUp", (7.6, 6.4, 3.2), (8.4, 11.6, 3.25), "slate"), B("CrossBar", (6.3, 9.4, 3.2), (9.7, 10.2, 3.25), "slate"),
        B("Name", (5.0, 4.4, 3.2), (11.0, 4.8, 3.25), "slate"), B("Dates", (5.8, 3.2, 3.2), (10.2, 3.6, 3.25), "slate"),
        B("Moss", (3.4, 1.2, 3.2), (5.2, 2.0, 3.4), "leaf"),
        *flower("FlowerA", 5.4, 4.6, 1.8, "yellow", y=1.2), *flower("FlowerB", 10.4, 4.8, 2.0, "white", y=1.2),
        *flower("FlowerC", 8.0, 6.2, 2.4, "red", y=2.6),
    ]


# ---------------------------------------------------------------- bodies

def shrouded_body():
    # A body wrapped in a linen shroud, gathered and tied at the head and the feet, rope at the knees and waist.
    return [
        B("Feet", (1.0, 0, 6.2), (3.8, 2.2, 9.8), "linen"),
        B("Legs", (3.6, 0, 5.6), (8.4, 2.8, 10.4), "linen"),
        B("Body", (8.2, 0, 4.8), (12.6, 3.4, 11.2), "linen"),
        B("Shoulders", (11.2, 0, 4.6), (12.4, 3.2, 11.4), "linen"),
        B("Head", (12.8, 0.2, 6.0), (15.2, 3.0, 10.0), "linen"),
        B("Crown", (13.2, 0.4, 6.4), (15.6, 2.6, 9.6), "linen"),
        B("TieHead", (15.5, 0.8, 7.3), (16.0, 2.2, 8.7), "linen"),
        B("TieFeet", (0.3, 0.4, 7.2), (1.0, 1.8, 8.8), "linen"),
        B("RopeHead", (15.4, 0.6, 7.1), (15.7, 2.4, 8.9), "rope"),
        B("RopeFeet", (0.8, 0.2, 7.0), (1.2, 2.0, 9.0), "rope"),
        B("RopeAnkles", (2.0, -0.1, 6.1), (2.6, 2.3, 9.9), "rope"),
        B("RopeKnees", (5.6, -0.1, 5.5), (6.2, 2.9, 10.5), "rope"),
        B("RopeWaist", (9.4, -0.1, 4.7), (10.0, 3.5, 11.3), "rope"),
        B("RopeNeck", (12.5, -0.1, 5.8), (13.0, 3.1, 10.2), "rope"),
    ]


# ---------------------------------------------------------------- waypoint and drop-off cube textures

SYMBOLS = {
    "mine": """
..########..
.##......##.
##...##...##
.....##.....
.....##.....
.....##.....
.....##.....
.....##.....
.....##.....
.....##.....
.....##.....
............""",
    "quarry": """
............
....###.....
....###.....
....###.....
............
..###.###...
..###.###...
..###.###...
............
###.###.###.
###.###.###.
###.###.###.""",
    "front": """
....####....
..##....##..
..#..#...#..
..#..#...#..
..#..#...#..
..#..#.#.#..
..#..#...#..
..#..#...#..
..#..#...#..
..#..#...#..
.##########.
............""",
    "ground": """
............
............
.#..#..#..#.
.##.##.##.##
############
############
............
#.#.#.#.#.#.
............
.#.#.#.#.#.#
............
#.#.#.#.#.#.""",
    "kiln": """
...######...
....####....
..########..
.##########.
.##########.
..########..
...######...
............
..#..##..#..
.###.##.###.
.##########.
############""",
    "garden": """
............
.###....###.
#####..#####
.#####.#####
..#####.###.
....######..
.....##.....
.....##.....
.....##.....
...######...
..########..
............""",
    "beehive": """
....####....
..########..
............
.##########.
.##########.
............
############
############
............
#####..#####
#####..#####
############""",
    "charcoalpit": """
.....#......
.....##.....
....###.....
....####..#.
...#####.##.
..#########.
..####.####.
.####...###.
.###.....##.
.###.....##.
..##.....#..
...#######..""",
    "dropoff": """
....####....
....####....
....####....
....####....
.##########.
..########..
...######...
....####....
#....##....#
#..........#
############
............""",
}

# kind: (cloth texture, symbol colour); the cloth colours are the old marker colours, so they still read the same
KINDS = {
    "mine": ("block/cloth/linen/black", (214, 208, 196)),
    "quarry": ("block/cloth/linen/red", (238, 228, 210)),
    "front": ("block/cloth/linen/white", (74, 52, 36)),
    "ground": ("block/cloth/linen/blue", (238, 232, 212)),
    "kiln": ("block/cloth/linen/brown", (240, 150, 60)),
    "garden": ("block/cloth/linen/green", (238, 232, 200)),
    "beehive": ("block/cloth/linen/yellow", (96, 62, 22)),
    "charcoalpit": ("block/coal/charcoal", (244, 140, 40)),
    "dropoff": ("block/cloth/linen/blue", (238, 232, 212)),
}


def symbol_mask(kind):
    rows = [r for r in SYMBOLS[kind].strip("\n").split("\n")]
    m = np.array([[c == "#" for c in r] for r in rows])
    return np.kron(m, np.ones((2, 2), bool))   # 12x12 drawn at 2x: 24x24


def marker_top(kind, frame="block/wood/debarked/aged"):
    cloth_path, ink = KINDS[kind]
    wood = game_tex(frame)
    img = wood.copy()
    img[..., :3] *= 0.78                                        # end grain of the post: a little darker
    cloth = game_tex(cloth_path)
    img[3:29, 3:29] = cloth[3:29, 3:29]
    img[3:29, 3, :3] *= 0.7; img[3:29, 28, :3] *= 0.7; img[3, 3:29, :3] *= 0.7; img[28, 3:29, :3] *= 0.7  # hem
    for p in ((1, 1), (1, 29), (29, 1), (29, 29)):              # four nails in the corners
        img[p[0]:p[0] + 2, p[1]:p[1] + 2, :3] = np.array([70, 70, 74]) / 255
    m = np.zeros((32, 32), bool); m[4:28, 4:28] = symbol_mask(kind)
    lum = cloth[..., :3] @ np.array([0.3, 0.59, 0.11])
    grain = 0.88 + 0.35 * (lum - lum[3:29, 3:29].mean())
    shadow = np.zeros_like(m); shadow[1:, 1:] = m[:-1, :-1]; shadow &= ~m
    img[shadow, :3] *= 0.72                                     # a thin shadow under the paint
    img[m, :3] = np.clip(np.array(ink) / 255 * grain[m][:, None], 0, 1)
    img[..., 3] = 1
    return img


def marker_side(kind, base="block/wood/debarked/aged"):
    cloth_path, _ = KINDS[kind]
    img = game_tex(base).copy()
    cloth = game_tex(cloth_path)
    img[5:12] = cloth[5:12]                                     # a cloth band round the top of the post
    img[4, :, :3] *= 0.6; img[12, :, :3] *= 0.6
    img[7:9, 14:16, :3] = np.array([70, 70, 74]) / 255         # a nail through the band
    img[..., 3] = 1
    return img


def make_textures():
    straw = recolour(game_tex("block/hay/normal-top"), (176, 140, 70), (238, 214, 140), 1.1)
    yy, xx = np.mgrid[0:32, 0:32]
    straw[(yy % 4 == 0) & ((xx // 4 + yy // 4) % 2 == 0), :3] *= 0.8      # woven rows
    straw[(xx % 4 == 0) & ((xx // 4 + yy // 4) % 2 == 1), :3] *= 0.8
    save(straw, "block/scenes/straw")
    for kind in SYMBOLS:
        if kind == "dropoff":
            save(marker_top(kind, frame="block/wood/planks/aged1"), "block/markers/dropoff-top")
            save(marker_side(kind, base="block/wood/planks/aged1"), "block/markers/dropoff-side")
        else:
            save(marker_top(kind), f"block/markers/waypoint-{kind}-top")
            save(marker_side(kind), f"block/markers/waypoint-{kind}-side")
    print("wrote marker textures")


def set_cube_textures():
    """The waypoint and drop-off stay cubes: only their texture lines change."""
    path = os.path.join(TYPES, "blocktypes", "waypoint.json")
    text = open(path, encoding="utf-8").read()
    start = text.index('\t"texturesByType": {')
    end = text.index("\n\t},", start) + 4
    lines = ",\n".join(
        f'\t\t"*-{k}": {{ "all": {{ "base": "createacolony:block/markers/waypoint-{k}-side" }}, '
        f'"up": {{ "base": "createacolony:block/markers/waypoint-{k}-top" }}, "down": {{ "base": "game:block/wood/debarked/aged" }} }}'
        for k in SYMBOLS if k != "dropoff")
    text = text[:start] + '\t"texturesByType": {\n' + lines + "\n\t}," + text[end:]
    open(path, "w", encoding="utf-8").write(text)
    set_textures(os.path.join(TYPES, "blocktypes", "dropoff.json"), {
        "all": "createacolony:block/markers/dropoff-side", "up": "createacolony:block/markers/dropoff-top",
        "down": "game:block/wood/planks/aged1"})


# ---------------------------------------------------------------- writing

MODELS = {  # shape: (type file, model, extra texture names for this type only)
    "block/fieldmarker": ("blocktypes/fieldmarker", scarecrow, {}),
    "block/graveplot": ("blocktypes/graveplot", graveplot, {}),
    "block/gravemarker-wood": ("blocktypes/gravemarker", gravemarker_wood, {}),
    "block/gravemarker-stone": ("blocktypes/gravemarker", gravemarker_stone, {}),
    "item/shroudedbody": ("itemtypes/shroudedbody", shrouded_body, {"linen": TX["linenwhite"]}),
}


def write_all():
    by_type = {}
    for shape, (typefile, fn, extra) in MODELS.items():
        elements = fn()
        names = {**TX, **extra}
        textures = {k: names[k] for k in sorted(used_keys(elements))}
        with open(os.path.join(SHAPES, shape + ".json"), "w") as fh:
            json.dump({"textureWidth": 16, "textureHeight": 16, "textures": textures, "elements": elements}, fh, indent="\t")
        by_type.setdefault(typefile, {}).update(textures)   # the two grave markers share one block type
        print("wrote", shape)
    for typefile, textures in by_type.items():
        set_textures(os.path.join(TYPES, typefile + ".json"), textures)


if __name__ == "__main__":
    make_textures()
    set_cube_textures()
    write_all()
