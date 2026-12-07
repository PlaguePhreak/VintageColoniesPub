"""
Writes the models (shapes) and textures of the items you hold: Colony Ledger, Requests Book, Field Notes, Builder's
Wand, Guard Scepter and Rally Banner (0.225.0, design doc 8P4YdoDaViZh7DS3udEY4v, approved by PlaguePhreak 2026-12-07).

Textures are 32x32 like the game's. New textures are made from the game's own ones (leather, linen) recoloured and
given details, so they keep the game's grain; plain parts (wood, metal, rope) use the game's textures directly.

Usage: python3 tools/models/item_models.py   (needs VS_ASSETS, see render_shape.py, for the source textures)
Then:  python3 tools/models/render_shape.py /tmp/items.png assets/createacolony/shapes/item/<name>.json ...
"""
import json, os, sys
import numpy as np
from PIL import Image

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SHAPES = os.path.join(REPO, "assets", "createacolony", "shapes", "item")
TEXTURES = os.path.join(REPO, "assets", "createacolony", "textures", "item")
VS_ASSETS = os.environ.get("VS_ASSETS", "/mnt/user-data/uploads/assets/survival")

# ---------------------------------------------------------------- shapes

FACE_AXES = {  # which two axes a face shows: (u axis, v axis)
    "north": (0, 1), "south": (0, 1), "east": (2, 1), "west": (2, 1), "up": (0, 2), "down": (0, 2)}


def span(lo, hi):
    """A UV range for a box side from lo to hi, kept inside the texture (0-16): a UV past the edge would show a
    neighbouring texture of the game's atlas. Longer than a block: the whole texture, stretched."""
    size = hi - lo
    if size >= 16:
        return 0, 16
    a = lo % 16
    if a + size > 16:
        a = 16 - size
    return round(a, 3), round(a + size, 3)


def box(name, f, t, tex, faces=None, uv=None, rot=None, children=None, skip=()):
    """A box from f to t (16 units = one block). tex: one texture key, or a dict face -> key.
    UVs follow the box's own position, so texels line up across boxes like a block texture.
    uv: dict face -> [u1, v1, u2, v2] to override. rot: (origin, x, y, z) rotation."""
    el = {"name": name, "from": list(f), "to": list(t), "faces": {}}
    for face, (a, b) in FACE_AXES.items():
        if face in skip:
            continue
        key = tex.get(face, tex.get("*")) if isinstance(tex, dict) else tex
        if key is None:
            continue
        if uv and face in uv:
            u = uv[face]
        else:
            lo_a, hi_a = sorted((f[a], t[a])); lo_b, hi_b = sorted((f[b], t[b]))
            if b == 1:  # vertical faces: v runs down from the top
                lo_b, hi_b = 16 - hi_b, 16 - lo_b
            u = [*span(lo_a, hi_a), *span(lo_b, hi_b)]
            u = [u[0], u[2], u[1], u[3]]
        el["faces"][face] = {"texture": "#" + key, "uv": u}
    if rot:
        o, rx, ry, rz = rot
        el["rotationOrigin"] = list(o)
        if rx: el["rotationX"] = rx
        if ry: el["rotationY"] = ry
        if rz: el["rotationZ"] = rz
    if children:
        el["children"] = children
    return el


def write_shape(name, textures, elements):
    shape = {"textureWidth": 16, "textureHeight": 16, "textures": textures, "elements": elements}
    path = os.path.join(SHAPES, name + ".json")
    with open(path, "w") as fh:
        json.dump(shape, fh, indent="\t")
    return path


def book(name, x1, x2, z1, z2, h, cover_tex, extras=()):
    """A closed book lying flat, spine on the west (x1) side. Covers 0.5 thick, pages inset 0.5."""
    c = 0.5
    els = [
        box("CoverBottom", (x1, 0, z1), (x2, c, z2), {"*": "cover", "down": "coverback"}),
        box("Pages", (x1 + 0.3, c, z1 + 0.5), (x2 - 0.5, h - c, z2 - 0.5),
            {"north": "pages", "south": "pages", "east": "pages", "west": "pages"},
            uv={"north": [0, 4, 16, 6], "south": [0, 4, 16, 6], "east": [0, 4, 16, 6], "west": [0, 4, 16, 6]}),
        box("CoverTop", (x1, h - c, z1), (x2, h, z2), {"*": "cover", "up": "coverfront"},
            uv={"up": [0, 0, 16, 16]}),
        box("Spine", (x1 - 0.5, 0, z1), (x1, h, z2), "cover",
            uv={"west": [0, 6, 16, 10], "north": [0, 0, 1, 6], "south": [0, 0, 1, 6], "up": [0, 0, 1, 16], "down": [0, 0, 1, 16]}),
    ]
    els += list(extras)
    return els


def make_shapes():
    out = []
    # Colony Ledger: thick red leather ledger, brass corners and a brass clasp, raised bands on the spine.
    x1, x2, z1, z2, h = 3, 13, 1.5, 14.5, 3.5
    extras = []
    for i, (cx, cz) in enumerate([(x2 - 1.5, z1), (x2 - 1.5, z2 - 1.5)]):
        extras.append(box(f"CornerTop{i}", (cx, h - 0.1, cz - 0.1), (cx + 1.7, h + 0.15, cz + 1.6), "metal"))
        extras.append(box(f"CornerBottom{i}", (cx, -0.15, cz - 0.1), (cx + 1.7, 0.1, cz + 1.6), "metal"))
    for i, z in enumerate((4, 7.5, 11)):
        extras.append(box(f"Band{i}", (x1 - 0.8, -0.1, z), (x1 - 0.3, h + 0.1, z + 1), "cover",
                          uv={"west": [0, 10, 2, 16]}))
    extras.append(box("Strap", (x2 - 1.5, h, 7.2), (x2 + 0.3, h + 0.2, 8.8), "strap"))
    extras.append(box("StrapDown", (x2 + 0.1, 0.4, 7.2), (x2 + 0.4, h + 0.2, 8.8), "strap"))
    extras.append(box("Clasp", (x2 + 0.2, 1.2, 7.5), (x2 + 0.6, 2.4, 8.5), "metal"))
    out.append(write_shape("colonyledger", {
        "cover": "createacolony:item/books/ledger-cover", "coverfront": "createacolony:item/books/ledger-front",
        "coverback": "createacolony:item/books/ledger-cover", "pages": "createacolony:item/books/pages",
        "metal": "game:block/metal/ingot/brass", "strap": "game:block/leather/plain"},
        book("ledger", x1, x2, z1, z2, h, "cover", extras)))

    # Requests Book: thinner blue book with request slips sticking out and a red ribbon.
    x1, x2, z1, z2, h = 3.5, 12.5, 2, 14, 2.5
    extras = [
        box("Slip0", (x2 - 0.5, 1.0, 3.5), (x2 + 1.2, 1.15, 5.5), "paper"),
        box("Slip1", (x2 - 0.5, 1.4, 8), (x2 + 0.8, 1.55, 9.5), "paper"),
        box("Slip2", (x2 - 0.5, 1.8, 11), (x2 + 1.4, 1.95, 12.6), "paper"),
        box("Ribbon", (6, 1.2, z2 - 0.5), (6.8, 1.35, z2 + 1.8), "ribbon"),
        box("RibbonEnd", (6, 0.3, z2 + 1.5), (6.8, 1.3, z2 + 1.8), "ribbon"),
    ]
    out.append(write_shape("requestsbook", {
        "cover": "createacolony:item/books/requests-cover", "coverfront": "createacolony:item/books/requests-front",
        "coverback": "createacolony:item/books/requests-cover", "pages": "createacolony:item/books/pages",
        "paper": "game:block/cloth/linen/white", "ribbon": "game:block/cloth/linen/red"},
        book("requests", x1, x2, z1, z2, h, "cover", extras)))

    # Field Notes: small worn brown notebook tied with twine, a charcoal stick tucked under the twine.
    x1, x2, z1, z2, h = 4, 12, 3, 13, 2
    extras = [
        box("TwineTop", (x1 - 0.6, h, 7.6), (x2 + 0.1, h + 0.15, 8.4), "twine"),
        box("TwineBottom", (x1 - 0.6, -0.15, 7.6), (x2 + 0.1, 0, 8.4), "twine"),
        box("TwineEnd", (x2, -0.15, 7.6), (x2 + 0.15, h + 0.15, 8.4), "twine"),
        box("TwineKnot", (x2 - 0.2, h, 7.3), (x2 + 0.6, h + 0.4, 8.7), "twine"),
        box("Charcoal", (5, h + 0.15, 9.5), (11.5, h + 0.75, 10.1), "charcoal", rot=((8, h, 9.8), 0, 12, 0)),
    ]
    out.append(write_shape("fieldnotes", {
        "cover": "createacolony:item/books/notes-cover", "coverfront": "createacolony:item/books/notes-front",
        "coverback": "createacolony:item/books/notes-cover", "pages": "createacolony:item/books/pages",
        "twine": "game:block/cloth/reedrope", "charcoal": "game:block/coal/charcoal"},
        book("notes", x1, x2, z1, z2, h, "cover", extras)))

    # Builder's Wand: a wooden rod with a leather grip, brass fittings, a brass builder's square (marked like a
    # ruler) on top, and a little plumb bob hanging from the collar.
    out.append(write_shape("builderswand", {
        "wood": "game:block/wood/debarked/aged", "brass": "game:block/metal/ingot/brass",
        "copper": "game:block/metal/ingot/copper", "iron": "game:block/metal/ingot/iron", "grip": "game:block/leather/plain", "string": "game:block/cloth/reedrope"}, [
        box("Pommel", (7.2, 0, 7.2), (8.8, 1, 8.8), "brass"),
        box("Shaft", (7.5, 1, 7.5), (8.5, 12, 8.5), "wood"),
        box("Grip", (7.3, 2, 7.3), (8.7, 6, 8.7), "grip"),
        box("BandLow", (7.3, 6, 7.3), (8.7, 6.5, 8.7), "brass"),
        box("Collar", (7.2, 11.5, 7.2), (8.8, 12.5, 8.8), "brass"),
        box("Seat", (7.4, 12.5, 7.4), (8.6, 13.3, 8.6), "brass"),
        box("SquareUp", (7.3, 13.3, 7.8), (8.7, 17.8, 8.2), "brass"),
        box("SquareArm", (8.7, 16.4, 7.8), (12.2, 17.8, 8.2), "brass"),
        *[box(f"MarkUp{i}", (8.1, y, 7.7), (8.7, y + 0.2, 8.3), "iron") for i, y in enumerate((14.0, 14.8, 15.6))],
        *[box(f"MarkArm{i}", (x, 16.4, 7.7), (x + 0.2, 17.0, 8.3), "iron") for i, x in enumerate((9.6, 10.4, 11.2))],
        box("String", (8.7, 9.6, 7.9), (8.9, 11.6, 8.1), "string"),
        box("Bob", (8.4, 8.6, 7.6), (9.2, 9.6, 8.4), "copper"),
        box("BobTip", (8.65, 8.1, 7.85), (8.95, 8.6, 8.15), "copper"),
    ]))

    # Guard Scepter: dark rod with a red wrapped grip, iron bands and a flanged iron head with a gold knob.
    flanges = []
    for i, ang in enumerate((0, 45, 90, 135)):
        flanges.append(box(f"Flange{i}", (6, 12.6, 7.8), (10, 15.4, 8.2), "iron", rot=((8, 14, 8), 0, ang, 0)))
    out.append(write_shape("guardscepter", {
        "wood": "game:block/wood/planks/aged1", "iron": "game:block/metal/ingot/iron",
        "gold": "game:block/metal/ingot/gold", "grip": "game:block/cloth/linen/red"}, [
        box("Pommel", (7.2, 0, 7.2), (8.8, 1.2, 8.8), "iron"),
        box("Shaft", (7.5, 1, 7.5), (8.5, 12.5, 8.5), "wood"),
        box("Grip", (7.3, 1.8, 7.3), (8.7, 6.2, 8.7), "grip"),
        box("Band1", (7.25, 6.2, 7.25), (8.75, 6.8, 8.75), "iron"),
        box("Band2", (7.25, 10.8, 7.25), (8.75, 11.4, 8.75), "iron"),
        box("Neck", (7.2, 12, 7.2), (8.8, 12.8, 8.8), "iron"),
        box("Head", (7.1, 12.6, 7.1), (8.9, 15.4, 8.9), "iron"),
        *flanges,
        box("Cap", (7.3, 15.4, 7.3), (8.7, 16, 8.7), "gold"),
        box("Knob", (7.6, 16, 7.6), (8.4, 16.8, 8.4), "gold"),
    ]))

    # Rally Banner: pole with an iron spear tip, crossbar, a swallow-tailed colony banner tied on with rope.
    out.append(write_shape("rallybanner", {
        "pole": "game:block/wood/debarked/aged", "iron": "game:block/metal/ingot/iron",
        "brass": "game:block/metal/ingot/brass", "rope": "game:block/cloth/reedrope",
        "banner": "createacolony:item/rallybanner/banner", "cloth": "createacolony:item/rallybanner/cloth"}, [
        box("Pole", (7.5, 0, 7.5), (8.5, 16, 8.5), "pole"),
        box("Butt", (7.3, 0, 7.3), (8.7, 0.8, 8.7), "iron"),
        box("Socket", (7.3, 15.6, 7.3), (8.7, 16.6, 8.7), "iron"),
        box("Tip", (7.6, 16.6, 7.6), (8.4, 18.4, 8.4), "iron"),
        box("TipPoint", (7.8, 18.4, 7.8), (8.2, 19.2, 8.2), "iron"),
        box("Bar", (8.5, 14.6, 7.6), (15.6, 15.4, 8.4), "pole"),
        box("BarCap", (15.6, 14.5, 7.5), (16.1, 15.5, 8.5), "brass"),
        box("Banner", (8.8, 6.5, 7.85), (15.2, 14.6, 8.15), {"north": "banner", "south": "banner", "*": "cloth"},
            uv={"north": [16, 0, 0, 16], "south": [0, 0, 16, 16]}),
        box("TailLeft", (8.8, 4.5, 7.85), (11.6, 6.5, 8.15), "cloth"),
        box("TailRight", (12.4, 4.5, 7.85), (15.2, 6.5, 8.15), "cloth"),
        box("Tie1", (9.2, 14.3, 7.7), (9.8, 15.6, 8.3), "rope"),
        box("Tie2", (12, 14.3, 7.7), (12.6, 15.6, 8.3), "rope"),
        box("Tie3", (14.4, 14.3, 7.7), (15, 15.6, 8.3), "rope"),
    ]))
    return out


# ---------------------------------------------------------------- textures

def game_tex(path):
    return np.asarray(Image.open(os.path.join(VS_ASSETS, "textures", path + ".png")).convert("RGBA")).astype(float) / 255


def recolour(src, dark, light, contrast=1.0):
    """Keeps the grain of a game texture, maps its brightness between two colours."""
    lum = src[..., :3] @ np.array([0.3, 0.59, 0.11])
    lo, hi = np.percentile(lum, 3), np.percentile(lum, 97)
    k = np.clip((lum - lo) / max(1e-3, hi - lo), 0, 1)
    k = np.clip(0.5 + (k - 0.5) * contrast, 0, 1)
    d = np.array(dark, float) / 255; l = np.array(light, float) / 255
    out = np.zeros_like(src)
    out[..., :3] = d + (l - d) * k[..., None]
    out[..., 3] = 1
    return out


def shade(img, mask, f):
    img[mask, :3] *= f


def save(img, rel):
    path = os.path.join(TEXTURES, rel + ".png")
    os.makedirs(os.path.dirname(path), exist_ok=True)
    Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(path)


def frame_mask(n, inset, width=1):
    m = np.zeros((n, n), bool)
    a, b = inset, n - 1 - inset
    for w in range(width):
        m[a + w, a:b + 1] = m[b - w, a:b + 1] = True
        m[a:b + 1, a + w] = m[a:b + 1, b - w] = True
    return m


def paint(img, pattern, origin, colour, light=None):
    """pattern: list of strings, '#' = colour, '+' = light colour."""
    y0, x0 = origin
    for dy, row in enumerate(pattern):
        for dx, ch in enumerate(row):
            if ch == "#":
                img[y0 + dy, x0 + dx, :3] = np.array(colour) / 255
            elif ch == "+" and light:
                img[y0 + dy, x0 + dx, :3] = np.array(light) / 255


GEAR = [  # the colony's mark: a small gear, as on the Town Hall banner
    "...##..##...",
    "...######...",
    ".##########.",
    ".####..####.",
    "####....####",
    "###..##..###",
    "###..##..###",
    "####....####",
    ".####..####.",
    ".##########.",
    "...######...",
    "...##..##...",
]

TOWER = [  # a small watch tower with a flag
    "......#.....",
    "......##....",
    "......###...",
    "......#.....",
    "..#.#.#.#.#.",
    "..#########.",
    "...#######..",
    "...##.####..",
    "...#######..",
    "...###.###..",
    "...###.###..",
    "...#######..",
    "..#########.",
]

SCROLL_MARK = [  # a scroll with lines, for the Requests Book
    ".##########.",
    "#+++++++++##",
    ".#+++++++#..",
    ".#+#####+#..",
    ".#+++++++#..",
    ".#+#####+#..",
    ".#+++++++#..",
    ".#+###+++#..",
    ".#+++++++#..",
    "##+++++++##.",
    "#+++++++++#.",
    ".##########.",
]

LEAF = [  # a leaf, for the Field Notes
    "........###.",
    "......####..",
    "....######..",
    "...###.###..",
    "..###.####..",
    "..##.####...",
    ".##.####....",
    ".#.####.....",
    ".#.###......",
    "#..##.......",
    "#...........",
]


def make_textures():
    leather = game_tex("block/leather/plain")
    linen = game_tex("block/cloth/linen/white")
    n = 32

    # Ledger: deep red leather, a tooled double line, a gold gear on the front.
    c = recolour(leather, (70, 18, 16), (150, 52, 40), 1.1)
    shade(c, frame_mask(n, 1), 0.7)
    save(c, "books/ledger-cover")
    f = c.copy()
    shade(f, frame_mask(n, 3), 0.65)
    shade(f, frame_mask(n, 5), 1.25)
    paint(f, GEAR, (10, 10), (214, 168, 62))
    save(f, "books/ledger-front")

    # Pages: cream paper edges with fine page lines.
    p = recolour(linen, (196, 182, 150), (232, 222, 196), 0.6)
    for y in range(0, n, 2):
        p[y, :, :3] *= 0.9
    p[:, ::7, :3] *= 0.96
    save(p, "books/pages")

    # Requests Book: blue cloth, a stitched border, a cream scroll mark.
    b = recolour(linen, (34, 56, 92), (78, 112, 152), 1.0)
    stitch = frame_mask(n, 2)
    stitch[::2, :] &= False
    b[stitch, :3] = np.array([200, 190, 160]) / 255
    save(b, "books/requests-cover")
    bf = b.copy()
    paint(bf, SCROLL_MARK, (10, 10), (120, 96, 60), (226, 214, 180))
    save(bf, "books/requests-front")

    # Field Notes: worn brown leather, scuffed edges, a pressed leaf.
    nb = recolour(leather, (62, 40, 22), (132, 94, 56), 1.0)
    edge = frame_mask(n, 0, 2)
    rng = np.random.default_rng(7)
    edge &= rng.random((n, n)) < 0.6
    shade(nb, edge, 1.25)
    save(nb, "books/notes-cover")
    nf = nb.copy()
    paint(nf, LEAF, (10, 10), (52, 34, 18))
    save(nf, "books/notes-front")

    # Rally Banner: red cloth, a dark border band, a gold watch tower.
    red = game_tex("block/cloth/linen/red")
    save(red.copy(), "rallybanner/cloth")
    bn = red.copy()
    border = frame_mask(n, 0, 3)
    shade(bn, border, 0.6)
    trim = frame_mask(n, 3)
    bn[trim, :3] = np.array([196, 150, 60]) / 255 * (0.85 + 0.15 * red[trim, :1])
    paint(bn, TOWER, (9, 10), (220, 176, 70))
    save(bn, "rallybanner/banner")


if __name__ == "__main__":
    make_textures()
    for p in make_shapes():
        print("wrote", os.path.relpath(p, REPO))
