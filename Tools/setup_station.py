"""
Creates/updates the trade station prefab (prefabs/stations/trade_station.prefab) through the editor:
a static Ship (can't move, can't really be destroyed) using the Station_03 model, with a walkable docking
room near its -X rim: airlock at the outer end, a counter with a trader behind it.

Usage (editor open):  python Tools/setup_station.py
"""
import json, os, subprocess, sys, uuid

ENGINE = os.environ.get("FACEPUNCH_ENGINE", r"C:\Program Files (x86)\Steam\steamapps\common\sbox")
CLI = os.path.join(ENGINE, "bin", "managed", "sbox-cli.exe")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PATH = "prefabs/stations/trade_station.prefab"

MODEL = "models/props/sm_ship_station_03.vmdl"
MODEL_SCALE = 0.25          # the 270 m station at a quarter of real size: ~2,600 units across
FLOOR = -60
T = 16                      # wall thickness
X0, X1, HALF = -1290, -790, 170   # docking room: x range and inner half-width


def g(n): return str(uuid.uuid5(uuid.NAMESPACE_URL, "spacebox/station/" + n))


def go(name, comps=(), children=(), pos="0,0,0", rot="0,0,0,1", scale="1,1,1"):
    return {"__guid": g(name), "__version": 1, "Flags": 0, "Name": name, "Position": pos, "Rotation": rot, "Scale": scale,
            "Tags": "", "Enabled": True, "Components": list(comps), "Children": list(children)}


def box(name, kind, x, y, sx, sy, sz=130):
    z = FLOOR + sz / 2 if kind == "Wall" else FLOOR - 4
    return go(name, [{"__type": "SpaceBox.InteriorBox", "__guid": g(name + "/b"), "__enabled": True,
                      "Kind": kind, "Size": f"{sx},{sy},{sz if kind == 'Wall' else 8}"}], pos=f"{x},{y},{z}")


cx, length = (X0 + X1) / 2, X1 - X0
kids = [
    box("Wall Rear", "Wall", X0 - T / 2, 0, T, 2 * HALF + 2 * T),
    box("Wall Front", "Wall", X1 + T / 2, 0, T, 2 * HALF + 2 * T),
    box("Wall Left", "Wall", cx, HALF + T / 2, length + 2 * T, T),
    box("Wall Right", "Wall", cx, -(HALF + T / 2), length + 2 * T, T),
    box("Floor", "Floor", cx, 0, length, 2 * HALF),
    box("Counter", "Wall", X1 - 90, 0, 30, 200, 60),
    go("Trader", [
        {"__type": "SpaceBox.Trader", "__guid": g("trader/t"), "__enabled": True, "Prompt": "Trade", "Range": 150},
        {"__type": "Sandbox.SkinnedModelRenderer", "__guid": g("trader/m"), "__enabled": True,
         "Model": "models/citizen/citizen.vmdl", "BodyGroups": 18446744073709551615, "RenderType": "On", "Tint": "1,1,1,1"},
    ], pos=f"{X1 - 45},0,{FLOOR}", rot="0,0,1,0"),   # behind the counter, facing the door (-X)
    go("Airlock", [{"__type": "SpaceBox.Airlock", "__guid": g("airlock/a"), "__enabled": True,
                    "Prompt": "Spacewalk", "Range": 100, "OutsideGap": 90}], pos=f"{X0 + 45},0,{FLOOR}"),
    go("Spawn Point", pos=f"{X0 + 120},0,{FLOOR}"),
]
interior = go("Interior", [{"__type": "SpaceBox.ShipInterior", "__guid": g("interior/si"), "__enabled": True,
                            "SpawnPoint": {"_type": "gameobject", "go": g("Spawn Point")}, "FloorHeight": FLOOR, "ShowGreybox": True}], kids)
visual = go("Visual", [{"__type": "Sandbox.ModelRenderer", "__guid": g("visual/r"), "__enabled": True, "Model": MODEL,
                        "BodyGroups": 18446744073709551615, "RenderType": "On", "Tint": "0.85,0.9,1,1"}],
            scale=f"{MODEL_SCALE},{MODEL_SCALE},{MODEL_SCALE}")
root = go("Trade Station", [
    {"__type": "Sandbox.Rigidbody", "__guid": g("rb"), "__enabled": True, "Gravity": False, "MotionEnabled": False,
     "Locking": {"X": True, "Y": True, "Z": True, "Pitch": True, "Yaw": True, "Roll": True}},
    {"__type": "Sandbox.BoxCollider", "__guid": g("col"), "__enabled": True, "Center": "0,0,0", "Scale": "100,100,100", "IsTrigger": False, "Static": False},
    {"__type": "SpaceBox.Ship", "__guid": g("ship"), "__enabled": True, "DisplayName": "Trade Station",
     "Description": "Dock nearby, spacewalk to the airlock and sell to the trader.", "IsStatic": True,
     "MaxHull": 1000000, "Armor": 1000, "MaxShield": 0, "AutoFitCollider": True,
     "Visual": {"_type": "gameobject", "go": g("Visual")}},
], [visual, interior])
doc = {"RootObject": root, "ResourceVersion": 2, "ShowInMenu": False, "MenuPath": None, "MenuIcon": None,
       "DontBreakAsTemplate": False, "__references": [], "__version": 2}


def cli(t, a, ok=False):
    r = subprocess.run([CLI, "--call", t, json.dumps(a)], cwd=ROOT, capture_output=True, text=True, encoding="utf-8")
    if r.returncode and not ok: sys.exit(r.stderr or r.stdout)
    return r.returncode == 0


if not cli("create_asset", {"type": "prefab", "path": PATH, "json": json.dumps(doc)}, ok=True):
    cli("asset_write", {"path": PATH, "json": json.dumps(doc)})
print(PATH)
