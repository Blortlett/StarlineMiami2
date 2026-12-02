"""
Builds a grey-box walkable interior on every player ship prefab, through the running editor.

  - Heavy Fighter: the hand-made layout (PRESETS) that was approved in play.
  - Every other ship: generated from its hull mesh (hull_profile.py). The body is split into
    segments along its length; each segment becomes a room section with walls on both sides,
    bulkheads where the width changes, and walls at the rear and nose. The helm goes at the front
    of the run, and you spawn in the widest section.

Each run replaces the prefab's "Interior" child, so hand edits to an interior are overwritten.
Remove that ship from SHIPS once you start editing it in the editor.

Usage (editor open):  python Tools/greybox_interiors.py [prefab-name ...]
"""
import json, os, subprocess, sys, uuid, statistics
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from hull_profile import profile

ENGINE = os.environ.get("FACEPUNCH_ENGINE", r"C:\Program Files (x86)\Steam\steamapps\common\sbox")
CLI = os.path.join(ENGINE, "bin", "managed", "sbox-cli.exe")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

CLASS_SCALE = 2.0
WALL_T = 16          # wall thickness
WALL_H = 130
MIN_INNER_HALF = 40  # narrowest usable half-width inside the walls (an 80-unit corridor)
MERGE_TOLERANCE = 22 # neighbouring slices within this half-width difference become one section
FLOOR_ABOVE_HULL = 22

# prefab -> (hull model, mass at 2x)
SHIPS = {
    "interceptor":   ("SM_Ship_Stealth_05", 2800),
    "fighter":       ("SM_Ship_Fighter_01", 4800),
    "striker":       ("SM_Ship_Stealth_03", 4000),
    "heavy_fighter": ("SM_Ship_Fighter_Heavy_02", 9000),
    "bomber":        ("SM_Ship_Bomber_01", 18000),
    "prospector":    ("SM_Ship_Bomber_04", 16000),
}

# Hand-made layouts: floor height, wall/floor boxes (name, kind, (x, y), (sx, sy)), helm x, stand x, spawn x.
PRESETS = {
    "heavy_fighter": dict(floor=-120, helm=(262, 90), stand=215, spawn=-250, boxes=[
        ("Wall Rear", "Wall", (-478, 0), (16, 386)),
        ("Wall Hall Left", "Wall", (-205, 193), (562, 16)),
        ("Wall Hall Right", "Wall", (-205, -193), (562, 16)),
        ("Bulkhead Left", "Wall", (68, 144), (16, 114)),
        ("Bulkhead Right", "Wall", (68, -144), (16, 114)),
        ("Wall Cockpit Left", "Wall", (179, 103), (238, 16)),
        ("Wall Cockpit Right", "Wall", (179, -103), (238, 16)),
        ("Wall Cockpit Front", "Wall", (306, 0), (16, 222)),
        ("Floor Hall", "Floor", (-205, 0), (562, 386)),
        ("Floor Cockpit", "Floor", (183, 0), (246, 206)),
    ]),
}


def generate(model):
    """Auto layout from the hull profile. Returns the same dict shape as PRESETS."""
    _, prof = profile(model, CLASS_SCALE)

    def usable_slices(wall_t, min_inner):
        return [(x0, x1, hw - wall_t, fl, ce) for x0, x1, hw, fl, ce in prof if hw - wall_t >= min_inner]

    wall_t, usable = WALL_T, usable_slices(WALL_T, MIN_INNER_HALF)
    if not usable:  # very thin body (e.g. the Striker's spine): thinner walls, tight corridor
        wall_t, usable = 8, usable_slices(8, 18)
    if not usable:
        raise SystemExit(f"{model}: no walkable body found")

    # Longest contiguous run of usable slices.
    runs, cur = [], [usable[0]]
    for s in usable[1:]:
        if abs(s[0] - cur[-1][1]) < 1: cur.append(s)
        else: runs.append(cur); cur = [s]
    runs.append(cur)
    run = max(runs, key=lambda r: r[-1][1] - r[0][0])

    # Smooth out zig-zag widths from the low-poly mesh: each slice takes the narrowest of itself and
    # its neighbours, so a wall never pokes outside the hull and sections don't flicker.
    widths = [s[2] for s in run]
    smooth = [min(widths[max(0, i - 1):i + 2]) for i in range(len(widths))]

    # Merge into sections of similar width; a section is as wide as its narrowest slice.
    sections = []  # [x0, x1, wmin, wmax]
    for (x0, x1, _, _, _), w in zip(run, smooth):
        if sections and abs(w - sections[-1][2]) <= MERGE_TOLERANCE and abs(w - sections[-1][3]) <= MERGE_TOLERANCE:
            sections[-1][1] = x1; sections[-1][2] = min(sections[-1][2], w); sections[-1][3] = max(sections[-1][3], w)
        else:
            sections.append([x0, x1, w, w])
    sections = [(round(a), round(b), round(w)) for a, b, w, _ in sections]

    floor = round(max(fl for _, _, _, fl, _ in run) + FLOOR_ABOVE_HULL)

    boxes = []
    for i, (a, b, w) in enumerate(sections):
        cx, length = (a + b) / 2, b - a
        boxes.append((f"Wall {i} Left", "Wall", (cx, w + wall_t / 2), (length + wall_t, wall_t)))
        boxes.append((f"Wall {i} Right", "Wall", (cx, -(w + wall_t / 2)), (length + wall_t, wall_t)))
        boxes.append((f"Floor {i}", "Floor", (cx, 0), (length, 2 * w)))
        if i + 1 < len(sections):  # bulkhead covering the step in width at the boundary
            w2 = sections[i + 1][2]
            lo, hi = min(w, w2), max(w, w2)
            if hi - lo > 2:
                cy, span = (lo + hi + wall_t) / 2, hi - lo + wall_t
                boxes.append((f"Bulkhead {i} Left", "Wall", (b, cy), (wall_t, span)))
                boxes.append((f"Bulkhead {i} Right", "Wall", (b, -cy), (wall_t, span)))
    a0, _, w0 = sections[0]; _, bn, wn = sections[-1]
    boxes.append(("Wall Rear", "Wall", (a0 - wall_t / 2, 0), (wall_t, 2 * w0 + 2 * wall_t)))
    boxes.append(("Wall Front", "Wall", (bn + wall_t / 2, 0), (wall_t, 2 * wn + 2 * wall_t)))

    # Helm against the nose wall; console leaves room to walk past it on both sides when it can.
    helm_x = bn - 30
    helm_w = max(24, min(90, 2 * wn - 70))
    stand = helm_x - 15 - 16 - 30

    widest = max(sections, key=lambda s: s[2] * (s[1] - s[0]))
    spawn = (widest[0] + widest[1]) / 2
    if abs(spawn - stand) < 80: spawn = max(a0 + 40, stand - 150)
    return dict(floor=floor, helm=(round(helm_x), round(helm_w)), stand=round(stand), spawn=round(spawn), boxes=boxes,
                sections=sections)


def gid(prefab, name):
    return str(uuid.uuid5(uuid.NAMESPACE_URL, f"spacebox/{prefab}/interior/{name}"))


def obj(prefab, name, pos, components=(), children=()):
    return {"__guid": gid(prefab, name), "__version": 1, "Flags": 0, "Name": name, "Position": pos,
            "Rotation": "0,0,0,1", "Scale": "1,1,1", "Tags": "", "Enabled": True,
            "Components": list(components), "Children": list(children)}


def build(prefab, layout):
    floor = layout["floor"]
    kids = []
    for name, kind, (x, y), (sx, sy) in layout["boxes"]:
        z = floor + WALL_H / 2 if kind == "Wall" else floor - 4
        sz = WALL_H if kind == "Wall" else 8
        kids.append(obj(prefab, name, f"{x:g},{y:g},{z:g}", [{
            "__type": "SpaceBox.InteriorBox", "__guid": gid(prefab, name + "/box"), "__enabled": True,
            "Kind": kind, "Size": f"{sx:g},{sy:g},{sz}"}]))
    hx, hw = layout["helm"]
    kids.append(obj(prefab, "Helm", f"{hx},0,{floor + 30}", [
        {"__type": "SpaceBox.InteriorBox", "__guid": gid(prefab, "Helm/box"), "__enabled": True, "Kind": "Wall", "Size": f"30,{hw},60"},
        {"__type": "SpaceBox.Helm", "__guid": gid(prefab, "Helm/helm"), "__enabled": True, "Prompt": "Take helm", "Range": 110,
         "StandPoint": {"_type": "gameobject", "go": gid(prefab, "Helm Stand Point")}},
    ]))
    kids.append(obj(prefab, "Helm Stand Point", f"{layout['stand']},0,{floor}"))
    # Airlock just inside the rear wall (south end); its outer door is behind the hull.
    rear = next(b for b in layout["boxes"] if b[0] == "Wall Rear")
    airlock_x = rear[2][0] + rear[3][0] / 2 + 45
    kids.append(obj(prefab, "Airlock", f"{airlock_x:g},0,{floor}", [
        {"__type": "SpaceBox.Airlock", "__guid": gid(prefab, "Airlock/al"), "__enabled": True,
         "Prompt": "Spacewalk", "Range": 100, "OutsideGap": 90}]))
    kids.append(obj(prefab, "Spawn Point", f"{layout['spawn']},0,{floor}"))
    return obj(prefab, "Interior", "0,0,0", [{
        "__type": "SpaceBox.ShipInterior", "__guid": gid(prefab, "Interior/si"), "__enabled": True,
        "SpawnPoint": {"_type": "gameobject", "go": gid(prefab, "Spawn Point")}, "FloorHeight": floor, "ShowGreybox": True,
    }], kids)


def cli(tool, args):
    r = subprocess.run([CLI, "--call", tool, json.dumps(args)], cwd=ROOT, capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0:
        sys.exit(f"{tool} failed: {r.stderr or r.stdout}")
    return r.stdout


targets = sys.argv[1:] or list(SHIPS)
for prefab in targets:
    model, mass = SHIPS[prefab]
    layout = PRESETS.get(prefab) or generate(model)
    path = f"prefabs/ships/{prefab}.prefab"
    doc = json.loads(cli("asset_read", {"path": path}))
    root = doc["RootObject"]
    root["Children"] = [c for c in root.get("Children", []) if c["Name"] != "Interior"] + [build(prefab, layout)]
    for c in root["Components"]:
        if c["__type"] == "Sandbox.Rigidbody":
            c["MassOverride"] = mass
    ok = json.loads(cli("asset_write", {"path": path, "json": json.dumps(doc, separators=(",", ":"))}))["Success"]
    secs = layout.get("sections")
    desc = f"sections {secs}" if secs else "preset"
    print(f"{prefab:14} ok={ok} floor={layout['floor']} helm={layout['helm']} stand={layout['stand']} spawn={layout['spawn']} {desc}")
