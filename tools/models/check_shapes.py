"""
Checks every model of the mod before a zip is made: the file reads as JSON, and every createacolony: texture it
(or its block/item type) names exists. With --game, game: textures are checked too against VS_ASSETS (the game's
assets/survival folder). Prints problems; exit code 1 if any.

Usage: python3 tools/models/check_shapes.py
"""
import glob, json, os, re, sys

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
A = os.path.join(REPO, "assets", "createacolony")
VS_ASSETS = os.environ.get("VS_ASSETS", "/mnt/user-data/uploads/assets/survival")


def load(path):
    t = open(path, encoding="utf-8").read()
    t = re.sub(r"^\s*//.*$", "", t, flags=re.M)
    return json.loads(re.sub(r",(\s*[}\]])", r"\1", t))


def codes(obj):
    if isinstance(obj, dict):
        for k, v in obj.items():
            if k in ("base",) and isinstance(v, str):
                yield v
            else:
                yield from codes(v)
    elif isinstance(obj, list):
        for v in obj:
            yield from codes(v)


problems = []
game_ok = os.path.isdir(os.path.join(VS_ASSETS, "textures"))
for f in sorted(glob.glob(os.path.join(A, "shapes", "**", "*.json"), recursive=True)):
    try:
        s = load(f)
    except Exception as e:
        problems.append(f"{f}: not valid JSON ({e})"); continue
    def uvs(els):
        for e in els:
            for face, fc in e.get("faces", {}).items():
                u = fc.get("uv")
                if u and (min(u) < 0 or max(u) > 16.001):
                    problems.append(f"{os.path.relpath(f, REPO)}: {e.get('name')} {face} uv {u} goes past the texture edge")
            uvs(e.get("children", []))
    if s.get("textureWidth", 16) == 16 and s.get("textureHeight", 16) == 16:
        uvs(s.get("elements", []))
    for key, code in s.get("textures", {}).items():
        if "{" in code:
            continue
        dom, _, path = code.partition(":") if ":" in code else ("game", "", code)
        if dom == "createacolony" and not os.path.exists(os.path.join(A, "textures", path + ".png")):
            problems.append(f"{os.path.relpath(f, REPO)}: texture {code} missing")
        if dom == "game" and game_ok and "--game" in sys.argv and ":" in code and not os.path.exists(os.path.join(VS_ASSETS, "textures", path + ".png")):
            problems.append(f"{os.path.relpath(f, REPO)}: game texture {code} not found")
for f in sorted(glob.glob(os.path.join(A, "itemtypes", "*.json")) + glob.glob(os.path.join(A, "blocktypes", "*.json"))):
    d = load(f)
    for code in codes(d):
        if "{" in code:
            continue
        dom, _, path = code.partition(":") if ":" in code else ("createacolony", "", code)
        if dom != "createacolony":
            continue
        if not (os.path.exists(os.path.join(A, "shapes", path + ".json")) or os.path.exists(os.path.join(A, "textures", path + ".png"))):
            problems.append(f"{os.path.relpath(f, REPO)}: {code} has no shape or texture file")
print("\n".join(problems) or "all models ok")
sys.exit(1 if problems else 0)
