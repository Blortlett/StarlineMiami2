"""
Creates/updates the trade station prefab (prefabs/stations/trade_station.prefab) through the editor:
a static Ship (can't move, can't really be destroyed) using the Station_01 model (a wheel with 4 spokes) at 1.5x real
size, ~33,300 units across, with a walkable grey-box interior and four ship docks you fly into.

    hub (12-sided)       a cross-shaped plaza with a room in each quadrant, every room opening onto the plaza:
                           Shipyard (-X,+Y)   Missions (+X,+Y)
                           Trader   (-X,-Y)   Bar & Casino (+X,-Y)
    4 spokes             a wide corridor down each (2,600 across, filling the spoke), hub to dock (~10,850 long)
    4 ring halls         curved halls between neighbouring docks, through the ring (the future housing section)
    4 spoke ends         ship docks in the ring: open to space on the outside, 3 marked pads (each fits the biggest
                         player ship) and a walkway along the hub side; a dock airlock; Dock 1 (-X) faces the spawn

The model is raised so the flight plane (z 0) runs through the ring band: ships fly into a dock at z 0 above its
floor (z -400). The hull collider is built from pieces (hub cylinder, spoke boxes, ring segments) with a gap at each
dock's mouth, so ships can fly in but not through the ring anywhere else.

Station-local axes: +X forward, +Y left; angles are yaw, counter-clockwise from +X. Only the trader does anything yet.

Usage (editor open):  python Tools/setup_station.py
"""
import json, math, os, subprocess, sys, uuid

ENGINE = os.environ.get("FACEPUNCH_ENGINE", r"C:\Program Files (x86)\Steam\steamapps\common\sbox")
CLI = os.path.join(ENGINE, "bin", "managed", "sbox-cli.exe")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PATH = "prefabs/stations/trade_station.prefab"

MODEL = "models/props/sm_ship_station_01.vmdl"   # real size: 22,180 across; body z ~-1,960..-5,580 (antennas to +54)
S = 1.5                     # model scale
VISUAL_Z = 4940             # raise the model: body z ~+2,000..-3,430, so z 0 (the flight plane) is inside the ring band

# Model measurements at real size (top-down and cross-section shots), scaled.
RING_IN, RING_OUT = 8800 * S, 11087 * S          # ring band 13,200..16,630
SPOKE_HALF = 950 * S                              # 1,425
HUB_R = 1740 * S                                  # 2,610

FLOOR = -400                # walkable floor; ships hover above it at z 0
T = 24                      # wall thickness
H = 150                     # wall height (top at -250, under a parked ship)
RAIL = 40                   # the dock's open edge: a low rail walkers can't cross, ships fly over

A = 2450                    # hub inner apothem (12-gon, flats facing the spokes)
P = 500                     # plaza arm half-width
DOOR0, DOOR1 = 800, 1100    # room doorways: this far from the middle, along each plaza wall
C = 1300                    # corridor half-width: the spoke corridors fill the spoke tube (half-width 1,425)
U0, U1, W = 13300, 16050, 4120      # dock (spoke frame): hub-side wall, open edge, half-width (its outer corners stay inside the ring)
DOCK_ZONE_OUT = 17200       # the dock zone reaches past the ring's outer face, so the roof hides as you fly in
PAD_DEPTH, PAD_W = 2000, 2500       # 3 pads; the biggest player ship (Bomber) is ~1,730 x 2,370

ROOMS = {   # quadrant (sign x, sign y): (key, label, tint)
    (-1, 1): ("Shipyard", "SHIPYARD", "0.18,0.34,0.30,1"),
    (1, 1): ("Missions", "MISSIONS", "0.40,0.22,0.20,1"),
    (-1, -1): ("Trader", "TRADER", "0.38,0.33,0.16,1"),
    (1, -1): ("Bar", "BAR & CASINO", "0.30,0.20,0.40,1"),
}
DOCKS = {180: "Dock 1", 90: "Dock 2", 0: "Dock 3", 270: "Dock 4"}
PAD_TINT = "0.22,0.28,0.36,1"

# The ring between the docks (future housing): a curved hall from R_IN to R_OUT. R_IN is picked so the inner arc meets the
# dock's end wall just past its hub-side wall (sqrt(R_IN^2 - W^2) > U0); R_OUT stays inside the ring's outer face.
R_IN, R_OUT = 14000, 16400
RING_STEP = 2.0             # degrees per wall segment
RING_TINT = "0.24,0.22,0.20,1"
RING_NAMES = {45: "Ring NE", 135: "Ring NW", 225: "Ring SW", 315: "Ring SE"}   # by the angle of the section's middle


def g(n): return str(uuid.uuid5(uuid.NAMESPACE_URL, "spacebox/station/" + n))


def yaw_rot(deg):
    r = math.radians(deg) / 2
    return f"0,0,{math.sin(r):.6f},{math.cos(r):.6f}"


def polar(theta, u, v):
    """Station-local XY of a point u along the spoke at `theta` and v to its left."""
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


def sbox(name, kind, theta, u, v, su, sv, **kw):
    """A box in a spoke's frame: centre (u, v), size su along the spoke, sv across it."""
    x, y = polar(theta, u, v)
    return ibox(name, kind, x, y, theta, su, sv, **kw)


def seg(name, x0, y0, x1, y1, sz=H):
    """A wall from one point to another (station-local XY)."""
    length = math.hypot(x1 - x0, y1 - y0)
    return ibox(name, "Wall", (x0 + x1) / 2, (y0 + y1) / 2, math.degrees(math.atan2(y1 - y0, x1 - x0)), length + T, T, sz)


def label(key, text, x, y, scale=1.2):
    return go(f"Label {key}", [{"__type": "Sandbox.TextRenderer", "__guid": g(f"label/{key}/t"), "__enabled": True,
                                "Text": text, "FontSize": 64, "FontWeight": 800, "Scale": scale,
                                "Color": "1,1,1,0.55", "HorizontalAlignment": "Center", "VerticalAlignment": "Center"}],
              pos=f"{x:.1f},{y:.1f},{FLOOR + 6}", rot="0,0.707107,0,0.707107")   # lying on the floor face up, +X at the top


def collider_box(name, x, y, yaw, sx, sy, sz=2000):
    return go(name, [{"__type": "Sandbox.BoxCollider", "__guid": g(name + "/c"), "__enabled": True,
                      "Center": "0,0,0", "Scale": f"{sx:.1f},{sy:.1f},{sz}", "IsTrigger": False, "Static": False}],
              pos=f"{x:.1f},{y:.1f},0", rot=yaw_rot(yaw))


kids = []

# ── Hub: a 12-sided wall (flats facing 0, 30, 60 ... degrees), with a doorway in each spoke's flat.
side = 2 * A * math.tan(math.radians(15))
for theta in range(0, 360, 30):
    if theta in DOCKS:
        # The corridor is wider than the hub's flat: this wall runs past the flat's corners out to the corridor walls,
        # leaving a doorway as wide as the plaza arm.
        part = C + T - P
        for tag, s in (("A", 1), ("B", -1)):
            kids.append(sbox(f"Hub Wall {theta} {tag}", "Wall", theta, A + T / 2, s * (P + part / 2), T, part))
    else:
        kids.append(sbox(f"Hub Wall {theta}", "Wall", theta, A + T / 2, 0, T, side + T * 1.2))
for i, theta in enumerate(range(0, 180, 30)):   # six bands through the middle cover the 12-gon exactly
    kids.append(sbox(f"Hub Floor {theta}", "Floor", theta, 0, 0, 2 * A, side, z=FLOOR - 4 - i * 0.2))
kids.append(label("Plaza", "PLAZA", 0, 0))

# Rooms: each quadrant between the plaza's arms, walled off with a doorway onto each arm.
EDGE = A + 20   # walls run just into the hub wall
for (sx, sy), (key, text, tint) in ROOMS.items():
    kids += [
        # wall along x = sx*P (beside the +-Y arm), doorway between DOOR0 and DOOR1 out from the middle
        seg(f"{key} Wall X 1", sx * P, sy * P, sx * P, sy * DOOR0),
        seg(f"{key} Wall X 2", sx * P, sy * DOOR1, sx * P, sy * EDGE),
        # wall along y = sy*P (beside the +-X arm)
        seg(f"{key} Wall Y 1", sx * P, sy * P, sx * DOOR0, sy * P),
        seg(f"{key} Wall Y 2", sx * DOOR1, sy * P, sx * EDGE, sy * P),
        ibox(f"{key} Floor", "Floor", sx * 1137, sy * 1137, 0, 1226, 1226, color=tint, z=FLOOR - 3),
        label(key, text, sx * 1350, sy * 1350, 1.4),
    ]

# ── Spokes and docks.
for theta, dock in DOCKS.items():
    n = dock.split()[-1]
    kids += [
        sbox(f"{dock} Corridor Wall L", "Wall", theta, (A + U0) / 2, C + T / 2, U0 - A, T),
        sbox(f"{dock} Corridor Wall R", "Wall", theta, (A + U0) / 2, -C - T / 2, U0 - A, T),
        sbox(f"{dock} Corridor Floor", "Floor", theta, (A + T + U0 - T) / 2, 0, U0 - A - 2 * T, 2 * C),
    ]
    # The dock itself: hub-side wall with the corridor doorway, two end walls, a low rail along the open edge.
    part = W + T - C
    kids += [
        sbox(f"{dock} Wall Inner L", "Wall", theta, U0 - T / 2, C + part / 2, T, part),
        sbox(f"{dock} Wall Inner R", "Wall", theta, U0 - T / 2, -C - part / 2, T, part),
    ]
    # End walls, open where the ring hall comes in (between where its inner and outer arcs cross the end wall's line).
    ri, ro = math.sqrt(R_IN ** 2 - W ** 2), math.sqrt(R_OUT ** 2 - W ** 2)
    for tag, sv in (("L", 1), ("R", -1)):
        kids += [
            sbox(f"{dock} Wall End {tag} 1", "Wall", theta, (U0 - T + ri) / 2, sv * (W + T / 2), ri - U0 + T, T),
            sbox(f"{dock} Wall End {tag} 2", "Wall", theta, (ro + U1 + T) / 2, sv * (W + T / 2), U1 + T - ro, T),
        ]
    kids += [
        sbox(f"{dock} Rail", "Wall", theta, U1 + T / 2, 0, T, 2 * W, sz=RAIL),
        sbox(f"{dock} Floor", "Floor", theta, (U0 + U1) / 2, 0, U1 - U0, 2 * W),
    ]
    for i, v in enumerate((-(PAD_W + 300), 0, PAD_W + 300)):
        kids.append(sbox(f"{dock} Pad {i + 1}", "Floor", theta, U1 - 50 - PAD_DEPTH / 2, v, PAD_DEPTH, PAD_W, color=PAD_TINT, z=FLOOR - 3))
    lx, ly = polar(theta, U0 + 375, 0)
    kids.append(label(dock, f"DOCK {n}", lx, ly, 1.4))

    # Dock zone (centred between the hub-side wall and DOCK_ZONE_OUT, facing out along the spoke) with its airlock,
    # the airlock's outer door just past the rail (spacewalkers float in to it), and where you stand when you step off your ship.
    zu = (U0 + DOCK_ZONE_OUT) / 2
    zx, zy = polar(theta, zu, 0)

    def local(u, v):    # spoke-frame (u, v) -> the zone's own frame
        return f"{u - zu:.1f},{v:.1f},{FLOOR}"

    kids.append(go(f"{dock} Zone", [
        {"__type": "SpaceBox.DockZone", "__guid": g(f"{dock}/zone"), "__enabled": True,
         "Size": f"{DOCK_ZONE_OUT - U0},{2 * W}", "Entry": {"_type": "gameobject", "go": g(f"{dock} Entry")}},
    ], [
        go(f"{dock} Airlock", [{"__type": "SpaceBox.Airlock", "__guid": g(f"{dock}/airlock"), "__enabled": True,
                                "Prompt": "Spacewalk", "Range": 100, "OutsideGap": 90,
                                "OutsideMarker": {"_type": "gameobject", "go": g(f"{dock} Outer Door")}}],
           pos=local(U0 + 150, -1400)),
        go(f"{dock} Outer Door", pos=local(U1 + 100, 0)),   # over the mouth, within tether reach of a ship parked outside
        go(f"{dock} Entry", pos=local(U0 + 200, 0)),
    ], pos=f"{zx:.1f},{zy:.1f},0", rot=yaw_rot(theta)))

# ── Ring halls between the docks: inner and outer curved walls (straight segments) and a floor, open at both ends onto
# the neighbouring docks. One open hall for now; the housing goes in later.
def arc_points(r, a0, a1):
    n = max(1, round((a1 - a0) / RING_STEP))
    return [polar(a0 + (a1 - a0) * i / n, r, 0) for i in range(n + 1)]


for mid, name in RING_NAMES.items():
    for r, tag in ((R_IN, "Inner"), (R_OUT, "Outer")):
        half = 45 - math.degrees(math.asin(W / r))      # each end on the neighbouring dock's end-wall line
        pts = arc_points(r, mid - half, mid + half)
        for i in range(len(pts) - 1):
            kids.append(seg(f"{name} Wall {tag} {i}", *pts[i], *pts[i + 1]))
    half = 45 - math.degrees(math.asin(W / R_OUT))
    n = max(1, round(2 * half / RING_STEP))
    chord = 2 * R_OUT * math.sin(math.radians(half / n)) + 40
    for i in range(n):
        a = mid - half + (i + 0.5) * 2 * half / n
        x, y = polar(a, (R_IN + R_OUT) / 2, 0)
        kids.append(ibox(f"{name} Floor {i}", "Floor", x, y, a, R_OUT - R_IN, chord, color=RING_TINT, z=FLOOR - 5 - (i % 2) * 0.3))
    lx, ly = polar(mid, (R_IN + R_OUT) / 2, 0)
    kids.append(label(name, "HOUSING", lx, ly, 1.4))

# ── Trader: behind a counter in the trader room's far corner, facing the middle.
tq = 225
cx, cy = polar(tq, 1975, 0)
tx, ty = polar(tq, 2045, 0)
kids += [
    ibox("Counter", "Wall", cx, cy, tq, 30, 320, 60),
    go("Trader", [
        {"__type": "SpaceBox.Trader", "__guid": g("trader/t"), "__enabled": True, "Prompt": "Trade", "Range": 150},
        {"__type": "Sandbox.SkinnedModelRenderer", "__guid": g("trader/m"), "__enabled": True,
         "Model": "models/citizen/citizen.vmdl", "BodyGroups": 18446744073709551615, "RenderType": "On", "Tint": "1,1,1,1"},
    ], pos=f"{tx:.1f},{ty:.1f},{FLOOR}", rot=yaw_rot(tq + 180)),
]

interior = go("Interior", [{"__type": "SpaceBox.ShipInterior", "__guid": g("interior/si"), "__enabled": True,
                            "SpawnPoint": {"_type": "gameobject", "go": g("Dock 1 Entry")}, "FloorHeight": FLOOR,
                            "ShowGreybox": True}], kids)

# ── Hull collider pieces (all on the flight plane): hub cylinder, spokes, ring segments with a gap at each dock's mouth,
# and a back wall behind each dock so the gap is a pocket, not a way through the ring.
hull = [go("Hub Collider", [{"__type": "Sandbox.HullCollider", "__guid": g("hubcol/c"), "__enabled": True, "Type": "Cylinder",
                              "Center": "0,0,0", "Radius": HUB_R, "Height": 2000, "Slices": 16, "IsTrigger": False, "Static": False}])]
for theta in DOCKS:
    u = (HUB_R + U0) / 2
    x, y = polar(theta, u, 0)
    hull.append(collider_box(f"Spoke Collider {theta}", x, y, theta, U0 - HUB_R, 2 * SPOKE_HALF))
    half_mouth = U0 * math.tan(math.radians(15))
    x, y = polar(theta, U0 - 250, 0)
    hull.append(collider_box(f"Dock Back Collider {theta}", x, y, theta, 500, 2 * half_mouth + 400))
SEGMENTS = 72
seg_len = 2 * math.pi * RING_OUT / SEGMENTS + 60
for i in range(SEGMENTS):
    a = (i + 0.5) * 360 / SEGMENTS
    if any(abs((a - d + 180) % 360 - 180) < 15 + 180 / SEGMENTS for d in DOCKS):
        continue    # the dock's mouth: 30 degrees of ring left open
    x, y = polar(a, (RING_IN + RING_OUT) / 2, 0)
    hull.append(collider_box(f"Ring Collider {i}", x, y, a, RING_OUT - RING_IN, seg_len))

visual = go("Visual", [{"__type": "Sandbox.ModelRenderer", "__guid": g("visual/r"), "__enabled": True, "Model": MODEL,
                        "BodyGroups": 18446744073709551615, "RenderType": "On", "Tint": "0.85,0.9,1,1"}],
            pos=f"0,0,{VISUAL_Z}", scale=f"{S},{S},{S}")
root = go("Trade Station", [
    {"__type": "Sandbox.Rigidbody", "__guid": g("rb"), "__enabled": True, "Gravity": False, "MotionEnabled": False,
     "Locking": {"X": True, "Y": True, "Z": True, "Pitch": True, "Yaw": True, "Roll": True}},
    {"__type": "SpaceBox.Ship", "__guid": g("ship"), "__enabled": True, "DisplayName": "Trade Station",
     "Description": "Fly into a dock, step off your ship, walk to the hub and sell to the trader.",
     "IsStatic": True, "MaxHull": 1000000, "Armor": 1000, "MaxShield": 0, "AutoFitCollider": False,
     "FootprintOverride": round(RING_OUT), "Visual": {"_type": "gameobject", "go": g("Visual")}},
    # Police ring outside the hull; crimes seen out to 26,000.
    {"__type": "SpaceBox.PoliceStation", "__guid": "f5f78584-8721-43a1-8289-1ad5791a4a80", "__enabled": True,
     "PatrolRadius": 20000, "PoliceRange": 26000},
], [visual, interior, go("Hull", children=hull)])
doc = {"RootObject": root, "ResourceVersion": 2, "ShowInMenu": False, "MenuPath": None, "MenuIcon": None,
       "DontBreakAsTemplate": False, "__references": [], "__version": 2}


def cli(t, a, ok=False):
    """Call one editor tool over sbox-cli's stdin connection (MCP JSON-RPC): the prefab JSON is too long for a command line."""
    msgs = [
        {"jsonrpc": "2.0", "id": 1, "method": "initialize",
         "params": {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "setup_station", "version": "1"}}},
        {"jsonrpc": "2.0", "method": "notifications/initialized"},
        {"jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": {"name": t, "arguments": a}},
    ]
    # Keep stdin open until our reply arrives: closing it ends the connection (and any call still in flight).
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


if not cli("create_asset", {"type": "prefab", "path": PATH, "json": json.dumps(doc)}, ok=True):
    cli("asset_write", {"path": PATH, "json": json.dumps(doc)})
print(PATH)
