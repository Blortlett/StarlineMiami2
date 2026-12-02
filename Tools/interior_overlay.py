"""
Draws each player ship's hull from above (from its OBJ mesh) with its interior walls, floors, helm,
stand point and spawn point overlaid, read from the ship prefabs. A quick way to check an interior
sits inside the hull. Writes docs/images/interiors.png.

Usage:  python Tools/interior_overlay.py
"""
import json, math, os, sys
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ART = os.environ.get("SPACEBOX_ART", r"C:\Users\John\Documents\GameDev\space")
SCALE = 0.3937 * 2.0  # cm -> ship-local units at 2x
SHIPS = [("interceptor", "SM_Ship_Stealth_05"), ("fighter", "SM_Ship_Fighter_01"), ("striker", "SM_Ship_Stealth_03"),
         ("heavy_fighter", "SM_Ship_Fighter_Heavy_02"), ("bomber", "SM_Ship_Bomber_01"), ("prospector", "SM_Ship_Bomber_04")]
CELL = 420
PX_PER_UNIT = CELL / 1700.0  # same zoom for every ship so sizes compare


def hull(model):
    V, F = [], []
    for l in open(os.path.join(ART, "OBJ", model + ".obj")):
        p = l.split()
        if not p: continue
        if p[0] == "v": V.append(tuple(map(float, p[1:4])))
        elif p[0] == "f":
            idx = [int(q.split("/")[0]) - 1 for q in p[1:]]
            F += [(idx[0], idx[k], idx[k + 1]) for k in range(1, len(idx) - 1)]
    return V, F


def interior(prefab):
    doc = json.load(open(os.path.join(ROOT, "Assets", "prefabs", "ships", prefab + ".prefab"), encoding="utf-8"))
    root = next(c for c in doc["RootObject"]["Children"] if c["Name"] == "Interior")
    items = []
    for c in root["Children"]:
        x, y, _ = map(float, c["Position"].split(","))
        kinds = {comp["__type"].split(".")[-1]: comp for comp in c["Components"]}
        if "InteriorBox" in kinds:
            sx, sy, _ = map(float, kinds["InteriorBox"]["Size"].split(","))
            items.append(("helm" if "Helm" in kinds else kinds["InteriorBox"]["Kind"].lower(), x, y, sx, sy))
        elif c["Name"] in ("Helm Stand Point", "Spawn Point"):
            items.append((c["Name"], x, y, 0, 0))
    return items


sheet = Image.new("RGB", (CELL * 3, (CELL + 22) * 2), (16, 18, 26))
d0 = ImageDraw.Draw(sheet)
for n, (prefab, model) in enumerate(SHIPS):
    img = Image.new("RGB", (CELL, CELL), (16, 18, 26)); d = ImageDraw.Draw(img, "RGBA")
    def to_px(x, y):  # ship-local (x forward, y left) -> image (nose up)
        return CELL / 2 - y * PX_PER_UNIT, CELL / 2 - x * PX_PER_UNIT
    V, F = hull(model)
    for a, b, c in F:
        pts = [to_px(V[i][2] * SCALE, V[i][0] * SCALE) for i in (a, b, c)]
        d.polygon(pts, fill=(70, 84, 104, 255))
    for kind, x, y, sx, sy in interior(prefab):
        if kind in ("Helm Stand Point", "Spawn Point"):
            px, py = to_px(x, y); r = 5
            d.ellipse([px - r, py - r, px + r, py + r], fill=(90, 230, 120) if "Stand" in kind else (240, 200, 60))
            continue
        x0, y0 = to_px(x + sx / 2, y + sy / 2); x1, y1 = to_px(x - sx / 2, y - sy / 2)
        box = [min(x0, x1), min(y0, y1), max(x0, x1), max(y0, y1)]
        if kind == "floor": d.rectangle(box, fill=(60, 160, 255, 70))
        elif kind == "helm": d.rectangle(box, fill=(90, 230, 120, 255))
        else: d.rectangle(box, fill=(255, 150, 40, 255))
    x = (n % 3) * CELL; y = (n // 3) * (CELL + 22)
    sheet.paste(img, (x, y))
    d0.text((x + 6, y + CELL + 4), f"{n + 1} {prefab.replace('_', ' ').title()}", fill=(220, 220, 220))
os.makedirs(os.path.join(ROOT, "docs", "images"), exist_ok=True)
out = os.path.join(ROOT, "docs", "images", "interiors.png")
sheet.save(out)
print(out)
