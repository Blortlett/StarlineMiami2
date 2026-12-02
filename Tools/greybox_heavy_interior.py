"""
Adds (or replaces) the grey-box interior on the Heavy Fighter prefab, through the running editor.

Layout is in ship-local units at the 2x walkable scale, measured from the hull mesh:
  - main hall in the body:   x -470..68,  y -185..185
  - doorway into the cockpit: |y| < 87 at x = 68
  - cockpit:                 x 68..298,   y -95..95, helm console at the front
  - floor at z = -120

Re-running replaces the "Interior" child, so tweak the numbers here and run again - or edit the
Interior's children in the editor (InteriorBox gizmos) and stop using this script.

Usage (editor open):  python Tools/greybox_heavy_interior.py
"""
import json, os, subprocess, sys, uuid

ENGINE = os.environ.get("FACEPUNCH_ENGINE", r"C:\Program Files (x86)\Steam\steamapps\common\sbox")
CLI = os.path.join(ENGINE, "bin", "managed", "sbox-cli.exe")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PREFAB = "prefabs/ships/heavy_fighter.prefab"

FLOOR = -120
WALL_H = 130
WALL_Z = FLOOR + WALL_H / 2

# name, kind, (x, y), (size x, size y)
BOXES = [
    ("Wall Rear",          "Wall",  (-478,    0), (16, 386)),
    ("Wall Hall Left",     "Wall",  (-205,  193), (562, 16)),
    ("Wall Hall Right",    "Wall",  (-205, -193), (562, 16)),
    ("Bulkhead Left",      "Wall",  (68,    144), (16, 114)),
    ("Bulkhead Right",     "Wall",  (68,   -144), (16, 114)),
    ("Wall Cockpit Left",  "Wall",  (179,   103), (238, 16)),
    ("Wall Cockpit Right", "Wall",  (179,  -103), (238, 16)),
    ("Wall Cockpit Front", "Wall",  (306,     0), (16, 222)),
    ("Floor Hall",         "Floor", (-205,    0), (562, 386)),
    ("Floor Cockpit",      "Floor", (183,     0), (246, 206)),
]


def gid(name):
    return str(uuid.uuid5(uuid.NAMESPACE_URL, f"spacebox/heavy_fighter/interior/{name}"))


def obj(name, pos, components=(), children=(), yaw=0):
    import math
    h = math.radians(yaw) / 2
    return {"__guid": gid(name), "__version": 1, "Flags": 0, "Name": name, "Position": pos,
            "Rotation": f"0,0,{math.sin(h):.7f},{math.cos(h):.7f}", "Scale": "1,1,1", "Tags": "", "Enabled": True,
            "Components": list(components), "Children": list(children)}


def box(name, kind, xy, size):
    z = WALL_Z if kind == "Wall" else FLOOR - 4
    sz = WALL_H if kind == "Wall" else 8
    return obj(name, f"{xy[0]},{xy[1]},{z}", [{
        "__type": "SpaceBox.InteriorBox", "__guid": gid(name + "/box"), "__enabled": True,
        "Kind": kind, "Size": f"{size[0]},{size[1]},{sz}"}])


def cli(tool, args):
    r = subprocess.run([CLI, "--call", tool, json.dumps(args)], cwd=ROOT, capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0:
        sys.exit(f"{tool} failed: {r.stderr or r.stdout}")
    return r.stdout


children = [box(*b) for b in BOXES]

# Helm console: a short wall block (so you can't walk through it) carrying the Helm interactable.
children.append(obj("Helm", f"262,0,{FLOOR + 30}", [
    {"__type": "SpaceBox.InteriorBox", "__guid": gid("Helm/box"), "__enabled": True, "Kind": "Wall", "Size": "36,90,60"},
    {"__type": "SpaceBox.Helm", "__guid": gid("Helm/helm"), "__enabled": True, "Prompt": "Take helm", "Range": 110,
     "StandPoint": {"_type": "gameobject", "go": gid("Helm Stand Point")}},
]))
children.append(obj("Helm Stand Point", f"215,0,{FLOOR}"))          # faces +x (the helm)
children.append(obj("Spawn Point", f"-250,0,{FLOOR}"))              # middle of the hall, facing the cockpit

interior = obj("Interior", "0,0,0", [{
    "__type": "SpaceBox.ShipInterior", "__guid": gid("Interior/si"), "__enabled": True,
    "SpawnPoint": {"_type": "gameobject", "go": gid("Spawn Point")}, "FloorHeight": FLOOR, "ShowGreybox": True,
}], children)

doc = json.loads(cli("asset_read", {"path": PREFAB}))
root = doc["RootObject"]
root["Children"] = [c for c in root.get("Children", []) if c["Name"] != "Interior"] + [interior]
print(cli("asset_write", {"path": PREFAB, "json": json.dumps(doc, indent=2)}).strip())

# The player starts in the Heavy Fighter (4th ship prefab) in walkable mode.
pdoc = json.loads(cli("asset_read", {"path": "prefabs/player.prefab"}))
for c in pdoc["RootObject"]["Components"]:
    if c["__type"] == "SpaceBox.PlayerPilot":
        c["StartingShip"] = 4
print(cli("asset_write", {"path": "prefabs/player.prefab", "json": json.dumps(pdoc, indent=2)}).strip())
