"""
Draws preview pictures of Vintage Story shape files (item and block models), so a model can be checked without
starting the game. A small software renderer: boxes, children, rotations, face UVs and textures, simple shading.
It is close to the game, not exact (no item transforms, no glow, no wind).

Textures: createacolony:... come from this repo; game:... from the folder in VS_ASSETS (the game's
assets/survival folder, or a copy of the textures needed).

Usage:
  python3 tools/models/render_shape.py out.png shape.json [shape2.json ...] [--tex key=domain:path ...]
  (the --tex options override the shape's textures for all shapes, like an itemtype's "textures")
"""
import json, math, os, re, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
VS_ASSETS = os.environ.get("VS_ASSETS", "/mnt/user-data/uploads/assets/survival")

_tex_cache = {}


def load_json(path):
    text = open(path, encoding="utf-8").read()
    text = re.sub(r"^\s*//.*$", "", text, flags=re.M)
    text = re.sub(r",(\s*[}\]])", r"\1", text)
    return json.loads(text)


def texture(code):
    if code in _tex_cache:
        return _tex_cache[code]
    dom, _, path = code.partition(":") if ":" in code else ("game", "", code)
    if dom == "createacolony":
        f = os.path.join(REPO, "assets", "createacolony", "textures", path + ".png")
    else:
        f = os.path.join(VS_ASSETS, "textures", path + ".png")
    if os.path.exists(f):
        img = np.asarray(Image.open(f).convert("RGBA")).astype(np.float32) / 255
    else:
        print("missing texture", code, f)
        img = np.zeros((2, 2, 4), np.float32); img[..., 0] = 1; img[..., 2] = 1; img[..., 3] = 1
        img[0, 0, :3] = 0; img[1, 1, :3] = 0
    _tex_cache[code] = img
    return img


def rot_matrix(rx, ry, rz):
    rx, ry, rz = (math.radians(a) for a in (rx, ry, rz))
    X = np.array([[1, 0, 0], [0, math.cos(rx), -math.sin(rx)], [0, math.sin(rx), math.cos(rx)]])
    Y = np.array([[math.cos(ry), 0, math.sin(ry)], [0, 1, 0], [-math.sin(ry), 0, math.cos(ry)]])
    Z = np.array([[math.cos(rz), -math.sin(rz), 0], [math.sin(rz), math.cos(rz), 0], [0, 0, 1]])
    return X @ Y @ Z


# Face corner layout: (origin corner, u axis, v axis) as fractions of the box; u right, v down on the texture.
FACES = {
    "north": ((1, 1, 0), (-1, 0, 0), (0, -1, 0), (0, 0, -1)),
    "south": ((0, 1, 1), (1, 0, 0), (0, -1, 0), (0, 0, 1)),
    "east":  ((1, 1, 1), (0, 0, -1), (0, -1, 0), (1, 0, 0)),
    "west":  ((0, 1, 0), (0, 0, 1), (0, -1, 0), (-1, 0, 0)),
    "up":    ((0, 1, 0), (1, 0, 0), (0, 0, 1), (0, 1, 0)),
    "down":  ((0, 0, 1), (1, 0, 0), (0, 0, -1), (0, -1, 0)),
}
SHADE = {"up": 1.0, "north": 0.8, "south": 0.8, "east": 0.65, "west": 0.65, "down": 0.5}


def collect_quads(shape, tex_over):
    tw = shape.get("textureWidth", 16); th = shape.get("textureHeight", 16)
    texs = dict(shape.get("textures", {}))
    texs.update(tex_over)
    sizes = shape.get("textureSizes", {})
    quads = []

    def walk(el, parent_mat, parent_off):
        f = np.array(el["from"], float); t = np.array(el["to"], float)
        ro = np.array(el.get("rotationOrigin", [0, 0, 0]), float)
        R = rot_matrix(el.get("rotationX", 0), el.get("rotationY", 0), el.get("rotationZ", 0))

        def world(p):  # local point (in parent's frame) -> world
            p = R @ (p - ro) + ro
            return parent_mat @ p + parent_off

        lo = np.minimum(f, t); size = np.abs(t - f)
        for name, (o, u, v, n) in FACES.items():
            face = el.get("faces", {}).get(name)
            if not face or face.get("enabled") is False or "texture" not in face:
                continue
            key = face["texture"].lstrip("#")
            code = texs.get(key)
            if code is None:
                continue
            ftw, fth = sizes.get(key, [tw, th])
            p0 = lo + np.array(o) * size
            pu = np.array(u) * size; pv = np.array(v) * size
            uv = face.get("uv", [0, 0, ftw, fth])
            uv = [uv[0] / ftw, uv[1] / fth, uv[2] / ftw, uv[3] / fth]
            a = world(p0); b = world(p0 + pu); c = world(p0 + pv)
            normal = parent_mat @ R @ np.array(n, float)
            quads.append((a, b - a, c - a, uv, face.get("rotation", 0), code, name, normal))
        # Children: their coordinates are relative to this element's "from".
        child_mat = parent_mat @ R
        for ch in el.get("children", []):
            # point q in child frame -> parent frame: R @ (q + f - ro) + ro
            off = parent_mat @ (R @ (f - ro) + ro) + parent_off
            walk(ch, child_mat, off)

    for el in shape["elements"]:
        walk(el, np.eye(3), np.zeros(3))
    return quads


def sample_tex(img, s, t):
    h, w = img.shape[:2]
    x = np.clip((s * w).astype(int), 0, w - 1); y = np.clip((t * h).astype(int), 0, h - 1)
    return img[y, x]


def render(quads, yaw=45, pitch=30, size=320, center=(8, 8, 8), extent=None, light=True):
    yawr = math.radians(yaw); pr = math.radians(pitch)
    Ry = np.array([[math.cos(yawr), 0, -math.sin(yawr)], [0, 1, 0], [math.sin(yawr), 0, math.cos(yawr)]])
    Rx = np.array([[1, 0, 0], [0, math.cos(pr), -math.sin(pr)], [0, math.sin(pr), math.cos(pr)]])
    V = Rx @ Ry
    cen = np.array(center, float)
    if extent is None:
        pts = []
        for a, du, dv, *_ in quads:
            pts += [a, a + du, a + dv, a + du + dv]
        P = (np.array(pts) - cen) @ V.T
        extent = max(np.abs(P[:, 0]).max(), np.abs(P[:, 1]).max()) * 1.1 + 0.5
    S = size * 2
    scale = S / (2 * extent)
    zbuf = np.full((S, S), -1e9); col = np.zeros((S, S, 4))
    view_dir = V.T @ np.array([0, 0, 1.0])
    for a, du, dv, uv, rot, code, name, normal in quads:
        if np.dot(normal, view_dir) <= 1e-6:
            continue
        img = texture(code)
        lu = np.linalg.norm(V @ du) * scale; lv = np.linalg.norm(V @ dv) * scale
        nu = max(2, int(lu * 1.5) + 2); nv = max(2, int(lv * 1.5) + 2)
        su, sv = np.meshgrid((np.arange(nu) + 0.5) / nu, (np.arange(nv) + 0.5) / nv)
        su = su.ravel(); sv = sv.ravel()
        P = a + np.outer(su, du) + np.outer(sv, dv)
        Q = (P - cen) @ V.T
        px = (Q[:, 0] * scale + S / 2).astype(int); py = (-Q[:, 1] * scale + S / 2).astype(int)
        # texture coords, with face rotation
        fs, ft = su, sv
        for _ in range(int(rot) // 90 % 4):
            fs, ft = ft, 1 - fs
        s = uv[0] + (uv[2] - uv[0]) * fs; t = uv[1] + (uv[3] - uv[1]) * ft
        c = sample_tex(img, s, t)
        shade = SHADE[name] if light else 1
        # shade by the real normal (rotated elements)
        n = normal / np.linalg.norm(normal)
        shade = 0.55 + 0.45 * max(0, n[1]) + 0.25 * abs(n[2]) * (n[1] < 0.9) - 0.1 * abs(n[0])
        shade = min(1.0, max(0.45, shade))
        ok = (px >= 0) & (px < S) & (py >= 0) & (py < S) & (c[:, 3] > 0.5)
        px, py, z, c = px[ok], py[ok], Q[ok, 2], c[ok]
        order = np.argsort(z)
        px, py, z, c = px[order], py[order], z[order], c[order]
        upd = z > zbuf[py, px]
        zbuf[py[upd], px[upd]] = z[upd]
        cc = c[upd].copy(); cc[:, :3] *= shade
        col[py[upd], px[upd]] = cc
    im = Image.fromarray((np.clip(col, 0, 1) * 255).astype(np.uint8), "RGBA")
    return im.resize((size, size), Image.LANCZOS)


def sheet(entries, out, cols=None, size=300, bg=(38, 34, 30)):
    """entries: list of (label, [images])."""
    per = max(len(imgs) for _, imgs in entries)
    W = per * size; H = size + 34
    full = Image.new("RGB", (W, H * len(entries)), bg)
    d = ImageDraw.Draw(full)
    try:
        font = ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", 22)
    except OSError:
        font = ImageFont.load_default()
    for r, (label, imgs) in enumerate(entries):
        d.text((10, r * H + 6), label, fill=(235, 225, 200), font=font)
        for c, im in enumerate(imgs):
            full.paste(im, (c * size, r * H + 34), im)
    full.save(out)


if __name__ == "__main__":
    args = sys.argv[1:]
    out = args.pop(0)
    over = {}
    shapes = []
    while args:
        a = args.pop(0)
        if a == "--tex":
            k, _, v = args.pop(0).partition("="); over[k] = v
        else:
            shapes.append(a)
    rows = []
    for s in shapes:
        q = collect_quads(load_json(s), over)
        rows.append((os.path.basename(s), [render(q, 45, 30), render(q, 135, 25), render(q, 0, 0)]))
    sheet(rows, out)
