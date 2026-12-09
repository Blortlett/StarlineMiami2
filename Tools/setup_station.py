"""
Creates/updates the trade station prefab (prefabs/stations/trade_station.prefab) through the editor:
a static Ship (can't move, can't really be destroyed) using the Station_01 model (a wheel with 4 spokes) at 1.5x real
size, ~33,300 units across, with a walkable grey-box interior and four ship docks you fly into.

    hub (12-sided)       a cross-shaped plaza with a room in each quadrant, every room opening onto the plaza:
                           Shipyard (-X,+Y)   Missions (+X,+Y)
                           Trader   (-X,-Y)   Bar & Casino (+X,-Y)
    4 spokes             a wide corridor down each (2,600 across, filling the spoke), hub to dock (~10,850 long)
    4 ring halls         curved housing blocks between neighbouring docks: a road down the middle, a row of houses on
                         each side cut into 3 blocks by cross alleys; houses of a few rooms, 1-2 doors onto the road
    4 spoke ends         ship docks in the ring: open to space on the outside, 3 marked pads (each fits the biggest
                         player ship) and a walkway along the hub side; a dock airlock; Dock 1 (-X) faces the spawn

The model is raised so the flight plane (z 0) runs through the ring band: ships fly into a dock at z 0 above its
floor (z -400). The hull collider is built from pieces (hub cylinder, spoke boxes, ring segments) with a gap at each
dock's mouth, so ships can fly in but not through the ring anywhere else.

Station-local axes: +X forward, +Y left; angles are yaw, counter-clockwise from +X. The trader buys your goods; the mission broker
hands out quests; the ship dealer sells ships.

Usage (editor open):  python Tools/setup_station.py
"""
import json, math, os, random, re, subprocess, sys, time, uuid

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

# Horizontal elevators: two side-by-side lanes down each spoke corridor (one starts at the hub, one at the dock), each a
# walled lane with a car on a track (SpaceBox.HorizontalElevator builds the car, gates and buttons at runtime).
LIFT_V = 400                # lane centres this far either side of the corridor's middle
LIFT_IN, LIFT_OUT = A + T + 350, U0 - 350   # track ends (spoke frame): room to walk round the lane ends
LIFT_CAR_L, LIFT_CAR_W, LIFT_HALF = 500, 400, 210   # car length and width; the lane's inner half-width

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
RING_TINT = "0.10,0.10,0.11,1"     # the road and alleys: dark
RING_NAMES = {45: "Ring NE", 135: "Ring NW", 225: "Ring SW", 315: "Ring SE"}   # by the angle of the section's middle

# Housing in the ring halls (a slum / city block): across the hall, a row of houses against the inner wall, a road down
# the middle and a row against the outer wall; two cross alleys cut each row into three blocks. Each block is a run of
# houses (party walls between them, no doors), each house a few rooms that only open onto each other, with 1 (sometimes 2)
# doors onto the road and, at a block's end, sometimes a side door onto the alley. Generated from a fixed seed per hall.
ROAD_IN, ROAD_OUT = 14850, 15550    # the road: inner row R_IN..ROAD_IN, outer row ROAD_OUT..R_OUT (850 deep each)
ENTRY = 1.6                 # degrees of open floor where a hall meets each dock, before the first block
ALLEY = 600                 # cross alley width (at the road's middle)
HOUSE_W = (950, 1500)       # house width along the hall (at its road-side wall)
ROOM_MIN = 360              # smallest room side
DOOR = 140                  # doorway width (characters have radius 16)
WALL_STEP = 2.0             # degrees per straight piece of a curved wall
WAREHOUSE_TINT = "0.27,0.27,0.25,1"   # one warehouse per block (two front doors, bays with wide openings, back offices)
HALL_HOUSE_W = 1150         # houses at least this wide get a hallway down the middle instead of random splits
HALL_W = 160                # hallway width
WIDE = 280                  # opening between warehouse bays
# The slums (SLUM_HALLS): long skinny houses, each running the full depth from the road to the hall wall, 2-3 rooms one
# behind the other. Some are wrecked (front blown open, holes through the party walls, rubble, no power) and some looted.
SLUM_HALLS = ("Ring SE",)
SLUM_HOUSE_W = (300, 430)
SLUM_TINTS = ["0.30,0.24,0.20,1", "0.22,0.26,0.24,1", "0.28,0.22,0.26,1", "0.22,0.24,0.30,1", "0.32,0.30,0.20,1",
              "0.26,0.26,0.26,1"]
RUIN_TINT = "0.15,0.14,0.13,1"
SLUM_RUIN, SLUM_LOOTED = 0.15, 0.3      # shares of wrecked and looted houses; the rest are lived in
# The warzone (WAR_HALLS): built like the slums but with a mix of house widths, most of them wrecked (more walls blown
# away), the rest standing empty; nothing furnished, debris, scorch marks and small fires everywhere.
WAR_HALLS = ("Ring NE", "Ring SW")
WAR_HOUSE_W = (340, 720)
WAR_RUIN = 0.6
HOUSE_TINTS = ["0.45,0.30,0.20,1", "0.22,0.38,0.30,1", "0.40,0.24,0.36,1", "0.24,0.30,0.48,1", "0.48,0.42,0.18,1",
               "0.42,0.20,0.18,1", "0.30,0.40,0.42,1"]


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
kids.append(go("Plaza Spawn", pos=f"-300,0,{FLOOR}"))   # where you spawn (station start), just off the label, facing +X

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
    # Elevator lanes: fences either side of each track, then the elevator itself at the track's hub end.
    for lane, sv in (("A", 1), ("B", -1)):
        lv = sv * LIFT_V
        for side in (1, -1):
            kids.append(sbox(f"{dock} Lift {lane} Fence {side}", "Wall", theta, (LIFT_IN + LIFT_OUT) / 2,
                             lv + side * (LIFT_HALF + T / 2), LIFT_OUT - LIFT_IN, T))
        lx, ly = polar(theta, LIFT_IN, lv)
        kids.append(go(f"{dock} Lift {lane}", [
            {"__type": "SpaceBox.HorizontalElevator", "__guid": g(f"{dock}/lift/{lane}"), "__enabled": True,
             "Length": LIFT_OUT - LIFT_IN, "CarLength": LIFT_CAR_L, "CarWidth": LIFT_CAR_W, "LaneHalfWidth": LIFT_HALF,
             "TopSpeed": 2500, "Acceleration": 1500, "StartAtFar": sv < 0, "NearName": "the hub", "FarName": dock},
        ], pos=f"{lx:.1f},{ly:.1f},{FLOOR}", rot=yaw_rot(theta)))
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
         "Size": f"{DOCK_ZONE_OUT - U0},{2 * W}", "Entry": {"_type": "gameobject", "go": g(f"{dock} Entry")},
         "Parking": {"_type": "gameobject", "go": g(f"{dock} Parking")}},
    ], [
        go(f"{dock} Airlock", [{"__type": "SpaceBox.Airlock", "__guid": g(f"{dock}/airlock"), "__enabled": True,
                                "Prompt": "Spacewalk", "Range": 100, "OutsideGap": 90,
                                "OutsideMarker": {"_type": "gameobject", "go": g(f"{dock} Outer Door")}}],
           pos=local(U0 + 150, -1400)),
        go(f"{dock} Outer Door", pos=local(U1 + 100, 0)),   # over the mouth, within tether reach of a ship parked outside
        go(f"{dock} Entry", pos=local(U0 + 200, 0)),
        go(f"{dock} Parking", pos=local(U1 - 50 - PAD_DEPTH / 2, 0)),   # the middle pad (an unclaimed ship parks here)
    ], pos=f"{zx:.1f},{zy:.1f},0", rot=yaw_rot(theta)))

# ── Ring halls between the docks: inner and outer curved walls (straight segments) and a floor, open at both ends onto
# the neighbouring docks. One open hall for now; the housing goes in later.
def arc_points(r, a0, a1):
    n = max(1, round((a1 - a0) / RING_STEP))
    return [polar(a0 + (a1 - a0) * i / n, r, 0) for i in range(n + 1)]


class Walls:
    """Curved-world wall builder: arc walls (constant radius) and radial walls (constant angle), with door gaps."""

    def __init__(self, prefix):
        self.prefix, self.n, self.out = prefix, 0, []

    def _seg(self, x0, y0, x1, y1):
        self.n += 1
        self.out.append(seg(f"{self.prefix} W{self.n}", x0, y0, x1, y1))

    @staticmethod
    def _solid(lo, hi, gaps):
        """Solid stretches of [lo, hi] left after cutting out the gaps ((centre, half-width) in the same units)."""
        cuts = sorted((c - h, c + h) for c, h in gaps)
        parts, at = [], lo
        for a, b in cuts:
            if a > at: parts.append((at, min(a, hi)))
            at = max(at, b)
        if at < hi: parts.append((at, hi))
        return [(a, b) for a, b in parts if b - a > 1e-6]

    def arc(self, r, a0, a1, doors=()):
        """Wall at radius r from angle a0 to a1 (degrees); doors = angles of doorway centres."""
        half = math.degrees(DOOR / 2 / r)       # a door may be (angle, half-width in units) for a wider gap
        gaps = [(d[0], math.degrees(d[1] / r)) if isinstance(d, tuple) else (d, half) for d in doors]
        for b0, b1 in self._solid(a0, a1, gaps):
            n = max(1, math.ceil((b1 - b0) / WALL_STEP))
            pts = [polar(b0 + (b1 - b0) * i / n, r, 0) for i in range(n + 1)]
            for i in range(n): self._seg(*pts[i], *pts[i + 1])

    def radial(self, a, r0, r1, doors=(), half=DOOR / 2):
        """Wall at angle a from radius r0 to r1; doors = radii of doorway centres (half = half the doorway's width)."""
        for b0, b1 in self._solid(r0, r1, [d if isinstance(d, tuple) else (d, half) for d in doors]):
            self._seg(*polar(a, b0, 0), *polar(a, b1, 0))


def housing(name, mid, rng):
    """The houses, road walls and alleys of one ring hall centred on angle `mid`."""
    w = Walls(f"{name} House")
    floors = []
    war = name in WAR_HALLS
    slum = name in SLUM_HALLS or war
    lo = mid - (45 - math.degrees(math.asin(W / R_IN))) + ENTRY     # blocks fit inside the inner arc's span
    hi = mid + (45 - math.degrees(math.asin(W / R_IN))) - ENTRY
    alley = math.degrees(ALLEY / ((ROAD_IN + ROAD_OUT) / 2))
    block = (hi - lo - 2 * alley) / 3
    house_no = 0
    prev_tint = None
    houses = []
    info = {"lo": lo, "hi": hi, "block": block, "alley": alley, "houses": [], "front": [], "side": []}
    cur = None      # the house being split: its rooms (a0, a1, r0, r1) and doors, for the StationHouse tag

    def split(a0, a1, r0, r1, doors, levels, tint):
        """Split a house rectangle into rooms with a door in every new wall. doors: ('a', angle) on arc walls and
        ('r', radius) on radial walls, which a new wall must keep clear of."""
        rm = (r0 + r1) / 2
        width = math.radians(a1 - a0) * rm
        depth = r1 - r0
        clear = DOOR / 2 + 70
        for attempt in range(16 if levels > 0 else 0):
            radial_first = (width >= depth) != (attempt % 2 == 1)    # the long way first, then alternate
            if radial_first and width >= 2 * ROOM_MIN:      # a radial wall across the house
                at = rng.uniform(a0 + math.degrees(ROOM_MIN / rm), a1 - math.degrees(ROOM_MIN / rm))
                if any(k == 'a' and abs(math.radians(at - p)) * rm < clear for k, p in doors): continue
                d = rng.uniform(r0 + DOOR / 2 + 50, r1 - DOOR / 2 - 50)
                w.radial(at, r0, r1, [d])
                cur["doors"].append(("r", at, d))
                split(a0, at, r0, r1, [x for x in doors if x[0] == 'r' or x[1] < at] + [('r', d)], levels - 1, tint)
                split(at, a1, r0, r1, [x for x in doors if x[0] == 'r' or x[1] > at] + [('r', d)], levels - 1, tint)
                return
            if not radial_first and depth >= 2 * ROOM_MIN:  # an arc wall along the house
                at = rng.uniform(r0 + ROOM_MIN, r1 - ROOM_MIN)
                if any(k == 'r' and abs(at - p) < clear for k, p in doors): continue
                half = math.degrees((DOOR / 2 + 50) / at)
                d = rng.uniform(a0 + half, a1 - half)
                w.arc(at, a0, a1, [d])
                cur["doors"].append(("a", d, at))
                split(a0, a1, r0, at, [x for x in doors if x[0] == 'a' or x[1] < at] + [('a', d)], levels - 1, tint)
                split(a0, a1, at, r1, [x for x in doors if x[0] == 'a' or x[1] > at] + [('a', d)], levels - 1, tint)
                return
        add_room(a0, a1, r0, r1, tint)

    def add_room(a0, a1, r0, r1, tint, role=None):
        """A room: a tinted floor tile (a box on the chord: the curve's bulge over a room is a few units)."""
        cur["rooms"].append((a0, a1, r0, r1))
        if role: cur["fixed"][len(cur["rooms"]) - 1] = role
        rm = (r0 + r1) / 2
        x, y = polar((a0 + a1) / 2, rm, 0)
        floors.append(ibox(f"{name} Room {len(floors)}", "Floor", x, y, (a0 + a1) / 2, r1 - r0 - T,
                           2 * rm * math.sin(math.radians(a1 - a0) / 2) - T, color=tint, z=FLOOR - 3))

    def door_in(a0, a1, r):
        """A doorway angle in an arc wall at radius r spanning a0..a1, clear of both ends."""
        m = math.degrees((DOOR / 2 + 50) / r)
        return rng.uniform(a0 + m, a1 - m)

    def hall_house(a0, a1, r0, r1, fronts, road, row, tint):
        """A bigger house: a front band of one or two rooms on the road, a hallway along the middle, two back rooms off
        it, and a full-depth room at the hallway's far end. False (and nothing built) if it can't fit round the doors."""
        rm = (r0 + r1) / 2
        clear = DOOR / 2 + 70
        front = rng.uniform(290, 340)
        f_at = r1 - front if row == 0 else r0 + front              # front band / hallway
        h_at = f_at - HALL_W if row == 0 else f_at + HALL_W         # hallway / back band
        fb = (f_at, r1) if row == 0 else (r0, f_at)                 # radial extent of each band
        hb = tuple(sorted((f_at, h_at)))
        bb = (r0, h_at) if row == 0 else (h_at, r1)
        hc = (hb[0] + hb[1]) / 2
        sides = dict(cur["side"])
        ends = [0, 1]
        rng.shuffle(ends)
        for end in ends:
            fw = math.degrees(rng.uniform(380, 470) / rm)
            a_far = a0 + fw if end == 0 else a1 - fw
            s0, s1 = (a_far, a1) if end == 0 else (a0, a_far)       # the hallway's span
            near = a1 if end == 0 else a0                            # the house edge the hallway starts at
            rem = math.radians(s1 - s0) * rm
            if rem < 2 * (ROOM_MIN - 20): continue
            if any(abs(math.radians(f - a_far)) * road < clear for f in fronts): continue
            if near in sides and min(abs(sides[near] - f_at), abs(sides[near] - h_at)) < DOOR / 2 + 30: continue
            # The back band splits in two; the front band too if it's long, keeping clear of the front doors.
            m = math.degrees((ROOM_MIN - 20) / rm)
            ab = rng.uniform(s0 + m, s1 - m)
            fsplit = []
            if rem >= 840:
                for _ in range(10):
                    af = rng.uniform(s0 + math.degrees(400 / rm), s1 - math.degrees(400 / rm))
                    if all(abs(math.radians(f - af)) * road >= clear for f in fronts): fsplit = [af]; break
            # Build it.
            w.radial(a_far, r0, r1, [hc])
            cur["doors"].append(("r", a_far, hc))
            far = (a0, a_far) if end == 0 else (a_far, a1)
            add_room(far[0], far[1], r0, r1, tint)
            add_room(s0, s1, hb[0], hb[1], tint, "hall")
            for band, at in ((fb, f_at), (bb, h_at)):
                cuts = [s0] + (fsplit if band is fb else [ab]) + [s1]
                for c in cuts[1:-1]: w.radial(c, *band)
                ds = []
                for k in range(len(cuts) - 1):
                    add_room(cuts[k], cuts[k + 1], band[0], band[1], tint)
                    ds.append(door_in(cuts[k], cuts[k + 1], at))
                    cur["doors"].append(("a", ds[-1], at))
                w.arc(at, s0, s1, ds)
            return True
        return False

    def slum_house(a0, a1, r0, r1, row, tint, ruin, gone=0.3):
        """Rooms one behind the other from the road back: a front room, maybe a small middle one, a back room. Each
        cross wall has a doorway; in a wreck they're wider, or the wall is gone."""
        sizes = [rng.uniform(380, 480)] if rng.random() < 0.35 else [rng.uniform(300, 360), rng.uniform(190, 250)]
        roles = ["den"] + (["sbed"] if len(sizes) == 1 else [rng.choice(("sbath", "skitchen", "sbath")), "sbed"])
        walls, at = [], (r1 if row == 0 else r0)
        for d in sizes:
            at += -d if row == 0 else d
            walls.append(at)
        edges = [r1 if row == 0 else r0] + walls + [r0 if row == 0 else r1]
        for k in range(len(edges) - 1):
            lo_r, hi_r = sorted((edges[k], edges[k + 1]))
            add_room(a0, a1, lo_r, hi_r, tint, roles[k])
        for at in walls:
            d = door_in(a0, a1, at)
            cur["doors"].append(("a", d, at))
            if not ruin:
                w.arc(at, a0, a1, [d])
                cur["exits"].append(("a", d, at, False))     # gets a door (a wreck's doorways are too wide, or the wall's gone)
            elif rng.random() > gone: w.arc(at, a0, a1, [(d, rng.uniform(90, 140))])

    def warehouse(a0, a1, r0, r1, fronts, road, row, tint):
        """Bays across the warehouse with wide openings between them, and small offices walled off at the back of one
        or two bays (a bay at least 760 wide gets two offices side by side)."""
        rm = (r0 + r1) / 2
        width = math.radians(a1 - a0) * rm
        k = max(2, round(width / 720))
        cuts = [a0]
        for i in range(1, k):
            for _ in range(20):
                c = a0 + (a1 - a0) * (i / k + rng.uniform(-0.06, 0.06))
                if all(abs(math.radians(f - c)) * road >= WIDE / 2 + 40 for f in fronts): cuts.append(c); break
        cuts.append(a1)
        bays = list(range(len(cuts) - 1))
        od = rng.uniform(300, 350)
        o_at = r0 + od if row == 0 else r1 - od                    # office wall radius
        sides = dict(cur["side"])
        ok = [b for b in bays if not any(abs(sides.get(e, -1e9) - o_at) < DOOR / 2 + 30 for e in (cuts[b], cuts[b + 1]))]
        offices = set(rng.sample(ok, min(len(ok), rng.choice((1, 2, 2)))))
        for b in bays:
            ba0, ba1 = cuts[b], cuts[b + 1]
            main = (o_at, r1) if row == 0 and b in offices else (r0, o_at) if b in offices else (r0, r1)
            add_room(ba0, ba1, main[0], main[1], tint)
            if b in offices:
                ob = (r0, o_at) if row == 0 else (o_at, r1)
                oc = [ba0, ba1]
                if math.radians(ba1 - ba0) * rm >= 760:
                    oc.insert(1, rng.uniform(ba0 + (ba1 - ba0) * 0.4, ba0 + (ba1 - ba0) * 0.6))
                    w.radial(oc[1], *ob)
                ds = []
                for j in range(len(oc) - 1):
                    add_room(oc[j], oc[j + 1], ob[0], ob[1], tint, "office" if j == 0 else "bathroom")
                    ds.append(door_in(oc[j], oc[j + 1], o_at))
                    cur["doors"].append(("a", ds[-1], o_at))
                w.arc(o_at, ba0, ba1, ds)
        for b in range(1, len(cuts) - 1):       # the walls between bays: one wide opening, kept off any office
            c = cuts[b]
            if {b - 1, b} & offices: lo_r, hi_r = (o_at, r1) if row == 0 else (r0, o_at)
            else: lo_r, hi_r = r0 + 60, r1 - 60
            d = rng.uniform(lo_r + WIDE / 2 + 30, hi_r - WIDE / 2 - 30)
            w.radial(c, r0, r1, [d], WIDE / 2)
            cur["doors"].append(("r", c, d))
            cur["wide"] += [polar(c, d - 100, 0), polar(c, d + 100, 0)]    # so the dressing keeps the whole opening clear

    for row, (r0, r1, road) in enumerate(((R_IN, ROAD_IN, ROAD_IN), (ROAD_OUT, R_OUT, ROAD_OUT))):
        for b in range(3):
            b0 = lo + b * (block + alley)
            b1 = b0 + block
            # Cut the block into houses of random width.
            cuts, at = [b0], b0
            hw = WAR_HOUSE_W if war else SLUM_HOUSE_W if slum else HOUSE_W
            while True:
                step = math.degrees(rng.uniform(*hw) / road)
                if b1 - (at + step) < math.degrees(hw[0] / road): break
                at += step; cuts.append(at)
            cuts.append(b1)
            # One warehouse per block, in the inner row for blocks 0 and 2 and the outer row for block 1, so the three
            # are spread down the hall: the block's widest house merged with its narrower neighbour.
            wh = None
            if row == b % 2 and not slum:
                widths = [cuts[k + 1] - cuts[k] for k in range(len(cuts) - 1)]
                wh = max(range(len(widths)), key=widths.__getitem__)
                if len(widths) > 1:
                    j = wh - 1 if wh == len(widths) - 1 or (wh > 0 and widths[wh - 1] < widths[wh + 1]) else wh + 1
                    del cuts[max(wh, j)]
                    wh = min(wh, j)
            road_doors, end_doors, prev = [], {}, None
            for i in range(len(cuts) - 1):
                a0, a1 = cuts[i], cuts[i + 1]
                house_no += 1
                is_wh = i == wh
                if slum:
                    roll = rng.random()
                    if war: state = "ruin" if roll < WAR_RUIN else "empty"
                    else: state = "ruin" if roll < SLUM_RUIN else "looted" if roll < SLUM_RUIN + SLUM_LOOTED else "lived"
                    tint = RUIN_TINT if state == "ruin" else rng.choice([t for t in SLUM_TINTS if t != prev_tint])
                    prev_tint = tint
                    margin = math.degrees((DOOR / 2 + 60) / road)
                    front = [rng.uniform(a0 + margin, a1 - margin)]
                    width = math.radians(a1 - a0) * road
                    road_doors.append((front[0], rng.uniform(110, (0.48 if war else 0.42) * width)) if state == "ruin" else front[0])
                    cur = {"rooms": [], "doors": [], "no": house_no, "row": row, "road": road, "box": (a0, a1, r0, r1),
                           "front": list(front), "side": [], "warehouse": False, "fixed": {}, "wide": [], "slum": True,
                           "state": state, "exits": [] if state == "ruin" else [("a", front[0], road, True)]}
                    for edge, first in ((a0, i == 0), (a1, i == len(cuts) - 2)):
                        if first and rng.random() < 0.4:
                            d = rng.uniform(r0 + DOOR / 2 + 50, r1 - DOOR / 2 - 50)
                            end_doors[edge] = d
                            cur["side"].append((edge, d))
                            cur["exits"].append(("r", edge, d, True))
                    slum_house(a0, a1, r0, r1, row, tint, state == "ruin", 0.55 if war else 0.3)
                    if 0 < i:       # party wall; a hole through it if either side is a wreck (in the warzone, maybe gone)
                        if war and state == prev["state"] == "ruin" and rng.random() < 0.3:
                            d = (r0 + r1) / 2
                            cur["side"].append((a0, d)); prev["side"].append((a0, d))
                        elif "ruin" in (state, prev["state"]) and rng.random() < (0.9 if war else 0.75):
                            d, hole = rng.uniform(r0 + 170, r1 - 170), rng.uniform(80, 160)
                            if {state, prev["state"]} & {"lived", "looted"}: w.radial(a0, r0, r1)     # houses that lock: no way round the door
                            else:
                                w.radial(a0, r0, r1, [(d, hole)])
                                cur["side"].append((a0, d)); prev["side"].append((a0, d))
                        else: w.radial(a0, r0, r1)
                    info["houses"].append(cur)
                    info["front"] += [(f, road) for f in front]
                    prev = cur
                    continue
                tint = WAREHOUSE_TINT if is_wh else rng.choice([t for t in HOUSE_TINTS if t != prev_tint])   # neighbours never share a colour
                prev_tint = tint
                margin = math.degrees((DOOR / 2 + 60) / road)
                if is_wh:       # two front doors, a quarter of the way in from each end
                    front = [a0 + (a1 - a0) * rng.uniform(0.2, 0.3), a1 - (a1 - a0) * rng.uniform(0.2, 0.3)]
                else:
                    front = [rng.uniform(a0 + margin, a1 - margin)]
                    if math.radians(a1 - a0) * road > 1250 and rng.random() < 0.3:   # a wide house may get a second front door
                        other = rng.uniform(a0 + margin, a1 - margin)
                        if abs(math.radians(other - front[0])) * road > 400: front.append(other)
                road_doors += front
                doors = [('a', f) for f in front]
                cur = {"rooms": [], "doors": [], "no": house_no, "row": row, "road": road, "box": (a0, a1, r0, r1),
                       "front": list(front), "side": [], "warehouse": is_wh, "fixed": {}, "wide": []}
                # A house at a block's end may also open onto the alley (or the entry space by the dock).
                for edge, first in ((a0, i == 0), (a1, i == len(cuts) - 2)):
                    if first and rng.random() < 0.5:
                        d = rng.uniform(r0 + DOOR / 2 + 50, r1 - DOOR / 2 - 50)
                        end_doors[edge] = d; doors.append(('r', d))
                        cur["side"].append((edge, d))
                if is_wh: warehouse(a0, a1, r0, r1, front, road, row, tint)
                elif not (math.radians(a1 - a0) * road >= HALL_HOUSE_W and hall_house(a0, a1, r0, r1, front, road, row, tint)):
                    split(a0, a1, r0, r1, doors, rng.choice((1, 2, 2)), tint)
                info["houses"].append(cur)
                info["front"] += [(f, road) for f in front]
                if 0 < i: w.radial(a0, r0, r1)       # party wall
            w.arc(road, b0, b1, road_doors)          # the block's road-side wall
            for edge in (b0, b1):                    # block ends
                w.radial(edge, r0, r1, [end_doors[edge]] if edge in end_doors else [])
    houses = [house_tag(name, h) for h in info["houses"]]
    info["side"] = [s for h in info["houses"] for s in h["side"]]
    return w.out + floors + houses, info


def house_doors(h):
    """Every doorway of a house: (station-local xy, room on one side, room on the other); -1 = outside."""
    rooms = h["rooms"]

    def room_at(a, r):
        for i, (a0, a1, r0, r1) in enumerate(rooms):
            if a0 <= a <= a1 and r0 <= r <= r1: return i
        return -1

    def eps(r): return math.degrees(40 / r)     # 40 units either side of a wall, as an angle at radius r

    doors, links, along = [], [], []
    for kind, p, q in h["doors"]:
        if kind == "r":     # radial wall at angle p, doorway at radius q
            doors.append(polar(p, q, 0)); links += [room_at(p - eps(q), q), room_at(p + eps(q), q)]; along.append(p)
        else:               # arc wall at radius q, doorway at angle p
            doors.append(polar(p, q, 0)); links += [room_at(p, q - 40), room_at(p, q + 40)]; along.append(p + 90)
    road = h["road"]
    inward = -40 if h["row"] == 0 else 40       # from the road-side wall into the house
    for f in h["front"]:
        doors.append(polar(f, road, 0)); links += [room_at(f, road + inward), -1]; along.append(f + 90)
    a0, a1, _, _ = h["box"]
    for edge, d in h["side"]:
        inside = edge + eps(d) if edge == a0 else edge - eps(d)
        doors.append(polar(edge, d, 0)); links += [room_at(inside, d), -1]; along.append(edge)
    return [(doors[i], links[2 * i], links[2 * i + 1], along[i]) for i in range(len(doors))]


def house_tag(hall, h):
    """A SpaceBox.StationHouse marker for one house: its room centres, and every doorway with the two rooms it joins
    (-1 = outside: the road or an alley). All station-local (= ship-local). Missions put gangs in these."""
    rooms = h["rooms"]
    hd = house_doors(h)
    doors = [d[0] for d in hd]
    links = [x for d in hd for x in d[1:3]]

    def v(xy): return f"{xy[0]:.1f},{xy[1]:.1f},{FLOOR}"
    a0, a1, r0, r1 = h["box"]
    centre = polar((a0 + a1) / 2, (r0 + r1) / 2, 0)
    name = f"{hall} House {h['no']}"
    return go(name, [{"__type": "SpaceBox.StationHouse", "__guid": g(name + "/house"), "__enabled": True,
                      "Hall": hall, "Number": h["no"], "Center": v(centre),
                      "Rooms": [v(polar((r[0] + r[1]) / 2, (r[2] + r[3]) / 2, 0)) for r in rooms],
                      "Doors": [v(d) for d in doors], "DoorRooms": links,
                      "DoorAlong": [round(d[3] % 360, 3) for d in hd], "State": h.get("state", ""),
                      # Each room's exact span (start/end angle in degrees, inner/outer radius), for the home security
                      # program's floor plan (Code/UI/Computer/HomeSecurityApp.razor), and what the room is.
                      "RoomBoxes": [f"{r[0]:.3f},{r[1]:.3f},{r[2]:.1f},{r[3]:.1f}" for r in rooms],
                      "RoomRoles": [h.get("fixed", {}).get(i, "") or "" for i in range(len(rooms))]}])


hall_info = {}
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
    objs, hall_info[name] = housing(name, mid, random.Random(name))
    kids += objs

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

# ── Mission broker: the same counter set-up in the Missions room's far corner. E opens the quest board.
mq = 45
cx, cy = polar(mq, 1975, 0)
tx, ty = polar(mq, 2045, 0)
kids += [
    ibox("Mission Counter", "Wall", cx, cy, mq, 30, 320, 60),
    go("Mission Broker", [
        {"__type": "SpaceBox.QuestBoard", "__guid": g("missions/q"), "__enabled": True, "Prompt": "Missions", "Range": 150},
        {"__type": "Sandbox.SkinnedModelRenderer", "__guid": g("missions/m"), "__enabled": True,
         "Model": "models/citizen/citizen.vmdl", "BodyGroups": 18446744073709551615, "RenderType": "On", "Tint": "0.85,0.6,0.55,1"},
    ], pos=f"{tx:.1f},{ty:.1f},{FLOOR}", rot=yaw_rot(mq + 180)),
]

# ── Ship dealer: the same counter set-up in the Shipyard room's far corner. E opens the shipyard; bought ships park
# on a free dock pad.
sq = 135
cx, cy = polar(sq, 1975, 0)
tx, ty = polar(sq, 2045, 0)
kids += [
    ibox("Shipyard Counter", "Wall", cx, cy, sq, 30, 320, 60),
    go("Ship Dealer", [
        {"__type": "SpaceBox.ShipyardTrader", "__guid": g("shipyard/t"), "__enabled": True, "Prompt": "Shipyard", "Range": 150},
        {"__type": "Sandbox.SkinnedModelRenderer", "__guid": g("shipyard/m"), "__enabled": True,
         "Model": "models/citizen/citizen.vmdl", "BodyGroups": 18446744073709551615, "RenderType": "On", "Tint": "0.55,0.75,0.9,1"},
    ], pos=f"{tx:.1f},{ty:.1f},{FLOOR}", rot=yaw_rot(sq + 180)),
]

# ── Blackjack dealer: in the Bar & Casino room's far corner, behind a felt table (a green top inside a purple rail, read
# from above), facing the middle. E opens the blackjack table.
bq = 315
cx, cy = polar(bq, 1958, 0)
tx, ty = polar(bq, 2045, 0)
kids += [
    ibox("Blackjack Table Rail", "Wall", cx, cy, bq, 76, 360, 68, color="0.20,0.11,0.27,1"),
    ibox("Blackjack Table", "Wall", cx, cy, bq, 62, 344, 72, color="0.06,0.36,0.24,1"),
    go("Blackjack Dealer", [
        {"__type": "SpaceBox.BlackjackDealer", "__guid": g("blackjack/d"), "__enabled": True, "Prompt": "Play Blackjack",
         "Range": 160, "MinBet": 10, "MaxBet": 2500, "Decks": 6, "ReshuffleAt": 0.25},
        {"__type": "Sandbox.SkinnedModelRenderer", "__guid": g("blackjack/m"), "__enabled": True,
         "Model": "models/citizen/citizen.vmdl", "BodyGroups": 18446744073709551615, "RenderType": "On", "Tint": "0.80,0.35,0.42,1"},
    ], pos=f"{tx:.1f},{ty:.1f},{FLOOR}", rot=yaw_rot(bq + 180)),
]

# ── Station computer (for testing; it'll move to the apartments): in the Missions room against its wall beside the +Y
# plaza arm, past the doorway, desk facing into the room. E opens its desktop (terminal, chat).
# The station is one generated prefab, so the computer prefab is copied in (fresh ids) rather than nested.
def prefab_copy(name, path, pos, rot="0,0,0,1"):
    with open(os.path.join(ROOT, "Assets", path), encoding="utf-8") as f:
        root = json.load(f)["RootObject"]

    def reid(o):
        o["__guid"] = g(f"{name}/{o['__guid']}")
        for c in o.get("Components", []): c["__guid"] = g(f"{name}/{c['__guid']}")
        for k in o.get("Children", []): reid(k)
    reid(root)
    root.update(Name=name, Position=pos, Rotation=rot)
    return root


kids.append(prefab_copy("Station Computer", "prefabs/props/station_computer.prefab", f"{P + T / 2 + 24},1450,{FLOOR}"))

# ── Plaza dressing: a mall-style walkway down the middle of each arm (lamp, bench, lamp, bench, lamp) with bins by the
# benches, planters along the shop walls and SynCola ad kiosks; planters in the corners of the middle square.
# Each prop is a parent at its footprint's centre holding an invisible InteriorBox wall (so you walk round it), with the
# model(s) as children. The camera looks straight down, so everything is picked to read from above.
FUR = "models/furniture/"


def quat(yaw, pitch=0.0):
    """'x,y,z,w' for yaw (about Z) then pitch (about the local Y; positive tips +X down)."""
    cy, sy = math.cos(math.radians(yaw) / 2), math.sin(math.radians(yaw) / 2)
    cp, sp = math.cos(math.radians(pitch) / 2), math.sin(math.radians(pitch) / 2)
    return f"{-sy * sp:.6f},{cy * sp:.6f},{sy * cp:.6f},{cy * cp:.6f}"


def model(name, path, pos="0,0,0", rot="0,0,0,1", scale=1.0, tint=None):
    """A ModelRenderer child. scale: a number, or an 'x,y,z' string."""
    c = {"__type": "Sandbox.ModelRenderer", "__guid": g(name + "/r"), "__enabled": True, "Model": path,
         "BodyGroups": 18446744073709551615, "RenderType": "On", "Tint": tint or "1,1,1,1"}
    return go(name, [c], pos=pos, rot=rot, scale=scale if isinstance(scale, str) else f"{scale},{scale},{scale}")


def prop(name, x, y, yaw, block, children):
    """A prop at (x, y) on the floor, yawed; block = (along, across) footprint of its invisible wall."""
    wall = {"__type": "SpaceBox.InteriorBox", "__guid": g(name + "/b"), "__enabled": True, "Kind": "Wall",
            "Size": f"{block[0]},{block[1]},60", "DrawGreybox": False}
    return go(name, [wall], children, pos=f"{x:.1f},{y:.1f},{FLOOR}", rot=yaw_rot(yaw))


def blocker(name, x, y, yaw, size, children=()):
    """An invisible InteriorBox wall at (x, y) in its parent's frame, size = (along, across) before any scale."""
    return go(name, [{"__type": "SpaceBox.InteriorBox", "__guid": g(name + "/b"), "__enabled": True, "Kind": "Wall",
                      "Size": f"{size[0]},{size[1]},60", "DrawGreybox": False}], children,
              pos=f"{x:.4f},{y:.4f},0", rot=yaw_rot(yaw))


def bench(name, x, y, yaw, seats_u, plants):
    """A bench (the user's design): two straight seats back to back, facing out to the shops on either side, with
    planters at the ends. The parent is yawed along the walkway, so children sit in the spoke frame (u along, v across).
    seats_u: where along the bench the seat pair is centred; plants: (u, v, yaw, big) per planter."""
    seat = FUR + "sm_prop_straightseat_02.vmdl"   # 29 deep (its back at x 0, facing +X) by 161 long, 40 tall
    kids = [model(f"{name} Seat L", seat, pos=f"{seats_u:.4f},31.728,0", rot=yaw_rot(90)),
            model(f"{name} Seat R", seat, pos=f"{seats_u:.4f},-32.323,0", rot=yaw_rot(-90)),
            # one block over both seats and the gap between their backs
            blocker(f"{name} Seats Block", seats_u, -0.3, 0, (162, 124))]
    for i, (pu, pv, pyaw, big) in enumerate(plants):
        vase, scale, size = (("sm_prop_plant_vase_02", 1.6, (88, 37)) if big else ("sm_prop_plant_vase_01", 1.9, (36, 36)))
        pn = f"{name} Plant {i}"
        blk = blocker(pn, pu, pv, pyaw, size)            # blocker carries the scale, so its box scales with the pot
        blk["Scale"] = f"{scale},{scale},{scale}"
        blk["Children"] = [model(f"{pn} Pot", FUR + vase + ".vmdl")]
        kids.append(blk)
    return go(name, children=kids, pos=f"{x:.4f},{y:.4f},{FLOOR}", rot=yaw_rot(yaw))


def lamp(name, x, y, yaw=0, head=0, color="1,0.8,0.55,1", radius=520):
    """A pillar lamp post (sunk 39 below its origin) with a warm light at the top. head: the post's yaw within the
    lamp (its lamp head is off-centre, so this picks the way it leans)."""
    light = go(f"{name} Light", [{"__type": "Sandbox.PointLight", "__guid": g(name + "/l"), "__enabled": True,
                                  "LightColor": color, "Radius": radius, "Attenuation": 1.2, "Shadows": False}],
               pos="0,0,215")
    c, s_ = math.cos(math.radians(head)), math.sin(math.radians(head))
    ox, oy = 2 * c + 1 * s_, 2 * s_ - 1 * c                 # the model's centring offset (2, -1), turned with it
    return prop(name, x, y, yaw, (50, 50), [model(f"{name} Post", FUR + "sm_prop_pillar_detail_01.vmdl",
                                                  pos=f"{ox:.3f},{oy:.3f},39", rot=yaw_rot(head)), light])


def bin_(name, x, y):
    return prop(name, x, y, 0, (24, 24), [model(f"{name} Can", FUR + "sm_prop_barrel_01.vmdl", scale=1.5)])


def planter(name, x, y, yaw, big=True):
    if big:
        return prop(name, x, y, yaw, (120, 55), [model(f"{name} Pot", FUR + "sm_prop_plant_vase_02.vmdl", scale=1.35)])
    return prop(name, x, y, yaw, (50, 50), [model(f"{name} Pot", FUR + "sm_prop_plant_vase_01.vmdl", scale=1.4)])


def kiosk(name, x, y, yaw, ad):
    """An ad stand: a dark plinth with a SynCola poster leaning back on top. yaw = the way the poster's top points
    (towards the wall behind it), so it reads upright to someone in the walkway."""
    return prop(name, x, y, yaw, (40, 150), [
        model(f"{name} Plinth", "models/dev/box.vmdl", pos="0,0,30", scale="0.6,2.8,1.2", tint="0.12,0.13,0.16,1"),  # box is 50 a side
        # poster model: text top = its -X, so yaw it 180 within the stand; pitch tips its top edge up
        model(f"{name} Poster", FUR + f"sm_prop_detail_syncola_0{ad}.vmdl", pos="0,0,64", rot=quat(180, 35), scale=2.6),
    ])


dressing = []
for theta, dock in DOCKS.items():
    n = dock.split()[-1]
    # walkway centre line (the user's layout, made in the Dock 1 hallway): lamp, bin, bench, bench, bin, lamp.
    # Positions are (u along the arm from the middle, v across it) in the spoke frame.
    dressing.append(lamp(f"Plaza Lamp {n}-0", *polar(theta, 555.396, 0), theta, head=180))
    dressing.append(lamp(f"Plaza Lamp {n}-1", *polar(theta, 2118.077, 0), theta, head=0))
    dressing.append(bin_(f"Plaza Bin {n}-0", *polar(theta, 727.020, -1.367)))
    dressing.append(bin_(f"Plaza Bin {n}-1", *polar(theta, 1962.263, 10.339)))
    dressing.append(bench(f"Plaza Bench {n}-0", *polar(theta, 1047.211, 0), theta, 42.378,
                          [(309.938, 0, -90, True), (-109.169, 0, 90, False)]))
    dressing.append(bench(f"Plaza Bench {n}-1", *polar(theta, 1695.543, 0), theta, -35.099,
                          [(120.371, -9.076, 90, False)]))
    # along each wall (v = +-1): planters either side of the shop doorway (800-1100) and further out, an ad kiosk between
    for side in (1, -1):
        v = side * (P - 60)
        dressing.append(planter(f"Plaza Planter {n}{'LR'[side < 0]}-0", *polar(theta, 680, v), theta))
        dressing.append(planter(f"Plaza Planter {n}{'LR'[side < 0]}-1", *polar(theta, 1220, v), theta, big=False))
        dressing.append(planter(f"Plaza Planter {n}{'LR'[side < 0]}-2", *polar(theta, 2150, v), theta))
        dressing.append(kiosk(f"Plaza Ad {n}{'LR'[side < 0]}", *polar(theta, 1700, side * (P - 40)), theta + side * 90,
                              1 + (side < 0)))
# the middle square: a planter in each corner, leaving the PLAZA label and the spawn clear
for i, a in enumerate((45, 135, 225, 315)):
    dressing.append(planter(f"Plaza Planter Centre {i}", *polar(a, 600, 0), a + 90))
kids.append(go("Plaza Dressing", children=dressing))

# ── Housing dressing (editor set dressing only, nothing runtime): every room of every house gets a role and the props
# for it, and the road and alleys get street furniture. Done for the halls in DRESS_HALLS while the look is worked out.
# Layout: each room is filled in its own frame (x = out from the station's middle, y = along the hall), props pushed
# against walls with their backs to them, kept clear of every doorway and of the path between a room's doorways.
DRESS_HALLS = ("Ring NW", "Ring SE", "Ring NE", "Ring SW")
NEON = ["0.25,0.85,1,1", "1,0.25,0.75,1", "0.65,0.35,1,1"]
BOX = "models/dev/box.vmdl"     # 50 a side, centred

# Model bounds at scale 1 (size x, size y, min x, min y, min z) and back = which way the model's back faces (degrees,
# model space: 0 = +X), measured in the editor.
MB = {
    "bed_01": (75, 133, -38, -66, 0, 90), "bed_02": (75, 133, -38, -66, -6, 90), "bed_03": (67, 130, -37, -65, 0, 90),
    "toilet_01": (32, 24, -16, -12, 0, 180), "sink_01": (14, 22, -7, -11, 0, 180),
    "decontamination_shower_01": (61, 91, -30, -46, 0, 0), "table_01": (61, 141, -30, -70, 0, 0),
    "squaretable_01": (77, 77, -39, -39, 0, 0), "stool_01": (18, 21, -9, -11, 0, 0), "stool_02": (28, 20, -8, -10, 0, 180),
    "desk_small_01": (37, 61, -19, -30, 0, 0), "straightseat_02": (29, 162, 0, -81, 0, 180),
    "plant_vase_01": (35, 36, -20, -19, 0, 0), "plant_vase_02": (88, 37, -44, -19, 0, 0),
    "plant_container_01": (70, 31, -35, -16, 0, 90),
    "crate_01": (26, 29, -13, -14, 0, 0), "crate_wide_01": (26, 49, -13, -24, 0, 0), "crate_02": (55, 28, -19, -14, 0, 0),
    "crate_ammo_01": (13, 21, -6, -10, 0, 0), "crate_health_01": (13, 21, -6, -10, 0, 0), "crate_shield_01": (13, 21, -6, -10, 0, 0),
    "battery_01": (93, 86, -47, -43, 0, 0), "cart_filled_01": (86, 34, -43, -17, 0, 90), "cart_01": (99, 34, -50, -17, 0, 90),
    "controlpanel_01": (100, 209, 0, 0, 0, 0), "engine_construction_01": (101, 60, -50, -30, 0, 90),
    "detail_tank_01": (31, 36, -15, -18, 0, 0), "maptable_01": (106, 106, -53, -53, 0, 0),
    "detail_machine_01": (47, 63, -23, -32, -26, 0), "oxygen_tank": (13, 13, -7, -7, 0, 0),
    "oxygen_tank_large": (13, 13, -7, -7, 0, 0), "missile_01": (13, 13, -7, -7, 0, 0), "hose_01": (55, 55, -28, -27, 0, 0),
    "barrel_01": (14, 14, -7, -7, 0, 0), "foodtray_01": (15, 23, -7, -11, 0, 0), "screen_01": (16, 16, -8, -8, 0, 0), "detail_wirebox_01": (18, 14, -9, -7, 0, 180),
    "rubble_pile_01": (69, 70, -35, -35, -1, 0), "rubble_pile_02": (44, 44, -22, -22, -1, 0),
    "rubble_pebbles_01": (75, 76, -49, -53, -4, 0), "rubble_pebbles_02": (76, 89, -38, -45, -1, 0),
    "foodpacket_01": (9, 13, -5, -6, 0, 0), "foodpacket_02": (10, 13, -5, -5, 0, 0), "foodpacket_03": (6, 12, -3, -5, 0, 0),
    "foodpacket_04": (7, 12, -3, -4, 0, 0), "detail_panel_broken_01": (39, 39, -20, -20, 0, 0),
    "detail_pipe_broken_01": (57, 15, -2, -6, -7, 0), "detail_box_03": (39, 70, -20, -35, 0, 0),
    "detail_box_04": (37, 18, -18, -9, 0, 0), "battery_02": (55, 43, -27, -22, 0, 0), "crate_ammo_02": (22, 52, -11, -26, 0, 0),
}


# Models that never block: flat litter, and things that only ever sit on top of something else.
FLAT = {"foodpacket_01", "foodpacket_02", "foodpacket_03", "foodpacket_04", "foodtray_01", "screen_01", "rubble_pebbles_01",
        "rubble_pebbles_02", "hose_01"}
MOUND = 0.7     # a rubble pile's slopes are knee-high at the edges: only its middle blocks


def aabb(x, y, w, h, yaw):
    """Half extents of a w by h rectangle at (x, y) turned by yaw: (cx, cy, ex, ey)."""
    c, s = abs(math.cos(math.radians(yaw))), abs(math.sin(math.radians(yaw)))
    return x, y, (c * w + s * h) / 2, (s * w + c * h) / 2


class Grp:
    """A prop group in its own frame: +X points into the room (its back, -X, goes against a wall); fx by fy footprint.
    Its collision is one invisible wall box: the tight bounds of the solid parts actually in it (not the nominal fx by
    fy), so you walk right up to the art. Keep the parts of a group squared up and in a row so that box hugs them."""

    def __init__(self, fx, fy, block=True):
        self.fx, self.fy, self.block, self.parts = fx, fy, block, []
        self.feet = []          # (cx, cy, ex, ey, z, solid) per part with a footprint
        self.loose = False      # a tipped-over part: no tight bounds, fall back to fx by fy

    def free(self, x, y, ex, ey, gap=1.0):
        """True if a footprint at (x, y) with half extents ex, ey touches no floor-level part of the group."""
        return all(abs(x - cx) >= ex + qx + gap or abs(y - cy) >= ey + qy + gap for cx, cy, qx, qy, z, _ in self.feet if z < 1)

    def add(self, m, x=0.0, y=0.0, z=0.0, yaw=None, s=1.0, tint=None, pitch=0.0, solid=True):
        """Model m (an MB key) with its footprint centred at (x, y). yaw None = back to the group's back. solid=False:
        small loose bits you can walk through (kept off the other parts, but left out of the collision box)."""
        sx, sy, mx, my, mz, back = MB[m]
        if yaw is None: yaw = 180 - back
        ss = s if isinstance(s, tuple) else (s, s, s)
        cx, cy = -(mx + sx / 2) * ss[0], -(my + sy / 2) * ss[1]
        c, sn = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
        self.parts.append(("m", FUR + (f"sm_env_{m}.vmdl" if m.startswith("rubble") else f"sm_prop_{m}.vmdl"), x + cx * c - cy * sn, y + cx * sn + cy * c, z - mz * ss[2],
                           yaw, pitch, ss, tint))
        if pitch: self.loose = True
        elif m not in FLAT:
            k = MOUND if m.startswith("rubble") else 1.0
            self.feet.append(aabb(x, y, sx * ss[0] * k, sy * ss[1] * k, yaw) + (z, solid))
        return self

    def box(self, x, y, sx, sy, sz, tint, z=0.0, yaw=0.0):
        self.parts.append(("m", BOX, x, y, z + sz / 2, yaw, 0, (sx / 50, sy / 50, sz / 50), tint))
        if sz > 4: self.feet.append(aabb(x, y, sx, sy, yaw) + (z, True))
        return self

    def bounds(self):
        """(cx, cy, ex, ey) of the group's collision box, in its frame."""
        feet = [f for f in self.feet if f[5]]
        if self.loose or not feet: return 0.0, 0.0, self.fx / 2, self.fy / 2
        x0 = min(cx - ex for cx, cy, ex, ey, z, _ in feet); x1 = max(cx + ex for cx, cy, ex, ey, z, _ in feet)
        y0 = min(cy - ey for cx, cy, ex, ey, z, _ in feet); y1 = max(cy + ey for cx, cy, ex, ey, z, _ in feet)
        return (x0 + x1) / 2, (y0 + y1) / 2, (x1 - x0) / 2, (y1 - y0) / 2

    def rug(self, x, y, sx, sy, tint):
        self.parts.append(("f", None, x, y, -2.5, 0, 0, (sx, sy, 8), tint))
        return self

    def light(self, x, y, z, color, radius):
        self.parts.append(("l", None, x, y, z, 0, 0, radius, color))
        return self

    def build(self, name, x, y, yaw):
        kids = []
        for i, (k, m, px, py, pz, pyaw, pitch, ss, tint) in enumerate(self.parts):
            n = f"{name} {i}"
            if k == "m":
                kids.append(model(n, m, pos=f"{px:.2f},{py:.2f},{pz:.2f}", rot=quat(pyaw, pitch),
                                  scale=f"{ss[0]:.3f},{ss[1]:.3f},{ss[2]:.3f}", tint=tint))
            elif k == "f":
                kids.append(go(n, [{"__type": "SpaceBox.InteriorBox", "__guid": g(n + "/b"), "__enabled": True,
                                    "Kind": "Floor", "Size": f"{ss[0]:.1f},{ss[1]:.1f},8", "GreyboxColor": tint}],
                               pos=f"{px:.2f},{py:.2f},{pz}"))
            else:
                kids.append(go(n, [{"__type": "Sandbox.PointLight", "__guid": g(n + "/l"), "__enabled": True,
                                    "LightColor": tint, "Radius": ss, "Attenuation": 1.2, "Shadows": False}],
                               pos=f"{px:.2f},{py:.2f},{pz}"))
        if self.block:
            bx, by, ex, ey = self.bounds()
            if abs(bx) < 0.5 and abs(by) < 0.5:
                return prop(name, x, y, yaw, (round(2 * ex), round(2 * ey)), kids)
            kids.append(blocker(f"{name} Block", bx, by, 0, (round(2 * ex), round(2 * ey))))
        return go(name, children=kids, pos=f"{x:.1f},{y:.1f},{FLOOR}", rot=yaw_rot(yaw))


def single(m, s=1.0, tint=None, block=True):
    sx, sy, *_, back = MB[m]
    deep = back % 180 == 0
    return Grp((sx if deep else sy) * s, (sy if deep else sx) * s, block).add(m, s=s, tint=tint)


# ── Home props
WOOD, DARK, PALE = "0.38,0.27,0.18,1", "0.10,0.11,0.13,1", "0.78,0.80,0.82,1"
RUGS = ["0.45,0.18,0.22,1", "0.16,0.30,0.38,1", "0.40,0.34,0.20,1", "0.24,0.20,0.36,1"]


def sofa_set(rng):      # sofa against the wall, a coffee table in front, on a rug
    gp = Grp(29 + 30 + 40, 162).add("straightseat_02", x=-49.5 + 14.5)
    gp.box(-49.5 + 29 + 30 + 20, 0, 40, 90, 16, WOOD)
    return gp.rug(0, 0, 150, 220, rng.choice(RUGS))


def tv_unit(rng):       # a low cabinet with a screen lying on top (reads from above)
    return Grp(30, 100).box(0, 0, 30, 100, 22, DARK).add("screen_01", z=22.5, yaw=0, s=(1.6, 5.6, 1))


def counter(rng):       # kitchen counter with a food tray
    return Grp(61, 141).add("table_01").add("foodtray_01", x=5, y=rng.uniform(-40, 40), z=33.5, yaw=90, s=1.5)


def fridge(rng): return Grp(40, 45).box(0, 0, 40, 45, 85, PALE)
def wardrobe(rng): return Grp(32, 95).box(0, 0, 32, 95, 90, WOOD)
def nightstand(rng): return Grp(28, 28).box(0, 0, 28, 28, 26, WOOD)


def dining(rng):        # a square table with stools round it
    gp = Grp(140, 140).add("squaretable_01")
    for k, (x, y) in enumerate(((52, 0), (-52, 0), (0, 52), (0, -52))):
        if k < 2 or rng.random() < 0.6: gp.add("stool_01", x=x, y=y, yaw=0)
    return gp


def bed(rng):
    gp = Grp(133, 75).add(rng.choice(("bed_01", "bed_02", "bed_03")))
    return gp


def desk(rng):          # a desk against the wall and a stool in front of it
    return Grp(37 + 26, 61).add("desk_small_01", x=-13).add("stool_01", x=31.5 - 9, yaw=0)


def armchair(rng): return Grp(29, 66).add("straightseat_02", s=(1, 0.41, 1))
def bookshelf(rng): return Grp(30, 110).box(0, 0, 30, 110, 100, WOOD).box(2, 0, 22, 100, 2, "0.22,0.15,0.10,1", z=100)
def dresser(rng): return Grp(30, 80).box(0, 0, 30, 80, 50, WOOD)
def cabinet(rng):
    w = rng.choice((70, 100))
    return Grp(36, w).box(0, 0, 36, w, 44, PALE).box(0, 0, 38, w + 2, 3, "0.25,0.25,0.27,1", z=44)
def bathtub(rng): return Grp(52, 112).box(0, 0, 52, 112, 28, PALE).box(0, 0, 40, 98, 1, "0.40,0.62,0.75,1", z=28)


def side_table(rng):    # a little table with a lamp glowing on it
    return Grp(40, 40).box(0, 0, 40, 40, 28, WOOD).add("plant_vase_01", z=28, s=0.6).light(0, 0, 60, "1,0.75,0.5,1", 160)


def bed_rug(rng):       # bed on a rug
    return bed(rng).rug(30, 0, 120, 150, rng.choice(RUGS))


def plant(rng): return single("plant_vase_01", 1.3)
def toilet(rng): return single("toilet_01", 1.2)
def sink(rng): return single("sink_01", 1.4)
def shower(rng): return single("decontamination_shower_01", 1.0)
def planter_box(rng): return single("plant_container_01", 1.0)


# ── Warehouse props
CRATES = ["crate_01", "crate_wide_01"]


def crate_stack(rng):   # a 2 x 2 pallet of big crates, some stacked two high, now and then small crates on top
    gp = Grp(116, 116).box(0, 0, 116, 116, 6, "0.36,0.28,0.18,1")
    for x in (-29, 29):
        for y in (-29, 29):
            if rng.random() < 0.85:
                gp.add("crate_01", x=x, y=y, z=6, yaw=rng.choice((0, 90, 180, 270)), s=2.0)
                if rng.random() < 0.45: gp.add("crate_01", x=x, y=y, z=54, yaw=rng.choice((0, 90)), s=1.8)
    if rng.random() < 0.4: gp.add(rng.choice(("crate_ammo_01", "crate_health_01", "crate_shield_01")), z=54, yaw=rng.uniform(0, 360), s=1.6)
    return gp


def long_crates(rng):   # a row of wide crates along the wall
    gp = Grp(56, 210)
    for y in (-52, 52):
        gp.add("crate_wide_01", y=y, yaw=0, s=2.1)
    return gp


def oxygen(rng):        # a cluster of gas bottles
    gp = Grp(60, 60)
    for k in range(rng.randint(3, 6)):
        for _ in range(12):     # bottles stand touching, never inside each other
            x, y = rng.uniform(-19, 19), rng.uniform(-19, 19)
            if gp.free(x, y, 10.5, 10.5):
                gp.add(rng.choice(("oxygen_tank", "oxygen_tank_large")), x=x, y=y, s=1.6)
                break
    return gp


def workbench(rng):     # a workbench with small crates and tools on it, and a stool
    gp = Grp(48 + 26, 150).box(-13, 0, 48, 150, 34, "0.30,0.29,0.26,1")
    for y in rng.sample((-55, -20, 20, 55), 2):
        gp.add(rng.choice(("crate_ammo_01", "crate_health_01", "crate_shield_01")), x=-13, y=y, z=34, yaw=rng.uniform(0, 360), s=1.4)
    return gp.add("stool_02", x=24, y=rng.uniform(-40, 40), yaw=180)


def missiles(rng):      # a rack of missiles stood on end
    gp = Grp(40, 130).box(0, 0, 40, 130, 8, DARK)
    for y in (-45, -15, 15, 45): gp.add("missile_01", y=y, z=8, s=1.8)
    return gp


def battery(rng): return single("battery_01", 1.0)
def tank(rng): return single("detail_tank_01", 1.6)
def cart(rng): return single(rng.choice(("cart_filled_01", "cart_01")), 1.3)
def panel(rng): return single("controlpanel_01", 0.9)
def engine(rng): return single("engine_construction_01", 1.2)
def machine(rng): return single("detail_machine_01", 1.3)
def maptable(rng): return single("maptable_01", 1.0)
def hose(rng): return single("hose_01", 1.6, block=False)


# What goes in each kind of room, most important first: (builder, where) with where = wall, corner or middle; "+" = keep
# placing it until it no longer fits.
ROOM_KIT = {
    "living": [(sofa_set, "wall"), (tv_unit, "wall"), (armchair, "wall"), (plant, "corner"), (bookshelf, "wall")],
    "kitchenette": [(counter, "wall"), (fridge, "wall")],
    "kitchen": [(counter, "wall"), (fridge, "wall"), (sink, "wall"), (dining, "middle"), (plant, "corner")],
    "bedroom": [(bed_rug, "wall"), (nightstand, "wall"), (wardrobe, "wall"), (desk, "wall"), (plant, "corner")],
    "bathroom": [(toilet, "wall"), (sink, "wall"), (shower, "corner"), (bathtub, "wall")],
    "hall": [(plant, "corner")],
    "office": [(desk, "wall"), (panel, "wall"), (cabinet, "wall"), (plant, "corner")],
    "storage": [(battery, "wall"), (oxygen, "corner"), (long_crates, "wall"), (tank, "wall"), (cart, "wall"),
                (crate_stack, "middle+")],
    "workshop": [(panel, "wall"), (workbench, "wall"), (engine, "wall"), (missiles, "wall"), (machine, "wall"),
                 (maptable, "middle"), (hose, "middle"), (crate_stack, "middle"), (oxygen, "corner")],
}
# Extras added at random after the kit until the room's floor is about this full (by footprint), so big rooms get more.
ROOM_FILL = {
    "living": (0.15, [(plant, "corner"), (side_table, "wall"), (armchair, "wall"), (bookshelf, "wall"), (planter_box, "wall"),
                      (cabinet, "wall")]),
    "kitchen": (0.17, [(counter, "wall"), (cabinet, "wall"), (cabinet, "wall"), (plant, "corner"), (fridge, "wall")]),
    "bedroom": (0.15, [(dresser, "wall"), (plant, "corner"), (side_table, "wall"), (bookshelf, "wall"), (armchair, "wall")]),
    "bathroom": (0.14, [(cabinet, "wall"), (plant, "corner"), (sink, "wall")]),
    "studio": (0.15, [(plant, "corner"), (side_table, "wall"), (cabinet, "wall"), (dresser, "wall")]),
    "workshop": (0.16, [(crate_stack, "middle"), (cart, "wall"), (oxygen, "corner"), (long_crates, "wall"), (tank, "wall")]),
    "storage": (0.2, [(long_crates, "wall"), (cart, "middle"), (missiles, "wall"), (oxygen, "corner")]),
    "hall": (0.0, []),
    "office": (0.15, [(cabinet, "wall"), (bookshelf, "wall"), (side_table, "wall"), (crate_stack, "corner")]),
}
ROOM_FLOOR = {"bathroom": "0.55,0.62,0.66,1", "kitchen": "0.50,0.48,0.42,1", "hall": "0.20,0.18,0.17,1"}
ROOM_LIGHT = {"bathroom": "0.85,0.95,1,1", "storage": "0.85,0.92,1,1", "workshop": "0.85,0.92,1,1"}


def room_roles(h, hd):
    """Room roles by importance: living room (the biggest room off the road), kitchen next to it, bathroom (small, never
    opening onto the kitchen or the road), bedrooms for the rest. Warehouses: storage, and a workshop if there are two."""
    rooms = h["rooms"]
    fixed = h.get("fixed", {})      # hallways and warehouse offices are decided by the layout
    free = [i for i in range(len(rooms)) if i not in fixed]
    n = len(free)
    area = [math.radians(a1 - a0) * (r0 + r1) / 2 * (r1 - r0) for a0, a1, r0, r1 in rooms]
    roles = dict(fixed)
    if h["warehouse"]:
        if n == 1: roles[free[0]], free = "storage+workshop", []
        for k, i in enumerate(sorted(free, key=lambda i: -area[i])): roles[i] = "storage" if k % 2 == 0 else "workshop"
        return [roles[i] for i in range(len(rooms))]
    entry = {a for _, a, b, _ in hd if b == -1} | {b for _, a, b, _ in hd if a == -1}
    adj = {frozenset((a, b)) for _, a, b, _ in hd if a >= 0 and b >= 0 and a != b}
    near = set(adj)                 # rooms off the same hallway count as next to each other (but don't open onto each other)
    for hl in (i for i, role in fixed.items() if role == "hall"):
        off = [x for p in adj if hl in p for x in p if x != hl]
        near |= {frozenset((a, b)) for a in off for b in off if a != b}
    want = {1: ["studio"], 2: ["living", "bedroom"], 3: ["living", "bedroom", "bathroom"],
            4: ["living", "kitchen", "bedroom", "bathroom"]}.get(n, ["living", "kitchen", "bathroom"] + ["bedroom"] * (n - 3))
    top = max(area[i] for i in free)

    def score(p):
        r = {role: free[i] for i, role in enumerate(p)}
        s = 0.0
        if "living" in r:
            s += (0 if r["living"] in entry else 50) - 20 * area[r["living"]] / top
        if "bathroom" in r:
            b = r["bathroom"]
            s += 30 * (b in entry) + 60 * area[b] / top
            if "kitchen" in r and frozenset((b, r["kitchen"])) in adj: s += 100
        if "kitchen" in r and "living" in r and frozenset((r["kitchen"], r["living"])) not in near: s += 20
        s += sum(10 for i, role in enumerate(p) if role == "bedroom" and free[i] in entry)
        return s

    import itertools
    for i, role in zip(free, min(sorted(set(itertools.permutations(want))), key=score)): roles[i] = role
    return [roles[i] for i in range(len(rooms))]


class RoomFill:
    """Fills one room. Local frame: x out from the station's middle, y along the hall (arc length), origin at its centre."""

    def __init__(self, room, doors, rng):
        a0, a1, r0, r1 = room
        self.am, self.rm, self.rng = (a0 + a1) / 2, (r0 + r1) / 2, rng
        self.hx = (r1 - r0) / 2 - T / 2 - 2
        self.hy = math.radians(a1 - a0) / 2 * r0 - T / 2 - 2
        self.doors = [self.local(p) for p in doors]
        self.rects, self.out = [], []

    def local(self, xy):
        r, a = math.hypot(*xy), math.degrees(math.atan2(xy[1], xy[0]))
        return r - self.rm, math.radians((a - self.am + 180) % 360 - 180) * self.rm

    def world(self, x, y):
        ang = self.am + math.degrees(y / (self.rm + x))
        return polar(ang, self.rm + x, 0), ang

    def _ok(self, x, y, ex, ey, margin, middle):
        if abs(x) + ex > self.hx + 0.5 or abs(y) + ey > self.hy + 0.5: return False
        for (qx, qy, qex, qey) in self.rects:
            if abs(x - qx) < ex + qex + margin and abs(y - qy) < ey + qey + margin: return False

        def dist(px, py): return math.hypot(max(abs(px - x) - ex, 0), max(abs(py - y) - ey, 0))
        if any(dist(*d) < 100 for d in self.doors): return False
        if middle:      # keep the walk between any two doorways (and through the room's middle to them) open
            pts = self.doors + ([(0.0, 0.0)] if len(self.doors) == 1 else [])
            for i in range(len(pts)):
                for j in range(i + 1, len(pts)):
                    for k in range(11):
                        t = k / 10
                        if dist(pts[i][0] + (pts[j][0] - pts[i][0]) * t, pts[i][1] + (pts[j][1] - pts[i][1]) * t) < 60:
                            return False
        return True

    def place(self, gp, where, name):
        rng = self.rng
        for _ in range(60):
            if where in ("wall", "corner"):
                n = rng.choice((0, 90, 180, 270))   # the wall's outward direction in the room frame
                ex, ey = (gp.fx / 2, gp.fy / 2) if n % 180 == 0 else (gp.fy / 2, gp.fx / 2)
                if n % 180 == 0:
                    x = (self.hx - ex) * (1 if n == 0 else -1)
                    y = rng.choice((-1, 1)) * (self.hy - ey) if where == "corner" else rng.uniform(-self.hy + ey, self.hy - ey)
                else:
                    y = (self.hy - ey) * (1 if n == 90 else -1)
                    x = rng.choice((-1, 1)) * (self.hx - ex) if where == "corner" else rng.uniform(-self.hx + ex, self.hx - ex)
                yaw, margin, middle = n + 180, 4, False
            else:
                yaw = rng.choice((0, 90))
                ex, ey = (gp.fx / 2, gp.fy / 2) if yaw == 0 else (gp.fy / 2, gp.fx / 2)
                if self.hx < ex or self.hy < ey: return False
                x, y = rng.uniform(-self.hx + ex + 70, self.hx - ex - 70), rng.uniform(-self.hy + ey + 70, self.hy - ey - 70)
                margin, middle = 50, True
            if self._ok(x, y, ex, ey, margin, middle):
                self.rects.append((x, y, ex, ey))
                (wx, wy), ang = self.world(x, y)
                self.out.append(gp.build(name, wx, wy, ang + yaw))
                return wx, wy, ang + yaw        # where it went (truthy)
        return False


def dress_house(hall, h, rng):
    hd = house_doors(h)
    roles = room_roles(h, hd)
    out = []
    for ri, (room, role) in enumerate(zip(h["rooms"], roles)):
        fill = RoomFill(room, [p for p, a, b, _ in hd if ri in (a, b)], rng)
        fill.doors += [fill.local(p) for p in h.get("wide", ()) if abs(fill.local(p)[0]) <= fill.hx + 40
                       and abs(fill.local(p)[1]) <= fill.hy + 40]
        base = f"{hall} H{h['no']} R{ri}"
        kit = []
        for part in role.split("+"):
            if part == "studio": kit += [(bed, "wall"), (sofa_set, "wall"), (counter, "wall"), (fridge, "wall"), (tv_unit, "wall")]
            else: kit += ROOM_KIT[part]
        if role == "living" and "kitchen" not in roles: kit = kit[:2] + ROOM_KIT["kitchenette"] + kit[2:]
        k = 0
        for build, where in kit:
            more = where.endswith("+")
            while True:
                k += 1
                if not fill.place(build(rng), where.rstrip("+"), f"{base} {build.__name__} {k}") or not more: break
        target, extras = ROOM_FILL[role.split("+")[0]]
        fails = 0
        while fails < 6 and sum(4 * ex * ey for _, _, ex, ey in fill.rects) < target * 4 * fill.hx * fill.hy:
            build, where = rng.choice(extras)
            k += 1
            if not fill.place(build(rng), where, f"{base} {build.__name__} {k}"): fails += 1
        (cx, cy), ang = fill.world(0, 0)
        if role in ROOM_FLOOR:      # tiled floor over the house colour
            out.append(ibox(f"{base} Tiles", "Floor", cx, cy, ang, 2 * fill.hx, 2 * fill.hy, color=ROOM_FLOOR[role], z=FLOOR - 2.5))
        out.append(go(f"{base} Light", [{"__type": "Sandbox.PointLight", "__guid": g(base + "/light"), "__enabled": True,
                                         "LightColor": ROOM_LIGHT.get(role.split("+")[0], "1,0.82,0.6,1"),
                                         "Radius": round(1.4 * max(fill.hx, fill.hy, 200)), "Attenuation": 1.4,
                                         "Shadows": False}], pos=f"{cx:.1f},{cy:.1f},{FLOOR + 190}"))
        out += fill.out
    return out


# ── Street props (cyberpunk housing street): neon lamp posts down both kerbs, a dashed centre line, ad stands, loading
# bays outside the warehouses, and the alleys full of bins, dumpsters and junk.
def dumpster(rng):
    gp = Grp(62, 130).box(0, 0, 62, 130, 52, rng.choice(("0.14,0.26,0.18,1", "0.30,0.18,0.10,1", "0.16,0.18,0.28,1")))
    return gp.box(0, 0, 66, 134, 4, DARK, z=52)


BIN = 14 * 2.3         # a bin (barrel_01 at 2.3) is this wide


def bins(rng):          # one or two bins side by side along the wall (never stacked), maybe a rubbish bag at the end
    n = 1 if rng.random() < 0.45 else 2
    bag = rng.random() < 0.5
    bl = rng.uniform(18, 26)
    length = n * (BIN + 1) + (bl + 1 if bag else 0)
    gp = Grp(BIN, length)
    y, d = (-length / 2, 1) if rng.random() < 0.5 else (length / 2, -1)     # lay the row out from either end
    for _ in range(n):
        gp.add("barrel_01", y=y + d * BIN / 2, s=2.3)
        y += d * (BIN + 1)
    if bag:     # in the row, no deeper than a bin, so the collision stays a thin strip along the wall
        gp.box(-BIN / 2 + 12, y + d * bl / 2, 24, bl, rng.uniform(10, 16),
               rng.choice(("0.05,0.06,0.06,1", "0.12,0.20,0.12,1", "0.18,0.18,0.20,1")), yaw=rng.uniform(-6, 6))
    return gp


# crates at 1.8: (model, yaw in the group, depth out from the wall, length along it); crate_02 turned to lie along the wall
JUNK = [("crate_01", 0, 26 * 1.8, 29 * 1.8), ("crate_wide_01", 0, 26 * 1.8, 49 * 1.8), ("crate_02", 90, 28 * 1.8, 55 * 1.8)]
CRATE_H = 42            # crate_01 / crate_wide_01 height at 1.8: a crate stacked on top sits here


def junk(rng):          # loose crates in a row along the wall, squared up; now and then one stacked on top
    row = [rng.choice(JUNK) for _ in range(2 if rng.random() < 0.7 else 3)]
    depth = max(d for _, _, d, _ in row)
    length = sum(l for *_, l in row) + 2 * (len(row) - 1)
    gp = Grp(depth, length)
    y = -length / 2
    tops = []
    for m, yaw, d, l in row:
        gp.add(m, x=-depth / 2 + d / 2, y=y + l / 2, yaw=yaw + rng.uniform(-3, 3), s=1.8)
        if m != "crate_02": tops.append((-depth / 2 + d / 2, y + l / 2))
        y += l + 2
    if tops and rng.random() < 0.6:     # stacked crates can overlap the ones under them, that's fine
        x, y = rng.choice(tops)
        gp.add("crate_01", x=x, y=y + rng.uniform(-8, 8), z=CRATE_H, yaw=rng.uniform(-12, 12), s=1.8)
    return gp


def alley_mouths(info):
    """(e0, e1) angles of each cross alley."""
    lo, block, alley = info["lo"], info["block"], info["alley"]
    return [(lo + (k + 1) * block + k * alley, lo + (k + 1) * block + (k + 1) * alley) for k in range(2)]


def pack_alley(name, e0, e1, r0, r1, items, clear, rng):
    """Props against the two side walls of one alley row, each wall a line of them that never overlap."""
    out, used = [], {1: [], -1: []}       # per wall: (r, length along it) of what's there
    for i, gp in enumerate(items):
        for _ in range(20):
            edge, sgn = rng.choice(((e0, 1), (e1, -1)))       # sgn: into the alley from that wall
            r = rng.uniform(r0 + 30 + gp.fy / 2, r1 - 30 - gp.fy / 2)
            if any(abs(r - q) < (gp.fy + ql) / 2 + 8 for q, ql in used[sgn]): continue
            a = edge + sgn * math.degrees((T / 2 + gp.fx / 2 + 2) / r)
            x, y = polar(a, r, 0)
            if clear(x, y, 130 + gp.fy / 2):
                out.append(gp.build(f"{name} {i}", x, y, a + 90 * sgn))
                used[sgn].append((r, gp.fy))
                break
    return out


def kerb_line(hall, side, r, lo, hi, pick, mouths, lamp_angles, clear, rng, mouth_prop=None):
    """Rubbish along one kerb, end to end with gaps, never overlapping; kept off doorways and lamps, and out of the
    alley mouths (each mouth may get mouth_prop tucked against one of its corners, leaving the way in open)."""
    out, a, n = [], lo + rng.uniform(0, 1), 0

    def put(gp, ac, rr):
        nonlocal n
        x, y = polar(ac, rr, 0)
        out.append(gp.build(f"{hall} Kerb {side}-{n}", x, y, ac + (0 if side == 0 else 180)))
        n += 1

    def at(gp): return r + (gp.fx / 2 if side == 0 else -gp.fx / 2)
    while a < hi:
        gp = pick(rng)
        rr = at(gp)
        half = math.degrees(gp.fy / 2 / rr)
        ac = a + half
        x, y = polar(ac, rr, 0)
        pad = math.degrees(20 / rr)
        if ac + half < hi and clear(x, y, 85 + gp.fy / 2) \
                and not any(ac + half > m0 - pad and ac - half < m1 + pad for m0, m1 in mouths) \
                and all(abs(ac - la) > half + math.degrees(35 / rr) for la in lamp_angles):
            put(gp, ac, rr)
            a = ac + half + math.degrees(rng.uniform(40, 240) / r)
        else:
            a += math.degrees(rng.uniform(20, 60) / r)
    if mouth_prop:
        for m0, m1 in mouths:
            if rng.random() < 0.6:
                gp = mouth_prop(rng)
                rr = at(gp)
                half = math.degrees(gp.fy / 2 / rr)
                ac = m0 + half if rng.random() < 0.5 else m1 - half     # flush with the alley's corner
                if all(abs(ac - la) > half + math.degrees(35 / rr) for la in lamp_angles) and clear(*polar(ac, rr, 0), 85 + gp.fy / 2):
                    put(gp, ac, rr)
    return out


def street(hall, info, rng):
    out = []
    doors = [polar(a, r, 0) for a, r in info["front"]] + [polar(e, d, 0) for e, d in info["side"]]

    def clear(x, y, d): return all(math.hypot(x - px, y - py) > d for px, py in doors)

    lo, hi, block, alley = info["lo"], info["hi"], info["block"], info["alley"]
    rmid = (ROAD_IN + ROAD_OUT) / 2
    # centre line dashes
    a, k = lo - ENTRY, 0
    while a < hi + ENTRY:
        x, y = polar(a, rmid, 0)
        out.append(ibox(f"{hall} Dash {k}", "Floor", x, y, a + 90, 120, 10, color="0.85,0.68,0.15,1", z=FLOOR - 4.5))
        a += math.degrees(320 / rmid); k += 1
    # neon lamp posts on both kerbs, staggered
    for side, r, face in ((0, ROAD_IN + 45, 0), (1, ROAD_OUT - 45, 180)):
        step = math.degrees(900 / r)
        a, k = lo - ENTRY / 2 + side * step / 2, 0
        while a < hi + ENTRY / 2:
            x, y = polar(a, r, 0)
            if clear(x, y, 150):
                post = lamp(f"{hall} Lamp {side}-{k}", x, y, a + face, head=180, color=NEON[k % len(NEON)], radius=650)
                out.append(post)
                if k % 2 == 0:      # a bin on the kerb beside every other lamp
                    ba = a + math.degrees(70 / r)
                    bx, by = polar(ba, r, 0)
                    if clear(bx, by, 130):
                        out.append(prop(f"{hall} Kerb Bin {side}-{k}", bx, by, 0, (36, 36),
                                        [model(f"{hall} Kerb Bin {side}-{k} Can", FUR + "sm_prop_barrel_01.vmdl", scale=2.3)]))
            a += step; k += 1
    # ad stands and loading bays along the kerbs, one try per block front
    for h in info["houses"]:
        a0, a1, r0, r1 = h["box"]
        road = h["road"]
        r, face = (road + 40, 180) if h["row"] == 0 else (road - 40, 0)
        if h["warehouse"]:       # a loading bay between the two doors: a hazard pad with a cart and crates on it
            am = (h["front"][0] + h["front"][1]) / 2
            x, y = polar(am, road + (70 if h["row"] == 0 else -70), 0)
            out.append(ibox(f"{hall} H{h['no']} Bay", "Floor", x, y, am, 120, 300, color="0.55,0.45,0.08,1", z=FLOOR - 4))
            bay = Grp(116, 116 + 30 + 44)
            bay.box(0, -37, 116, 116, 6, "0.36,0.28,0.18,1")
            for yy in (-66, -8):
                bay.add("crate_wide_01", x=-29, y=yy + 0, z=6, yaw=90, s=2.0).add("crate_01", x=29, y=yy, z=6, s=2.0)
            bay.add("cart_filled_01", x=0, y=58, yaw=0, s=1.3)
            x, y = polar(am, road + (75 if h["row"] == 0 else -75), 0)
            out.append(bay.build(f"{hall} H{h['no']} Bay Load", x, y, am + (0 if h["row"] == 0 else 180)))
        elif rng.random() < 0.35:
            for _ in range(8):
                am = rng.uniform(a0, a1)
                x, y = polar(am, r, 0)
                if clear(x, y, 170):
                    out.append(kiosk(f"{hall} H{h['no']} Ad", x, y, am + face, rng.choice((1, 2))))
                    nx, ny = polar(am, r + (60 if face == 180 else -60), 0)
                    out.append(go(f"{hall} H{h['no']} Ad Glow", [{"__type": "Sandbox.PointLight", "__guid": g(f"{hall}/{h['no']}/adglow"),
                               "__enabled": True, "LightColor": rng.choice(NEON), "Radius": 300, "Attenuation": 1.5,
                               "Shadows": False}], pos=f"{nx:.1f},{ny:.1f},{FLOOR + 80}"))
                    break
    # alleys: junk against both walls of each alley, in both rows, and a dim neon light
    for k in range(2):
        e0 = lo + (k + 1) * block + k * alley      # the alley runs from angle e0 to e0 + alley
        e1 = e0 + alley
        for row, (r0, r1) in enumerate(((R_IN, ROAD_IN), (ROAD_OUT, R_OUT))):
            items = [dumpster(rng)] + [bins(rng) for _ in range(rng.randint(3, 5))] + [junk(rng) for _ in range(rng.randint(1, 3))]
            out += pack_alley(f"{hall} Alley {k}{row}", e0, e1, r0, r1, items, clear, rng)
            x, y = polar(e0 + alley / 2, (r0 + r1) / 2, 0)
            out.append(go(f"{hall} Alley {k}{row} Light", [{"__type": "Sandbox.PointLight", "__guid": g(f"{hall}/alley/{k}{row}"),
                          "__enabled": True, "LightColor": rng.choice(NEON[1:]), "Radius": 520, "Attenuation": 1.6,
                          "Shadows": False}], pos=f"{x:.1f},{y:.1f},{FLOOR + 170}"))
    return out


# ── Slum dressing (SLUM_HALLS): cheap, worn furniture; looted houses get things tipped over, wrecks get rubble and junk.
GRIME = ["0.34,0.31,0.26,1", "0.28,0.30,0.27,1", "0.36,0.29,0.24,1", "0.26,0.25,0.28,1"]
DIRTY = "0.52,0.50,0.44,1"
LITTER = ["foodpacket_01", "foodpacket_02", "foodpacket_03", "foodpacket_04"]


def mattress(rng):      # a mattress on the floor with a rumpled blanket
    gp = Grp(70, 130).box(0, 0, 70, 130, 12, rng.choice(GRIME))
    return gp.box(rng.uniform(-6, 6), rng.uniform(-5, 30), 64, rng.uniform(55, 80), 3, rng.choice(RUGS), z=12,
                  yaw=rng.uniform(-12, 12))


def slum_bed(rng): return mattress(rng) if rng.random() < 0.6 else Grp(130, 67).add("bed_03", tint=DIRTY)
def crate_table(rng):   # a crate for a table, a food tray on it
    return Grp(30, 32).add("crate_01", s=(1.1, 1.1, 1.5), yaw=rng.choice((0, 90))).add("foodtray_01", z=36, yaw=rng.uniform(0, 360))
def crate_tv(rng): return Grp(30, 32).add("crate_01", s=(1.1, 1.1, 1.3)).add("screen_01", z=31.5, yaw=0, s=(1.6, 1.8, 1))
def old_chair(rng): return Grp(29, 66).add("straightseat_02", s=(1, 0.41, 1), tint=DIRTY)
def stove(rng): return Grp(61, 141).add("table_01", tint=DIRTY).add(rng.choice(LITTER), x=5, y=rng.uniform(-40, 40), z=33.5, yaw=rng.uniform(0, 360), s=2)
def old_fridge(rng): return Grp(40, 45).box(0, 0, 40, 45, 85, DIRTY)
def boxes(rng): return Grp(40, 70).add("detail_box_03", yaw=0)
def stool(rng): return Grp(22, 22, block=False).add("stool_01", yaw=rng.uniform(0, 360))
def heater(rng): return Grp(55, 43).add("battery_02").light(0, 0, 30, "1,0.45,0.15,1", 140)
def bin_bag(rng): return bins(rng)


# looted: furniture knocked over, boxes torn open
def tipped_fridge(rng): return Grp(85, 45).box(0, 0, 85, 45, 40, DIRTY)
def tipped_wardrobe(rng): return Grp(90, 95).box(0, 0, 90, 95, 32, WOOD)
def tipped_stool(rng): return Grp(26, 21, block=False).add("stool_01", z=9, pitch=90, yaw=rng.uniform(0, 360))
def tipped_chair(rng): return Grp(41, 66).add("straightseat_02", s=(1, 0.41, 1), pitch=-90, x=6, z=0, tint=DIRTY)
def spilled_crates(rng):  # a crate knocked askew, its contents spilled beside it (small bits, you walk through them)
    gp = Grp(80, 88)
    gp.add("crate_02", x=-18, yaw=rng.choice((90, 270)) + rng.uniform(-15, 15), s=1.4)
    for _ in range(rng.randint(1, 3)):
        m = rng.choice(("crate_ammo_01", "crate_health_01", "crate_ammo_02", "detail_box_04"))
        sx, sy = MB[m][:2]
        for _ in range(12):
            x, y, yaw = rng.uniform(-30, 30), rng.uniform(-30, 30), rng.uniform(0, 360)
            _, _, ex, ey = aabb(x, y, sx, sy, yaw)
            if abs(x) + ex < 40 and abs(y) + ey < 44 and gp.free(x, y, ex, ey, 2):
                gp.add(m, x=x, y=y, yaw=yaw, solid=False)
                break
    return gp


# wrecks
def rubble(rng):
    m, sc = rng.choice(("rubble_pile_01", "rubble_pile_02")), rng.uniform(1.5, 2.6)
    d = max(MB[m][:2]) * sc * 0.85      # the pile's spread (it's round-ish, whatever way it's turned)
    gp = Grp(d, d, block=rng.random() < 0.5)
    gp.add(m, s=sc, yaw=rng.uniform(0, 360))
    if rng.random() < 0.5: gp.add("rubble_pebbles_02", x=rng.uniform(-d / 5, d / 5), y=rng.uniform(-d / 5, d / 5), s=1.2, yaw=rng.uniform(0, 360))
    return gp
def wreckage(rng):      # a fallen ceiling panel and a broken pipe
    gp = Grp(70, 70, block=False).add("detail_panel_broken_01", yaw=rng.uniform(0, 360), s=1.3)
    if rng.random() < 0.6: gp.add("detail_pipe_broken_01", x=rng.uniform(-15, 15), y=rng.uniform(-15, 15), z=7, yaw=rng.uniform(0, 360))
    return gp


SLUM_KIT = {
    "den": [(slum_bed, "wall"), (crate_tv, "wall"), (old_chair, "wall"), (boxes, "wall")],
    "sbed": [(slum_bed, "wall"), (boxes, "wall"), (heater, "wall")],
    "skitchen": [(stove, "wall"), (old_fridge, "wall"), (stool, "middle")],
    "sbath": [(toilet, "wall"), (sink, "wall")],
}
LOOTED_KIT = {
    "den": [(mattress, "middle"), (tipped_chair, "wall"), (spilled_crates, "middle"), (tipped_stool, "middle"), (boxes, "wall")],
    "sbed": [(mattress, "middle"), (tipped_wardrobe, "wall"), (spilled_crates, "middle")],
    "skitchen": [(stove, "wall"), (tipped_fridge, "middle"), (tipped_stool, "middle")],
    "sbath": [(toilet, "wall"), (spilled_crates, "corner")],
}
RUIN_KIT = [(rubble, "middle"), (rubble, "corner"), (wreckage, "middle"), (junk, "wall"), (rubble, "wall"), (spilled_crates, "middle")]


def litter(base, fill, rng, n, kinds=LITTER):
    """Loose rubbish strewn over a room's floor (blocks nothing)."""
    out = []
    for k in range(n):
        x, y = rng.uniform(-fill.hx + 10, fill.hx - 10), rng.uniform(-fill.hy + 10, fill.hy - 10)
        (wx, wy), ang = fill.world(x, y)
        m = rng.choice(kinds)
        big = m.startswith("rubble")
        out.append(model(f"{base} Litter {k}", FUR + (f"sm_env_{m}.vmdl" if big else f"sm_prop_{m}.vmdl"),
                         pos=f"{wx:.1f},{wy:.1f},{FLOOR + 0.5}", rot=quat(rng.uniform(0, 360)),
                         scale=rng.uniform(0.8, 1.3) if big else rng.uniform(1.6, 2.4)))
    return out


def scorch(name, x, y, rng, s=1.0):
    """A burn mark on the floor: a couple of overlapping black patches."""
    out = []
    for k in range(rng.randint(1, 3)):
        out.append(ibox(f"{name} {k}", "Floor", x + rng.uniform(-30, 30) * s, y + rng.uniform(-30, 30) * s, rng.uniform(0, 360),
                        rng.uniform(70, 170) * s, rng.uniform(60, 140) * s, color=rng.choice(("0.04,0.04,0.04,1", "0.07,0.06,0.05,1")),
                        z=FLOOR - 2.2 + k * 0.1))
    return out


def small_fire(name, x, y, rng):
    """A smouldering heap: rubble with a low orange glow."""
    return go(name, children=[
        model(f"{name} Heap", FUR + "sm_env_rubble_pile_02.vmdl", rot=quat(rng.uniform(0, 360)), scale=rng.uniform(1.2, 1.8)),
        go(f"{name} Glow", [{"__type": "Sandbox.PointLight", "__guid": g(name + "/l"), "__enabled": True,
                             "LightColor": rng.choice(("1,0.45,0.12,1", "1,0.55,0.2,1")), "Radius": rng.randint(220, 340),
                             "Attenuation": 1.8, "Shadows": False}], pos="0,0,30")], pos=f"{x:.1f},{y:.1f},{FLOOR}")


def dress_war(hall, h, rng):
    """Warzone house: no furniture. Wrecks are full of rubble, junk and burn marks; standing houses just have debris."""
    hd = house_doors(h)
    ruin = h["state"] == "ruin"
    out = []
    for ri, room in enumerate(h["rooms"]):
        fill = RoomFill(room, [p for p, a, b, _ in hd if ri in (a, b)], rng)
        base = f"{hall} H{h['no']} R{ri}"
        kit = rng.sample(RUIN_KIT, rng.randint(3, 5)) if ruin else rng.sample(RUIN_KIT, rng.randint(0, 2))
        for k, (build, where) in enumerate(kit):
            fill.place(build(rng), where, f"{base} {build.__name__} {k}")
        area = 4 * fill.hx * fill.hy / 10000
        out += litter(base, fill, rng, round((0.7 if ruin else 0.35) * area), LITTER + ["rubble_pebbles_01", "rubble_pebbles_02"] * 2)
        if ruin and rng.random() < 0.6:
            (sx, sy), _ = fill.world(rng.uniform(-fill.hx / 2, fill.hx / 2), rng.uniform(-fill.hy / 2, fill.hy / 2))
            out += scorch(f"{base} Scorch", sx, sy, rng)
        if ruin and rng.random() < 0.12:
            (fx, fy), _ = fill.world(rng.uniform(-fill.hx / 2, fill.hx / 2), rng.uniform(-fill.hy / 2, fill.hy / 2))
            out.append(small_fire(f"{base} Fire", fx, fy, rng))
        out += fill.out
    return out


def pc_desk():
    """The station computer's desk set (prefabs/props/station_computer.prefab) as a group: back to the wall, the stool
    out in the room. Visual only; the working computer is a separate always-loaded object (house_logic)."""
    gp = Grp(64, 64)
    gp.parts += [("m", FUR + "sm_prop_desk_small_01.vmdl", -12, 0, 0, 180, 0, (1, 1, 1), None),
                 ("m", FUR + "sm_prop_screen_01.vmdl", -21, 8.4, 38.5, 0, 50, (1, 1, 1), None),
                 ("m", FUR + "sm_prop_screen_01.vmdl", -21, -8.4, 38.5, 0, 50, (1, 1, 1), None),
                 ("m", FUR + "sm_prop_stool_01.vmdl", 20, 0, 0, 0, 0, (1, 1, 1), None),
                 ("l", None, -8, 0, 49.7, 0, 0, 110, "0.45,0.6,1.4,1")]
    return gp


def storage_crate(): return single("crate_wide_01", 1.6)


LOOTBOX = "prefabs/props/lootbox.prefab"
LOOTBOX_TABLE = "loot/house_lootbox.loot"   # the small lootboxes' table (in their prefab)
CRATE_TABLE = "loot/house_crate.loot"       # the big house crates' table (bigger stacks, rusty gun, tier 2 armor)
LOOTBOX_SIZE = (37, 41)     # its InteriorBox (crate_01 at 1.4)


def lootbox(hall, h, fill, base):
    """A searchable crate (Code/Interior/Lootbox.cs) against a wall of the house's front room. The prefab is copied in
    whole (its own model and wall), as a gameplay object: it stays loaded, never streamed."""
    at = fill.place(Grp(*LOOTBOX_SIZE, block=False), "wall", f"{base} Lootbox Spot")
    if not at: return []
    fill.out.pop()      # the empty group only reserved the spot
    x, y, yaw = at
    return [prefab_copy(f"{hall} H{h['no']} Lootbox", LOOTBOX, f"{x:.1f},{y:.1f},{FLOOR}", yaw_rot(yaw))]


def house_logic(hall, h, kind, at):
    """An always-loaded gameplay object for a lived-in slum house: its working computer or its storage crate (the
    owner's own crate, Code/Quests/HouseCrate.cs). at = (x, y, yaw) of the visual it belongs to."""
    x, y, yaw = at
    name = f"{hall} H{h['no']} {kind}"
    if kind == "Computer":
        comp = {"__type": "SpaceBox.StationComputer", "__guid": g(name + "/c"), "__enabled": True,
                "ComputerName": f"Home{h['no']:02d}", "Prompt": "Use computer", "Range": 120,
                "Hall": hall, "HouseNumber": h["no"]}
    else:
        comp = {"__type": "SpaceBox.HouseCrate", "__guid": g(name + "/c"), "__enabled": True,
                "Hall": hall, "House": h["no"], "Range": 110, "Prompt": "Search crate", "Table": CRATE_TABLE, "Size": 16}
    return go(name, [comp], pos=f"{x:.1f},{y:.1f},{FLOOR}", rot=yaw_rot(yaw))


def dress_slum(hall, h, rng):
    hd = house_doors(h)
    state = h["state"]
    out = []
    n_rooms = len(h["rooms"])
    for ri, room in enumerate(h["rooms"]):
        role = h["fixed"][ri]
        fill = RoomFill(room, [p for p, a, b, _ in hd if ri in (a, b)], rng)
        base = f"{hall} H{h['no']} R{ri}"
        # A lived-in house: a computer and the storage crate in the back room (the bedroom: its bed comes with the
        # room's kit). Every house, whatever its state, has a lootbox in the front room. First, so they always find room.
        if state == "lived" and ri == n_rooms - 1:
            at = fill.place(pc_desk(), "wall", f"{base} Computer Desk")
            if at: out.append(house_logic(hall, h, "Computer", at))
            at = fill.place(storage_crate(), "wall", f"{base} Storage Crate")
            if at: out.append(house_logic(hall, h, "Crate", at))
        if ri == 0: out += lootbox(hall, h, fill, base)
        if state == "ruin": kit = rng.sample(RUIN_KIT, rng.randint(2, 4))
        elif state == "looted": kit = LOOTED_KIT[role]
        else: kit = SLUM_KIT[role]
        for k, (build, where) in enumerate(kit):
            if state == "lived" and k > 1 and rng.random() < 0.3: continue      # sparse: not every room has everything
            fill.place(build(rng), where, f"{base} {build.__name__} {k}")
        if state != "ruin" and rng.random() < 0.35: fill.place(bin_bag(rng), "corner", f"{base} bin_bag")
        area = 4 * fill.hx * fill.hy / 10000
        n = {"lived": 0.15, "looted": 0.6, "ruin": 0.5}[state] * area
        kinds = LITTER + ["rubble_pebbles_01", "rubble_pebbles_02"] if state == "ruin" else LITTER
        out += litter(base, fill, rng, round(n), kinds)
        (cx, cy), ang = fill.world(0, 0)
        if role == "sbath" and state != "ruin":
            out.append(ibox(f"{base} Tiles", "Floor", cx, cy, ang, 2 * fill.hx, 2 * fill.hy, color="0.40,0.44,0.44,1", z=FLOOR - 2.5))
        lit = {"lived": rng.random() < 0.85, "looted": rng.random() < 0.4, "ruin": rng.random() < 0.25}[state]
        if lit:
            color = "0.55,0.65,0.8,1" if state == "ruin" else rng.choice(("1,0.72,0.45,1", "1,0.62,0.35,1", "0.9,0.9,0.75,1"))
            out.append(go(f"{base} Light", [{"__type": "Sandbox.PointLight", "__guid": g(base + "/light"), "__enabled": True,
                                             "LightColor": color, "Radius": round(1.2 * max(fill.hx, fill.hy, 180)),
                                             "Attenuation": 1.6, "Shadows": False}], pos=f"{cx:.1f},{cy:.1f},{FLOOR + 180}"))
        out += fill.out
    return out


def fire_barrel(rng):   # a burning drum: a barrel with an orange glow
    return Grp(36, 36).add("barrel_01", s=2.4, tint="0.35,0.25,0.2,1").light(0, 0, 80, "1,0.5,0.15,1", 420)


def burnt_dumpster(rng): return Grp(62, 130).box(0, 0, 62, 130, 48, "0.07,0.06,0.05,1").box(0, 0, 66, 134, 3, "0.03,0.03,0.03,1", z=48)
def burnt_cart(rng): return single("cart_01", 1.3, tint="0.12,0.10,0.09,1")
def barricade(rng):     # crates and bits of panel piled along the kerb
    row = [rng.choice(JUNK[:2]) for _ in range(rng.randint(3, 4))]
    length = sum(l for *_, l in row) + 2 * (len(row) - 1)
    gp = Grp(26 * 1.8, length)
    y = -length / 2
    for m, yaw, d, l in row:
        gp.add(m, y=y + l / 2, yaw=rng.uniform(-3, 3), s=1.8)
        y += l + 2
    return gp.add("detail_panel_broken_01", y=rng.uniform(-length / 4, length / 4), z=CRATE_H, yaw=rng.uniform(0, 360), s=1.2)


RADIO = "prefabs/props/radio.prefab"
RADIO_COUNT = 5         # per slum hall, spread evenly down the main road, alternating kerbs
RADIO_SIZE = (24, 60)   # its InteriorBox (the radio model at 1.8)
RADIO_TRACKS = 4        # Code/Interior/Radio.cs Tracks


def radios(hall, info, lamps, clear):
    """Street radios (Code/Interior/Radio.cs) against the kerbs, end to end down the road: evenly spaced, each nudged
    along until it's off the doorways, alley mouths and lamps. Their angles are added to lamps[side] so the kerb rubbish
    keeps clear of them too. Gameplay objects (always loaded): each plays its own song."""
    out = []
    lo, hi = info["lo"], info["hi"]
    mouths = alley_mouths(info)
    for k in range(RADIO_COUNT):
        side = k % 2
        r = ROAD_IN + 30 + RADIO_SIZE[0] / 2 if side == 0 else ROAD_OUT - 30 - RADIO_SIZE[0] / 2
        half = math.degrees(RADIO_SIZE[1] / 2 / r)
        pad = math.degrees(40 / r)
        a0 = lo + (k + 0.5) * (hi - lo) / RADIO_COUNT
        for step in range(200):     # try 0, +s, -s, +2s, -2s... until it fits
            a = a0 + (1 if step % 2 else -1) * ((step + 1) // 2) * math.degrees(15 / r)
            x, y = polar(a, r, 0)
            if lo < a - half and a + half < hi and clear(x, y, 100) \
                    and not any(a + half > m0 - pad and a - half < m1 + pad for m0, m1 in mouths) \
                    and all(abs(a - la) > half + math.degrees(50 / r) for la in lamps[side]):
                break
        else:
            continue
        lamps[side].append(a)
        o = prefab_copy(f"{hall} Radio {k}", RADIO, f"{x:.1f},{y:.1f},{FLOOR}", yaw_rot(a + (0 if side == 0 else 180)))
        for c in o["Components"]:
            if c["__type"] == "SpaceBox.Radio": c["Track"] = k % RADIO_TRACKS
        out.append(o)
    return out


def slum_street(hall, info, rng, war=False):
    """The slum street: faded, broken centre line; dim lamps, a few dead; heaps of rubbish bags, junk and dumpsters along
    both kerbs; burning drums; litter all over the road; alleys choked with junk."""
    out = []
    doors = [polar(a, r, 0) for a, r in info["front"]] + [polar(e, d, 0) for e, d in info["side"]]

    def clear(x, y, d): return all(math.hypot(x - px, y - py) > d for px, py in doors)

    lo, hi, block, alley = info["lo"], info["hi"], info["block"], info["alley"]
    rmid = (ROAD_IN + ROAD_OUT) / 2
    a, k = lo - ENTRY, 0
    while a < hi + ENTRY:
        if rng.random() < 0.6:
            x, y = polar(a, rmid, 0)
            out.append(ibox(f"{hall} Dash {k}", "Floor", x, y, a + 90, rng.uniform(50, 120), 10, color="0.45,0.38,0.14,1", z=FLOOR - 4.5))
        a += math.degrees(320 / rmid); k += 1
    lamps = {0: [], 1: []}      # lamp angles per kerb
    for side, r, face in ((0, ROAD_IN + 45, 0), (1, ROAD_OUT - 45, 180)):
        step = math.degrees(1100 / r)
        a, k = lo - ENTRY / 2 + side * step / 2, 0
        while a < hi + ENTRY / 2:
            x, y = polar(a, r, 0)
            if clear(x, y, 150):
                dead = rng.random() < (0.55 if war else 0.3)
                post = lamp(f"{hall} Lamp {side}-{k}", x, y, a + face, head=180,
                            color=rng.choice(("1,0.6,0.3,1", "0.9,0.85,0.6,1", NEON[1])), radius=480)
                if dead: post["Children"] = post["Children"][:1]       # no light
                out.append(post)
                lamps[side].append(a)
            a += step; k += 1
    if not war:
        out += radios(hall, info, lamps, clear)
    # kerbside rubbish: bins, junk, dumpsters and burning drums along both kerbs, kept off the doorways and out of the
    # alley mouths (a lamp or one dumpster by the corner is all that goes there)
    kinds =((bins, junk, rubble, rubble, burnt_dumpster, burnt_cart, fire_barrel, barricade, spilled_crates) if war
             else (bins, bins, bins, junk, dumpster, fire_barrel, spilled_crates))
    for side, r in ((0, ROAD_IN + 30), (1, ROAD_OUT - 30)):
        out += kerb_line(hall, side, r, lo, hi, lambda q: q.choice(kinds)(q), alley_mouths(info), lamps[side], clear, rng,
                         burnt_dumpster if war else dumpster)
    if war:     # burn marks and smouldering heaps across the road, bigger rubble scattered between them
        for k in range(int((hi - lo) * 0.9)):
            x, y = polar(rng.uniform(lo - ENTRY, hi + ENTRY), rng.uniform(ROAD_IN + 80, ROAD_OUT - 80), 0)
            out += scorch(f"{hall} Road Scorch {k}", x, y, rng, rng.uniform(1.0, 1.8))
        for k in range(int((hi - lo) * 0.25)):
            x, y = polar(rng.uniform(lo, hi), rng.choice((ROAD_IN + 140, ROAD_OUT - 140)), 0)
            out.append(small_fire(f"{hall} Road Fire {k}", x, y, rng))
        for k in range(int((hi - lo) * 2)):
            x, y = polar(rng.uniform(lo - ENTRY, hi + ENTRY), rng.uniform(ROAD_IN + 20, ROAD_OUT - 20), 0)
            out.append(model(f"{hall} Road Rubble {k}", FUR + f"sm_env_{rng.choice(('rubble_pile_01', 'rubble_pile_02', 'rubble_pebbles_01'))}.vmdl",
                             pos=f"{x:.1f},{y:.1f},{FLOOR + 0.5}", rot=quat(rng.uniform(0, 360)), scale=rng.uniform(1.2, 2.4)))
    # litter across the road
    for k in range(int((hi - lo) * 4)):
        a, r = rng.uniform(lo - ENTRY, hi + ENTRY), rng.uniform(ROAD_IN + 20, ROAD_OUT - 20)
        x, y = polar(a, r, 0)
        m = rng.choice(LITTER + LITTER + ["rubble_pebbles_02", "rubble_pile_02"])
        big = m.startswith("rubble")
        out.append(model(f"{hall} Road Litter {k}", FUR + (f"sm_env_{m}.vmdl" if big else f"sm_prop_{m}.vmdl"),
                         pos=f"{x:.1f},{y:.1f},{FLOOR + 0.5}", rot=quat(rng.uniform(0, 360)),
                         scale=rng.uniform(0.8, 1.4) if big else rng.uniform(1.8, 2.6)))
    # alleys: junk lined up along both side walls, the middle left clear to walk down
    for k, (e0, e1) in enumerate(alley_mouths(info)):
        for row, (r0, r1) in enumerate(((R_IN, ROAD_IN), (ROAD_OUT, R_OUT))):
            items = [dumpster(rng)] + ([fire_barrel(rng)] if rng.random() < 0.5 else []) + \
                    [bins(rng) for _ in range(rng.randint(2, 3))] + [junk(rng) for _ in range(rng.randint(1, 2))] + [rubble(rng)]
            out += pack_alley(f"{hall} Alley {k}{row}", e0, e1, r0, r1, items, clear, rng)
    return out


# ── Doors: a sliding door (models/doors, Code/Interior/Door.cs) in every normal-width doorway of a house (road, alley and
# between rooms), in the slums first (DOOR_HALLS). Wrecks' blown-open fronts, holes and inside doorways get none. Doors in wrecks are
# jammed part (or all the way) open; lived-in and looted houses' doors work (they lock: Code/Quests/HouseLocks.cs). A door is visual only and streams with its section.
DOOR_HALLS = ("Ring SE",)
DOORS_DIR = "models/doors/"
DOOR_MID = 98.43        # the frame model spans 0..196.85 along its Y; the opening's middle is here
DOOR_SLIDE = 104        # the panel is 103 wide; this clears the frame's opening


def house_door(name, x, y, yaw, jam, hall, house, outer):
    """A doorway at (x, y): local X across the wall, the panel sliding along +Y into the wall."""
    off = f"0,{-DOOR_MID},0"
    light = go(f"{name} Indicator", children=[
        model(f"{name} Strip", BOX, pos="0,0,0", scale="0.28,1.4,0.08", tint="0.15,1,0.3,1"),
        go(f"{name} Glow", [{"__type": "Sandbox.PointLight", "__guid": g(name + "/glow"), "__enabled": True,
                             "LightColor": "0.15,1,0.3,1", "Radius": 170, "Attenuation": 1.4, "Shadows": False}], pos="0,0,20")],
        pos="0,0,160")
    return go(name, [{"__type": "SpaceBox.Door", "__guid": g(name + "/door"), "__enabled": True,
                      "Slide": DOOR_SLIDE, "Jammed": round(jam, 2), "Hall": hall, "House": house, "Outer": outer}],
              [model(f"{name} Frame", DOORS_DIR + "sm_bld_wall_doorframe_02.vmdl", pos=off),
               model(f"{name} Panel", DOORS_DIR + "sm_bld_wall_door_01.vmdl", pos=off), light],
              pos=f"{x:.1f},{y:.1f},{FLOOR}", rot=yaw_rot(yaw))


def house_exits(hall, h, rng):
    """Doors for a slum house's doorways: its road door, any alley door at a block's end, and the ones between rooms."""
    out = []
    a0, a1, r0, r1 = h["box"]
    for k, (kind, p, q, outer) in enumerate(h.get("exits", [])):
        if kind == "a":     # in an arc wall (road side or between rooms) at radius q, angle p: slide towards the longer side
            x, y = polar(p, q, 0)
            yaw = p if (a1 - p) >= (p - a0) else p + 180
        else:               # in a block-end (radial) wall at angle p, radius q: +Y (yaw p + 90) slides inwards
            x, y = polar(p, q, 0)
            yaw = p + 90 if (q - r0) >= (r1 - q) else p - 90
        state = h.get("state")
        jam = rng.uniform(0.5, 1.0) if state == "ruin" else 0     # looted houses lock now: their doors shut
        out.append(house_door(f"{hall} H{h['no']} Door {k}", x, y, yaw, jam, hall, h["no"], outer))
    return out


for hall in DRESS_HALLS:
    rng = random.Random(hall + "/dressing")
    info = hall_info[hall]
    hd = []
    for h in info["houses"]:
        hd += dress_war(hall, h, rng) if hall in WAR_HALLS else dress_slum(hall, h, rng) if h.get("slum") else dress_house(hall, h, rng)
    if hall in WAR_HALLS: hd += slum_street(hall, info, rng, war=True)
    else: hd += (slum_street if hall in SLUM_HALLS else street)(hall, info, rng)
    if hall in DOOR_HALLS:
        drng = random.Random(hall + "/doors")
        for h in info["houses"]: hd += house_exits(hall, h, drng)
    # Gameplay objects (house computers and crates) go on their own: a container holding one stays loaded whole.
    def is_logic(o): return any(c["__type"] in ("SpaceBox.StationComputer", "SpaceBox.HouseCrate", "SpaceBox.Lootbox", "SpaceBox.Radio") for c in o["Components"])
    kids += [o for o in hd if is_logic(o)]
    kids.append(go(f"{hall} Dressing", children=[o for o in hd if not is_logic(o)]))

# ── Streaming sections. Everything purely visual (models, lights, labels, wall and floor boxes) is cut into sections - the
# hub, each spoke corridor, each dock, each ring hall in 6 chunks - and written as its own prefab, which SpaceBox.SectionStreamer
# clones in only while it's on (or near) your screen. Gameplay objects (houses, docks, lifts, traders...) stay in the station
# prefab, always loaded. The walls and floors of each section are baked into its always-loaded StationSection marker, so
# walking, NPCs and shots work the same whether a section is drawn or not.
SECTION_DIR = "prefabs/stations/trade_station"
VISUAL = {"Sandbox.ModelRenderer", "SpaceBox.InteriorBox", "Sandbox.PointLight", "Sandbox.TextRenderer", "SpaceBox.Door"}
RING_CHUNKS = 6


def vec(s):
    p = [float(t) for t in str(s).split(",")]
    return p * 3 if len(p) == 1 else p


def qmul(a, b):
    x1, y1, z1, w1 = a; x2, y2, z2, w2 = b
    return [w1 * x2 + x1 * w2 + y1 * z2 - z1 * y2, w1 * y2 - x1 * z2 + y1 * w2 + z1 * x2,
            w1 * z2 + x1 * y2 - y1 * x2 + z1 * w2, w1 * w2 - x1 * x2 - y1 * y2 - z1 * z2]


def qrot(q, v):
    x, y, z, w = q
    r = qmul(qmul(q, [v[0], v[1], v[2], 0]), [-x, -y, -z, w])
    return r[:3]


def compose(parent, o):
    """o's transform in the frame `parent` is in ((pos, rot, scale) of o's parent), like s&box's Transform.ToWorld."""
    pp, pq, ps = parent
    lp, lq, ls = vec(o["Position"]), vec(o["Rotation"]), vec(o["Scale"])
    pos = [a + b for a, b in zip(pp, qrot(pq, [ps[i] * lp[i] for i in range(3)]))]
    return pos, qmul(pq, lq), [ps[i] * ls[i] for i in range(3)]


IDENT = ([0.0, 0.0, 0.0], [0.0, 0.0, 0.0, 1.0], [1.0, 1.0, 1.0])
refs = set(re.findall(r'"go": "([0-9a-f-]{36})"', json.dumps(kids)))


def gameplay(o):
    """Must stay loaded: a non-visual component anywhere in it, something refers to it, or it's a bare marker."""
    if o["__guid"] in refs or (not o["Components"] and not o["Children"]): return True
    return any(c["__type"] not in VISUAL for c in o["Components"]) or any(gameplay(k) for k in o["Children"])


def container(o):
    return not o["Components"] and o["Children"] and vec(o["Position"]) == [0, 0, 0] and vec(o["Rotation"]) == [0, 0, 0, 1] \
        and vec(o["Scale"]) == [1, 1, 1]


def section_of(o):
    x, y = vec(o["Position"])[:2]
    if math.hypot(x, y) <= A + 100: return "Hub", ""
    for theta, dock in DOCKS.items():
        c, s = math.cos(math.radians(theta)), math.sin(math.radians(theta))
        u, v = x * c + y * s, -x * s + y * c
        n = dock.split()[-1]
        if U0 - 100 <= u <= DOCK_ZONE_OUT + 500 and abs(v) <= W + 100: return dock, ""
        if A - 100 <= u < U0 - 100 and abs(v) <= C + 200: return f"Spoke {n}", ""
    ang = math.degrees(math.atan2(y, x))
    mid, hall = min(RING_NAMES.items(), key=lambda kv: abs((ang - kv[0] + 180) % 360 - 180))
    half = 45 - math.degrees(math.asin(W / R_IN))
    rel = (ang - mid + 180) % 360 - 180
    i = min(RING_CHUNKS - 1, max(0, int((rel + half) / (2 * half / RING_CHUNKS))))
    return f"{hall} {i}", hall


keep, sections = [], {}


def place(o):
    if gameplay(o): keep.append(o)
    elif container(o):
        for k in o["Children"]: place(k)
    else:
        key, hall = section_of(o)
        sections.setdefault(key, (hall, []))[1].append(o)


for k in kids: place(k)


def bake(objs):
    """Wall and floor rectangles (cx, cy, axis x, axis y, half x, half y in Interior space) and the bounds of everything."""
    walls, floors, lo, hi = [], [], [1e9, 1e9], [-1e9, -1e9]

    def walk(o, parent):
        pos, rot, scl = compose(parent, o)
        reach = 150
        for c in o["Components"]:
            if c["__type"] != "SpaceBox.InteriorBox": continue
            size = [a * b for a, b in zip(vec(c.get("Size", "100,16,120")), scl)]
            f = qrot(rot, [1, 0, 0])
            ln = math.hypot(f[0], f[1]) or 1
            rect = (pos[0], pos[1], f[0] / ln, f[1] / ln, size[0] / 2, size[1] / 2)
            (floors if c.get("Kind") == "Floor" else walls).append(rect)
            reach = max(reach, math.hypot(size[0], size[1]) / 2)
        for i in range(2):
            lo[i] = min(lo[i], pos[i] - reach); hi[i] = max(hi[i], pos[i] + reach)
        for k in o["Children"]: walk(k, (pos, rot, scl))

    for o in objs: walk(o, IDENT)

    def text(rects): return ";".join(f"{a:.1f},{b:.1f},{c:.5f},{d:.5f},{e:.1f},{f:.1f}" for a, b, c, d, e, f in rects)
    return text(walls), text(floors), lo, hi


def slug(key): return key.lower().replace(" ", "_")


anchors = []
for key, (hall, objs) in sorted(sections.items()):
    walls, floors, lo, hi = bake(objs)
    path = f"{SECTION_DIR}/{slug(key)}.prefab"
    anchors.append(go(f"Section {key}", [{
        "__type": "SpaceBox.StationSection", "__guid": g(f"section/{key}"), "__enabled": True,
        "Content": path, "Hall": hall, "BoundsMin": f"{lo[0]:.0f},{lo[1]:.0f}", "BoundsMax": f"{hi[0]:.0f},{hi[1]:.0f}",
        "BakedWalls": walls, "BakedFloors": floors}]))
    sections[key] = (hall, objs, path)

interior = go("Interior", [{"__type": "SpaceBox.ShipInterior", "__guid": g("interior/si"), "__enabled": True,
                            "SpawnPoint": {"_type": "gameobject", "go": g("Plaza Spawn")}, "FloorHeight": FLOOR,
                            "ShowGreybox": True},
                           {"__type": "SpaceBox.SectionStreamer", "__guid": g("interior/streamer"), "__enabled": True}],
              keep + anchors)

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
    # Now and then the CLI drops out before the call goes through (stdin write fails): connect again and retry.
    for attempt in range(5):
        proc = subprocess.Popen([CLI, "--connect"], cwd=ROOT, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                stderr=subprocess.PIPE, text=True, encoding="utf-8")
        reply = None
        try:
            for m in msgs:
                proc.stdin.write(json.dumps(m) + "\n"); proc.stdin.flush()
                if "id" not in m: continue
                for line in proc.stdout:
                    msg = json.loads(line) if line.strip().startswith("{") else {}
                    if msg.get("id") == m["id"]: reply = msg; break
            proc.stdin.close()
        except OSError:
            pass
        err = proc.stderr.read(); proc.wait()
        if reply is not None: break
        time.sleep(1 + attempt)
    failed = reply is None or "error" in reply or reply.get("result", {}).get("isError")
    if failed and not ok: sys.exit(json.dumps(reply) if reply else err or "no reply from the editor - is it open?")
    return not failed


def write(path, root):
    d = {"RootObject": root, "ResourceVersion": 2, "ShowInMenu": False, "MenuPath": None, "MenuIcon": None,
         "DontBreakAsTemplate": False, "__references": [], "__version": 2}
    if not cli("create_asset", {"type": "prefab", "path": path, "json": json.dumps(d)}, ok=True):
        cli("asset_write", {"path": path, "json": json.dumps(d)})


def count(o): return 1 + sum(count(k) for k in o["Children"])


print(f"kept in the station prefab: {sum(count(o) for o in keep)} objects; {len(sections)} sections:")
for key, (hall, objs, path) in sorted(sections.items()):
    print(f"  {key:12} {sum(count(o) for o in objs):5} objects -> {path}")
if "--dry" in sys.argv: sys.exit(0)

# Sections first: the station prefab refers to them.
for key, (hall, objs, path) in sorted(sections.items()):
    write(path, go(f"{key} Content", children=objs))
write(PATH, root)
print(PATH)
