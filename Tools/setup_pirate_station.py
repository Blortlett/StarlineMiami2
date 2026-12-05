"""
Creates/updates the pirate station prefab (prefabs/stations/pirate_station.prefab) through the editor: a static Ship
using the Station_04 model (a ring of 4 big modules round a hub on 4 spokes) at 2.2x real size across (~22,300) and
1.2x in height (it's 12,800 tall at 2.2x: squashed, so the hub tower stays under the flying camera).

Grey-box only (plan-sectors milestone 4):
    2 bays        in two opposite ring modules (15 and 195 degrees), open to space on the outside, 2 pads side by side
                  (each fits the biggest player ship), a walkway on the hub side, an airlock; a doorway each side
                  into the ring
    ring hall     one plain walkway all the way round the ring, between the bays: floor and its two curved walls
    no rooms, no dressing, no hub or spokes inside (yet)

The model is raised so the flight plane (z 0) runs through the ring band: ships fly into a bay at z 0 above its floor
(z -400). The hull collider is the hub, plus ring segments with a gap at each bay's mouth and a wall behind each bay.

Station-local axes: +X forward, +Y left; angles are yaw, counter-clockwise from +X. Bay frame: u out along the bay's
axis from the centre, v to its left.

Usage (editor open):  python Tools/setup_pirate_station.py [--dry]
"""
import json, math, os, subprocess, sys, uuid

ENGINE = os.environ.get("FACEPUNCH_ENGINE", r"C:\Program Files (x86)\Steam\steamapps\common\sbox")
CLI = os.path.join(ENGINE, "bin", "managed", "sbox-cli.exe")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PATH = "prefabs/stations/pirate_station.prefab"

MODEL = "models/props/sm_ship_station_04.vmdl"   # real size: 10,140 across, z -5,820..+30
S_XY, S_Z = 2.2, 1.2
VISUAL_Z = 4500             # ring band (scaled) z ~-6,250..-3,160, raised to ~-1,750..+1,340 round the flight plane
TINT = "0.78,0.62,0.56,1"   # rusty

FLOOR = -400                # walkable floor; ships hover above it at z 0
T = 24                      # wall thickness
H = 150                     # wall height
RAIL = 40                   # a bay's open edge: walkers can't cross it, ships fly over it

R_IN, R_OUT = 7000, 10500   # the ring hall's inner and outer walls (the ring band is ~6,900..10,700)
HUB_R = 2600                # hub collider
STEP = 3.0                  # degrees per straight piece of a curved wall

BAYS = {15: "Bay 1", 195: "Bay 2"}   # in the modules at 15 and 195 degrees (the other two are at 105 and 285)
W = 2700                    # bay half-width (a module is ~5,400 across)
U1 = 10600                  # the bay's open edge
U_BACK = math.sqrt(R_IN ** 2 - W ** 2)   # where the side walls meet the ring's inner wall (6,458)
DOOR_U = (7100, 7500)       # the doorway in each side wall, into the ring hall
PAD_DEPTH, PAD_W = 2000, 2500
PAD_TINT = "0.36,0.22,0.18,1"
RING_TINT = "0.14,0.13,0.13,1"
BAY_TINT = "0.20,0.19,0.18,1"
DOCK_ZONE_OUT = 11600       # the dock zone reaches past the ring's outer face, so the roof hides as you fly in
BAY_HALF = math.degrees(math.atan2(W, math.sqrt(R_OUT ** 2 - W ** 2)))   # the outer wall stops this far either side


def g(n): return str(uuid.uuid5(uuid.NAMESPACE_URL, "spacebox/pirate_station/" + n))


def yaw_rot(deg):
    r = math.radians(deg) / 2
    return f"0,0,{math.sin(r):.6f},{math.cos(r):.6f}"


def polar(theta, u, v):
    c, s = math.cos(math.radians(theta)), math.sin(math.radians(theta))
    return u * c - v * s, u * s + v * c


def go(name, comps=(), children=(), pos="0,0,0", rot="0,0,0,1", scale="1,1,1"):
    return {"__guid": g(name), "__version": 1, "Flags": 0, "Name": name, "Position": pos, "Rotation": rot, "Scale": scale,
            "Tags": "", "Enabled": True, "Components": list(comps), "Children": list(children)}


def ibox(name, kind, x, y, yaw, sx, sy, sz=H, color=None, z=None):
    if z is None: z = FLOOR + sz / 2 if kind == "Wall" else FLOOR - 4
    c = {"__type": "SpaceBox.InteriorBox", "__guid": g(name + "/b"), "__enabled": True,
         "Kind": kind, "Size": f"{sx:.1f},{sy:.1f},{sz if kind == 'Wall' else 8}"}
    if color: c["GreyboxColor"] = color
    return go(name, [c], pos=f"{x:.1f},{y:.1f},{z}", rot=yaw_rot(yaw))


def bbox(name, kind, theta, u, v, su, sv, **kw):
    """A box in a bay's frame: centre (u, v), size su along the bay's axis, sv across it."""
    x, y = polar(theta, u, v)
    return ibox(name, kind, x, y, theta, su, sv, **kw)


def seg(name, x0, y0, x1, y1, sz=H):
    length = math.hypot(x1 - x0, y1 - y0)
    return ibox(name, "Wall", (x0 + x1) / 2, (y0 + y1) / 2, math.degrees(math.atan2(y1 - y0, x1 - x0)), length + T, T, sz)


def label(key, text, x, y, yaw, scale=1.4):
    r = math.radians(yaw) / 2
    # lying on the floor face up (pitch 90), then turned to the bay's axis
    qy = (0, math.sin(math.radians(45)), 0, math.cos(math.radians(45)))
    qz = (0, 0, math.sin(r), math.cos(r))
    x1, y1, z1, w1 = qz; x2, y2, z2, w2 = qy
    q = (w1 * x2 + x1 * w2 + y1 * z2 - z1 * y2, w1 * y2 - x1 * z2 + y1 * w2 + z1 * x2,
         w1 * z2 + x1 * y2 - y1 * x2 + z1 * w2, w1 * w2 - x1 * x2 - y1 * y2 - z1 * z2)
    return go(f"Label {key}", [{"__type": "Sandbox.TextRenderer", "__guid": g(f"label/{key}/t"), "__enabled": True,
                                "Text": text, "FontSize": 64, "FontWeight": 800, "Scale": scale,
                                "Color": "1,0.6,0.5,0.55", "HorizontalAlignment": "Center", "VerticalAlignment": "Center"}],
              pos=f"{x:.1f},{y:.1f},{FLOOR + 6}", rot=",".join(f"{c:.6f}" for c in q))


def collider_box(name, x, y, yaw, sx, sy, sz=2000):
    return go(name, [{"__type": "Sandbox.BoxCollider", "__guid": g(name + "/c"), "__enabled": True,
                      "Center": "0,0,0", "Scale": f"{sx:.1f},{sy:.1f},{sz}", "IsTrigger": False, "Static": False}],
              pos=f"{x:.1f},{y:.1f},0", rot=yaw_rot(yaw))


def near_bay(a, half):
    return any(abs((a - b + 180) % 360 - 180) < half for b in BAYS)


kids = []

# ── The ring hall: inner wall all the way round, outer wall except across each bay's mouth, floor between the bays.
n = round(360 / STEP)
for i in range(n):
    a0, a1 = i * STEP, (i + 1) * STEP
    x0, y0 = polar(a0, R_IN, 0); x1, y1 = polar(a1, R_IN, 0)
    kids.append(seg(f"Ring Inner {i}", x0, y0, x1, y1))
    mid = (a0 + a1) / 2
    if not near_bay(mid, BAY_HALF):
        x0, y0 = polar(a0, R_OUT, 0); x1, y1 = polar(a1, R_OUT, 0)
        kids.append(seg(f"Ring Outer {i}", x0, y0, x1, y1))
FLOOR_STEP = 6.0
for i in range(round(360 / FLOOR_STEP)):
    mid = (i + 0.5) * FLOOR_STEP
    if near_bay(mid, BAY_HALF - FLOOR_STEP / 2): continue   # the bay's own floor is here
    x, y = polar(mid, (R_IN + R_OUT) / 2, 0)
    chord = 2 * R_OUT * math.sin(math.radians(FLOOR_STEP / 2)) + 40
    kids.append(ibox(f"Ring Floor {i}", "Floor", x, y, mid, R_OUT - R_IN + 40, chord, color=RING_TINT, z=FLOOR - 4 - (i % 2) * 0.2))

# ── The bays.
for theta, bay in BAYS.items():
    n_ = bay.split()[-1]
    # Side walls (the ring's inner wall is the back wall), each with a doorway into the ring hall.
    for tag, sv in (("L", 1), ("R", -1)):
        kids += [
            bbox(f"{bay} Wall {tag} 1", "Wall", theta, (U_BACK + DOOR_U[0]) / 2, sv * (W + T / 2), DOOR_U[0] - U_BACK, T),
            bbox(f"{bay} Wall {tag} 2", "Wall", theta, (DOOR_U[1] + U1 + T) / 2, sv * (W + T / 2), U1 + T - DOOR_U[1], T),
        ]
    kids += [
        bbox(f"{bay} Rail", "Wall", theta, U1 + T / 2, 0, T, 2 * W, sz=RAIL),
        bbox(f"{bay} Floor", "Floor", theta, (U_BACK - 200 + U1) / 2, 0, U1 - U_BACK + 200, 2 * W, color=BAY_TINT, z=FLOOR - 3),
    ]
    for i, v in enumerate((PAD_W / 2 + 150, -(PAD_W / 2 + 150))):
        kids.append(bbox(f"{bay} Pad {i + 1}", "Floor", theta, U1 - 50 - PAD_DEPTH / 2, v, PAD_DEPTH, PAD_W, color=PAD_TINT, z=FLOOR - 2))
    lx, ly = polar(theta, R_IN + 450, 0)
    kids.append(label(bay, f"BAY {n_}", lx, ly, theta + 90))

    zu = (R_IN + DOCK_ZONE_OUT) / 2
    zx, zy = polar(theta, zu, 0)

    def local(u, v):    # bay-frame (u, v) -> the zone's own frame
        return f"{u - zu:.1f},{v:.1f},{FLOOR}"

    kids.append(go(f"{bay} Zone", [
        {"__type": "SpaceBox.DockZone", "__guid": g(f"{bay}/zone"), "__enabled": True,
         "Size": f"{DOCK_ZONE_OUT - R_IN},{2 * W}", "Entry": {"_type": "gameobject", "go": g(f"{bay} Entry")},
         "Parking": {"_type": "gameobject", "go": g(f"{bay} Parking")}},
    ], [
        go(f"{bay} Airlock", [{"__type": "SpaceBox.Airlock", "__guid": g(f"{bay}/airlock"), "__enabled": True,
                               "Prompt": "Spacewalk", "Range": 100, "OutsideGap": 90,
                               "OutsideMarker": {"_type": "gameobject", "go": g(f"{bay} Outer Door")}}],
           pos=local(R_IN + 250, -W + 300)),
        go(f"{bay} Outer Door", pos=local(U1 + 100, 0)),
        go(f"{bay} Entry", pos=local(R_IN + 250, 0)),
        go(f"{bay} Parking", pos=local(U1 - 50 - PAD_DEPTH / 2, PAD_W / 2 + 150)),
    ], pos=f"{zx:.1f},{zy:.1f},0", rot=yaw_rot(theta)))

interior = go("Interior", [{"__type": "SpaceBox.ShipInterior", "__guid": g("interior/si"), "__enabled": True,
                            "SpawnPoint": {"_type": "gameobject", "go": g("Bay 1 Entry")}, "FloorHeight": FLOOR,
                            "ShowGreybox": True}], kids)

# ── Hull colliders on the flight plane: the hub, ring segments with a gap at each bay's mouth, a wall behind each bay.
hull = [go("Hub Collider", [{"__type": "Sandbox.HullCollider", "__guid": g("hubcol/c"), "__enabled": True, "Type": "Cylinder",
                              "Center": "0,0,0", "Radius": HUB_R, "Height": 2000, "Slices": 16, "IsTrigger": False, "Static": False}])]
SEGMENTS = 60
seg_len = 2 * math.pi * 10700 / SEGMENTS + 60
for i in range(SEGMENTS):
    a = (i + 0.5) * 360 / SEGMENTS
    if near_bay(a, BAY_HALF + 1.5): continue
    x, y = polar(a, (6900 + 10700) / 2, 0)
    hull.append(collider_box(f"Ring Collider {i}", x, y, a, 10700 - 6900, seg_len))
for theta, bay in BAYS.items():
    x, y = polar(theta, U_BACK - 250, 0)
    hull.append(collider_box(f"{bay} Back Collider", x, y, theta, 500, 2 * W + 600))

visual = go("Visual", [{"__type": "Sandbox.ModelRenderer", "__guid": g("visual/r"), "__enabled": True, "Model": MODEL,
                        "BodyGroups": 18446744073709551615, "RenderType": "On", "Tint": TINT}],
            pos=f"0,0,{VISUAL_Z}", scale=f"{S_XY},{S_XY},{S_Z}")
root = go("Pirate Station", [
    {"__type": "Sandbox.Rigidbody", "__guid": g("rb"), "__enabled": True, "Gravity": False, "MotionEnabled": False,
     "Locking": {"X": True, "Y": True, "Z": True, "Pitch": True, "Yaw": True, "Roll": True}},
    {"__type": "SpaceBox.Ship", "__guid": g("ship"), "__enabled": True, "DisplayName": "Pirate Station",
     "Description": "A pirate den. Fly into one of its two bays.",
     "IsStatic": True, "MaxHull": 1000000, "Armor": 1000, "MaxShield": 0, "AutoFitCollider": False,
     "FootprintOverride": 10700, "Visual": {"_type": "gameobject", "go": g("Visual")}},
], [visual, interior, go("Hull", children=hull)])


def cli(t, a, ok=False):
    """Call one editor tool over sbox-cli's stdin connection (MCP JSON-RPC): the prefab JSON is too long for a command line."""
    msgs = [
        {"jsonrpc": "2.0", "id": 1, "method": "initialize",
         "params": {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "setup_pirate_station", "version": "1"}}},
        {"jsonrpc": "2.0", "method": "notifications/initialized"},
        {"jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": {"name": t, "arguments": a}},
    ]
    proc = subprocess.Popen([CLI, "--connect"], cwd=ROOT, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                            stderr=subprocess.PIPE, text=True, encoding="utf-8")
    reply = None
    for m in msgs:
        proc.stdin.write(json.dumps(m) + "\n"); proc.stdin.flush()
        if "id" not in m: continue
        for line in proc.stdout:
            msg = json.loads(line) if line.strip().startswith("{") else {}
            if msg.get("id") == m["id"]: reply = msg; break
    proc.stdin.close()
    err = proc.stderr.read(); proc.wait()
    failed = reply is None or "error" in reply or reply.get("result", {}).get("isError")
    if failed and not ok: sys.exit(json.dumps(reply) if reply else err or "no reply from the editor - is it open?")
    return not failed


def count(o): return 1 + sum(count(k) for k in o["Children"])


print(f"pirate station: {count(root)} objects, {len(kids)} interior pieces, {len(hull)} hull colliders")
if "--dry" in sys.argv: sys.exit(0)
doc = {"RootObject": root, "ResourceVersion": 2, "ShowInMenu": False, "MenuPath": None, "MenuIcon": None,
       "DontBreakAsTemplate": False, "__references": [], "__version": 2}
if not cli("create_asset", {"type": "prefab", "path": PATH, "json": json.dumps(doc)}, ok=True):
    cli("asset_write", {"path": PATH, "json": json.dumps(doc)})
print(PATH)
