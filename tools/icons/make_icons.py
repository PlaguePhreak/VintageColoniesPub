"""
Writes the Vintage Colonies map marker pictures to assets/createacolony/textures/icons/vcart/, one SVG each.
Every picture is drawn here from plain shapes (circles, ellipses, polygons and curves), made for this mod.

The pictures are white on a clear background: the game colours them when it draws a marker. The mod adds
letters in the corner at runtime (Map/MarkerSubjects.cs), so one picture serves many things: the ore picture
with "Cu" is copper, the paw with "B" a bear.

Usage: python3 tools/icons/make_icons.py [output folder]
"""
import math
import os
import sys

S = 64  # every picture is drawn in a 64 x 64 box


def fmt(v):
    s = f"{v:.2f}".rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s


class Shape:
    """One closed outline: a list of path commands in absolute coordinates."""

    def __init__(self):
        self.cmds = []

    def move(self, x, y):
        self.cmds.append(("M", [(x, y)]))
        return self

    def line(self, x, y):
        self.cmds.append(("L", [(x, y)]))
        return self

    def quad(self, cx, cy, x, y):
        self.cmds.append(("Q", [(cx, cy), (x, y)]))
        return self

    def cubic(self, c1x, c1y, c2x, c2y, x, y):
        self.cmds.append(("C", [(c1x, c1y), (c2x, c2y), (x, y)]))
        return self

    def close(self):
        self.cmds.append(("Z", []))
        return self

    def transform(self, f):
        out = Shape()
        out.cmds = [(c, [f(x, y) for x, y in pts]) for c, pts in self.cmds]
        return out

    def d(self):
        return " ".join(c + " ".join(fmt(x) + " " + fmt(y) for x, y in pts) for c, pts in self.cmds)


K = 0.5522847498  # how far cubic handles reach to draw a quarter circle


def ellipse(cx, cy, rx, ry, angle=0.0):
    s = Shape().move(cx + rx, cy)
    s.cubic(cx + rx, cy + ry * K, cx + rx * K, cy + ry, cx, cy + ry)
    s.cubic(cx - rx * K, cy + ry, cx - rx, cy + ry * K, cx - rx, cy)
    s.cubic(cx - rx, cy - ry * K, cx - rx * K, cy - ry, cx, cy - ry)
    s.cubic(cx + rx * K, cy - ry, cx + rx, cy - ry * K, cx + rx, cy)
    s.close()
    return rotate(s, angle, cx, cy) if angle else s


def circle(cx, cy, r):
    return ellipse(cx, cy, r, r)


def poly(*pts):
    s = Shape().move(*pts[0])
    for p in pts[1:]:
        s.line(*p)
    return s.close()


def rect(x, y, w, h):
    return poly((x, y), (x + w, y), (x + w, y + h), (x, y + h))


def rounded(x, y, w, h, r):
    s = Shape().move(x + r, y).line(x + w - r, y).quad(x + w, y, x + w, y + r).line(x + w, y + h - r)
    s.quad(x + w, y + h, x + w - r, y + h).line(x + r, y + h).quad(x, y + h, x, y + h - r).line(x, y + r)
    return s.quad(x, y, x + r, y).close()


def rotate(shape, degrees, cx, cy):
    a = math.radians(degrees)
    c, s = math.cos(a), math.sin(a)
    return shape.transform(lambda x, y: (cx + (x - cx) * c - (y - cy) * s, cy + (x - cx) * s + (y - cy) * c))


def leaf(x1, y1, x2, y2, width):
    """A pointed leaf from (x1, y1) to (x2, y2)."""
    mx, my = (x1 + x2) / 2, (y1 + y2) / 2
    dx, dy = x2 - x1, y2 - y1
    n = math.hypot(dx, dy) or 1
    nx, ny = -dy / n * width, dx / n * width
    return Shape().move(x1, y1).quad(mx + nx, my + ny, x2, y2).quad(mx - nx, my - ny, x1, y1).close()


def bar(x1, y1, x2, y2, width):
    """A straight bar of the given width from one point to another."""
    dx, dy = x2 - x1, y2 - y1
    n = math.hypot(dx, dy) or 1
    nx, ny = -dy / n * width / 2, dx / n * width / 2
    return poly((x1 + nx, y1 + ny), (x2 + nx, y2 + ny), (x2 - nx, y2 - ny), (x1 - nx, y1 - ny))


# ---- The pictures ------------------------------------------------------------------------------
# Each returns (filled shapes, holes). Holes are cut out of the shapes they sit on.

def ore():
    # A pickaxe, tilted.
    head = Shape().move(4, 26).quad(32, 0, 60, 26).line(57, 30).quad(32, 14, 7, 30).close()
    handle = rounded(29, 12, 6, 50, 2)
    collar = rounded(25, 11, 14, 10, 2)
    shapes = [rotate(head, -35, 32, 34), rotate(handle, -35, 32, 34), rotate(collar, -35, 32, 34)]
    return shapes, []


def crystal():
    big = poly((32, 4), (41, 14), (41, 48), (32, 58), (23, 48), (23, 14))
    left = poly((14, 22), (20, 28), (20, 50), (14, 56), (8, 50), (8, 28))
    right = poly((50, 18), (57, 25), (57, 50), (50, 57), (43, 50), (43, 25))
    shine = poly((28, 16), (31, 12), (31, 40), (28, 44))
    return [big, left, right], [shine]


def coal():
    lump = poly((10, 30), (20, 14), (38, 10), (54, 20), (58, 40), (46, 54), (24, 56), (8, 46))
    facets = [poly((22, 20), (34, 16), (28, 30)), poly((40, 24), (50, 30), (42, 40)), poly((18, 38), (30, 42), (22, 48))]
    return [lump], facets


def clay():
    # A clay pot with a rim.
    pot = Shape().move(22, 14).line(42, 14).line(40, 20).cubic(56, 26, 58, 48, 44, 58).line(20, 58)
    pot.cubic(6, 48, 8, 26, 24, 20).close()
    rim = rounded(18, 8, 28, 7, 3)
    band = Shape().move(15, 34).quad(32, 40, 49, 34).line(49.5, 38).quad(32, 44, 14.5, 38).close()
    return [pot, rim], [band]


def soil():
    # A heap of earth with a spade standing in it.
    mound = Shape().move(2, 60).quad(8, 38, 26, 38).quad(36, 38, 42, 46).quad(54, 44, 62, 60).close()
    spade = [rect(39.5, 8, 5, 22), rounded(35, 4, 14, 6, 2),
             Shape().move(34, 28).line(50, 28).line(50, 40).quad(42, 52, 34, 40).close()]
    spade = [rotate(p, 18, 42, 40) for p in spade]
    clods = [circle(14, 50, 2.5), circle(24, 46, 2), circle(22, 54, 2)]
    return [mound] + spade, clods


def trader():
    # A money bag.
    bag = Shape().move(24, 22).cubic(6, 30, 6, 58, 32, 58).cubic(58, 58, 58, 30, 40, 22).close()
    neck = rounded(24, 17, 16, 6, 2)
    top = Shape().move(22, 6).line(30, 12).line(34, 12).line(42, 6).line(38, 17).line(26, 17).close()
    # A coin on the bag: a cut-out ring with the coin left inside it.
    return [bag, neck, top, circle(32, 41, 6)], [circle(32, 41, 9)]


def animal():
    # A paw print.
    pad = Shape().move(32, 32).cubic(44, 32, 54, 48, 48, 54).cubic(42, 60, 36, 54, 32, 54)
    pad.cubic(28, 54, 22, 60, 16, 54).cubic(10, 48, 20, 32, 32, 32).close()
    toes = [ellipse(13, 32, 5.5, 7.5, -25), ellipse(24, 18, 6, 8, -8), ellipse(40, 18, 6, 8, 8), ellipse(51, 32, 5.5, 7.5, 25)]
    return [pad] + toes, []


def fish():
    body = Shape().move(6, 32).cubic(16, 14, 38, 14, 48, 32).cubic(38, 50, 16, 50, 6, 32).close()
    tail = poly((44, 32), (60, 18), (56, 32), (60, 46))
    eye = circle(16, 29, 2.8)
    gill = Shape().move(24, 22).quad(29, 32, 24, 42).line(22, 42).quad(26.5, 32, 22, 22).close()
    return [body, tail], [eye, gill]


def danger():
    # A skull.
    head = Shape().move(32, 6).cubic(48, 6, 56, 18, 56, 30).cubic(56, 38, 52, 42, 46, 44).line(46, 52)
    head.line(18, 52).line(18, 44).cubic(12, 42, 8, 38, 8, 30).cubic(8, 18, 16, 6, 32, 6).close()
    jaw = rounded(20, 50, 24, 10, 3)
    eyes = [ellipse(22, 30, 6, 7), ellipse(42, 30, 6, 7)]
    nose = poly((32, 36), (36, 43), (28, 43))
    teeth = [rect(26, 52, 2, 8), rect(31, 52, 2, 8), rect(36, 52, 2, 8)]
    return [head, jaw], eyes + [nose] + teeth


def ruins():
    base = rect(4, 54, 56, 6)
    col1 = poly((8, 54), (8, 18), (12, 14), (16, 20), (20, 16), (20, 54))
    col2 = poly((26, 54), (26, 30), (30, 26), (34, 32), (38, 28), (38, 54))
    col3 = poly((44, 54), (44, 8), (56, 8), (56, 54))
    cap = rect(42, 4, 16, 5)
    return [base, col1, col2, col3, cap], []


def spiral():
    # A portal: a ring with a four-pointed star inside.
    outer = circle(32, 32, 28)
    inner = circle(32, 32, 21)
    star = poly((32, 13), (36, 28), (51, 32), (36, 36), (32, 51), (28, 36), (13, 32), (28, 28))
    return [outer, star], [inner]


def mountain():
    big = poly((4, 58), (26, 14), (48, 58))
    small = poly((30, 58), (46, 28), (62, 58))
    snow = poly((21.5, 23), (26, 14), (30.5, 23), (28, 21), (26, 24), (24, 21))
    return [big, small], [snow]


def berries():
    stem = Shape().move(31, 4).quad(34, 12, 33, 20).line(31, 20).quad(32, 12, 29, 5).close()
    berry = [circle(20, 34, 10), circle(44, 34, 10), circle(32, 50, 10)]
    leaf1 = leaf(33, 10, 52, 6, 5)
    return [stem, leaf1] + berry, []


def fruit():
    # An apple.
    apple = Shape().move(32, 20).cubic(42, 12, 58, 18, 58, 34).cubic(58, 50, 46, 60, 38, 58)
    apple.cubic(35, 57, 29, 57, 26, 58).cubic(18, 60, 6, 50, 6, 34).cubic(6, 18, 22, 12, 32, 20).close()
    stem = bar(32, 20, 35, 6, 3.5)
    lf = leaf(36, 12, 52, 6, 4.5)
    return [apple, stem, lf], [ellipse(18, 30, 3, 6, 20)]


def mushroom():
    cap = Shape().move(4, 34).cubic(4, 10, 60, 10, 60, 34).close()
    stem = Shape().move(24, 34).line(40, 34).line(42, 56).quad(32, 61, 22, 56).close()
    spots = [circle(19, 28, 3.5), circle(33, 22, 3.5), circle(46, 29, 3)]
    return [cap, stem], spots


def vegetable():
    # A carrot, tilted, with leaves.
    root = Shape().move(14, 50).quad(16, 34, 30, 22).line(42, 34).quad(30, 48, 14, 50).close()
    leaves = [leaf(36, 28, 46, 6, 4), leaf(36, 28, 58, 18, 4), leaf(36, 28, 52, 8, 3)]
    lines = [bar(22, 40, 27, 44, 2), bar(28, 33, 33, 37, 2)]
    return [root] + leaves, lines


def grain():
    # An ear of wheat.
    stalk = bar(32, 60, 32, 10, 3)
    kernels = []
    for y in (16, 26, 36):
        kernels.append(leaf(31, y + 10, 18, y, 4.5))
        kernels.append(leaf(33, y + 10, 46, y, 4.5))
    top = leaf(32, 18, 32, 2, 4.5)
    return [stalk, top] + kernels, []


def reeds():
    stems = [bar(20, 60, 22, 24, 2.5), bar(34, 60, 33, 12, 2.5), bar(46, 60, 44, 28, 2.5)]
    heads = [rounded(18.5, 26, 7, 16, 3.5), rounded(29.5, 14, 7, 18, 3.5), rounded(41, 30, 7, 14, 3.5)]
    tips = [bar(22, 26, 22.5, 18, 1.5), bar(33, 14, 33, 6, 1.5), bar(44.5, 30, 45, 22, 1.5)]
    blade = leaf(30, 60, 8, 34, 3)
    return stems + heads + tips + [blade], []


def resin():
    drop = Shape().move(32, 4).cubic(36, 16, 52, 30, 52, 42).cubic(52, 53, 43, 60, 32, 60)
    drop.cubic(21, 60, 12, 53, 12, 42).cubic(12, 30, 28, 16, 32, 4).close()
    shine = ellipse(23, 44, 3, 6, 20)
    return [drop], [shine]


def bees():
    head = circle(32, 14, 6)
    body = Shape().move(32, 20).cubic(44, 20, 46, 38, 40, 50).quad(36, 58, 32, 60).quad(28, 58, 24, 50)
    body.cubic(18, 38, 20, 20, 32, 20).close()
    stripes = [rect(23, 30, 18, 4), rect(24, 40, 16, 4)]
    wings = [ellipse(14, 26, 11, 6.5, -25), ellipse(50, 26, 11, 6.5, 25)]
    feelers = [bar(29, 9, 24, 2, 1.8), bar(35, 9, 40, 2, 1.8)]
    return [head, body] + wings + feelers, stripes


def herbs():
    stem = Shape().move(30, 60).quad(30, 40, 33, 26).line(35, 26).quad(32, 40, 33, 60).close()
    big = leaf(33, 30, 52, 6, 9)
    left = leaf(31, 40, 10, 22, 7)
    right = leaf(32, 50, 52, 38, 6)
    veins = [bar(36, 26, 47, 12, 1.4), bar(28, 37, 16, 27, 1.4)]
    return [stem, big, left, right], veins


def shells():
    # A scallop shell: ribs fanning up from a hinge.
    fan = Shape().move(32, 52).line(6, 26).cubic(10, 10, 54, 10, 58, 26).close()
    hinge = poly((24, 52), (40, 52), (44, 60), (20, 60))
    ribs = []
    for ang in (-50, -25, 0, 25, 50):
        a = math.radians(ang)
        ribs.append(bar(32 + math.sin(a) * 10, 44 - math.cos(a) * 10, 32 + math.sin(a) * 26, 44 - math.cos(a) * 26, 2))
    return [fan, hinge], ribs


def stones():
    return [ellipse(18, 48, 14, 10), ellipse(44, 48, 15, 11), ellipse(31, 26, 13, 10, -10)], []


def grave():
    stone = Shape().move(14, 56).line(14, 24).cubic(14, 6, 50, 6, 50, 24).line(50, 56).close()
    ground = rounded(6, 54, 52, 7, 3)
    cross = [rect(29.5, 16, 5, 28), rect(22, 23, 20, 5)]
    return [stone, ground], cross


PICTURES = {
    "ore": ore, "crystal": crystal, "coal": coal, "clay": clay, "soil": soil, "trader": trader,
    "animal": animal, "fish": fish, "danger": danger, "ruins": ruins, "spiral": spiral, "mountain": mountain,
    "berries": berries, "fruit": fruit, "mushroom": mushroom, "vegetable": vegetable, "grain": grain,
    "reeds": reeds, "resin": resin, "bees": bees, "herbs": herbs, "shells": shells, "stones": stones, "grave": grave,
}


def flatten(items):
    for i in items:
        if isinstance(i, list):
            yield from flatten(i)
        else:
            yield i


def points(shape):
    """The outline's end and control points in order, closed: enough to tell which way it runs."""
    pts = []
    for _, ps in shape.cmds:
        pts.extend(ps)
    return pts


def area(shape):
    pts = points(shape)
    return sum(x1 * y2 - x2 * y1 for (x1, y1), (x2, y2) in zip(pts, pts[1:] + pts[:1])) / 2


def reverse(shape):
    """The same outline drawn the other way round."""
    segs = []  # (start, command, control points, end)
    cur = start = None
    for c, ps in shape.cmds:
        if c == "M":
            cur = start = ps[0]
        elif c == "Z":
            if cur != start:
                segs.append((cur, "L", [], start))
            cur = start
        else:
            segs.append((cur, c, ps[:-1], ps[-1]))
            cur = ps[-1]
    out = Shape().move(*segs[-1][3])
    for s0, c, ctrl, _ in reversed(segs):
        pts = list(reversed(ctrl)) + [s0]
        out.cmds.append((c, pts))
    return out.close()


def svg(shapes, holes):
    # One path with the "nonzero" rule: shapes all run one way, so where they overlap they stay filled, and
    # holes run the other way, so they cut through the shape under them. The game's SVG reader (NanoSVG)
    # understands this; it has no masks or clip paths.
    parts = []
    for s in flatten(shapes):
        parts.append(s if area(s) > 0 else reverse(s))
    for h in flatten(holes):
        parts.append(h if area(h) < 0 else reverse(h))
    body = " ".join(p.d() for p in parts)
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{S}" height="{S}" viewBox="0 0 {S} {S}">\n'
            f'<path fill="#ffffff" fill-rule="nonzero" d="{body}"/>\n</svg>\n')


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, "../../assets/createacolony/textures/icons/vcart")
    os.makedirs(out, exist_ok=True)
    for name, make in PICTURES.items():
        shapes, holes = make()
        with open(os.path.join(out, name + ".svg"), "w") as f:
            f.write(svg(shapes, holes))
    print(f"Wrote {len(PICTURES)} pictures to {os.path.normpath(out)}")


if __name__ == "__main__":
    main()
