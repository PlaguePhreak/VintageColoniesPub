"""
Draws a before/after picture sheet of models, for PlaguePhreak to check a batch before it goes in the game.
"before" comes from an older git commit of the repo, "after" from the working copy. Block models take their
textures from their block type file, item models from their item type, as in the game.

Usage: python3 tools/models/compare_sheet.py <old git rev> <out.png> block:<blocktype>[=Label] item:<itemtype>[=Label] ...
"""
import json, os, re, subprocess, sys, tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import render_shape as R  # noqa: E402

REPO = R.REPO


def load_text(text):
    text = re.sub(r"^\s*//.*$", "", text, flags=re.M)
    return json.loads(re.sub(r",(\s*[}\]])", r"\1", text))


def type_info(root, kind, name):
    """name: a type, or type#key to pick one entry of its shapeByType / texturesByType (e.g. gravemarker#*-stone-north).
    Returns (shape path or None for a plain cube, texture overrides)."""
    name, _, key = name.partition("#")
    folder = "blocktypes" if kind == "block" else "itemtypes"
    d = load_text(open(os.path.join(root, "assets", "createacolony", folder, name + ".json"), encoding="utf-8").read())
    textures = d.get("textures") or (d.get("texturesByType", {}).get(key) if key else None) or {}
    over = {k: v["base"] for k, v in textures.items() if isinstance(v, dict) and "base" in v}
    if d.get("drawtype") == "cube":
        return None, over
    shape = d["shape"] if "shape" in d else d["shapeByType"][key or next(iter(d["shapeByType"]))]
    return os.path.join(root, "assets", "createacolony", "shapes", shape["base"].split(":", 1)[1] + ".json"), over


def cube_shape(over):
    """A plain cube block drawn like the game does: each face takes its own texture, else "all"."""
    faces = {f: {"texture": "#" + (f if f in over else "all"), "uv": [0, 0, 16, 16]}
             for f in ("north", "east", "south", "west", "up", "down")}
    return {"textures": {}, "elements": [{"name": "Cube", "from": [0, 0, 0], "to": [16, 16, 16], "faces": faces}]}


def views(root, kind, name, angles):
    R.REPO = root; R._tex_cache.clear()
    path, over = type_info(root, kind, name)
    q = R.collect_quads(R.load_json(path) if path else cube_shape(over), over)
    return [R.render(q, yaw, pitch, size=260) for yaw, pitch in angles]


if __name__ == "__main__":
    rev, out, *targets = sys.argv[1:]
    old = tempfile.mkdtemp(prefix="oldrepo-")
    subprocess.run(["git", "-C", REPO, "worktree", "add", "-q", "--detach", old, rev], check=True)
    try:
        rows = []
        for t in targets:
            spec, _, label = t.partition("=")
            kind, name = spec.split(":", 1)
            before = views(old, kind, name, [(35, 30)])
            after = views(REPO, kind, name, [(35, 30), (145, 30), (0, 10)])
            rows.append((f"{label or name}:  before  |  after (front left, back right, front)", before + after))
        R.sheet(rows, out, size=260)
    finally:
        subprocess.run(["git", "-C", REPO, "worktree", "remove", "--force", old], check=True)
    print("wrote", out)
