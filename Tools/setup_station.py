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
import json, math, os, random, subprocess, sys, uuid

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
        half = math.degrees(DOOR / 2 / r)
        for b0, b1 in self._solid(a0, a1, [(d, half) for d in doors]):
            n = max(1, math.ceil((b1 - b0) / WALL_STEP))
            pts = [polar(b0 + (b1 - b0) * i / n, r, 0) for i in range(n + 1)]
            for i in range(n): self._seg(*pts[i], *pts[i + 1])

    def radial(self, a, r0, r1, doors=()):
        """Wall at angle a from radius r0 to r1; doors = radii of doorway centres."""
        for b0, b1 in self._solid(r0, r1, [(d, DOOR / 2) for d in doors]):
            self._seg(*polar(a, b0, 0), *polar(a, b1, 0))


def housing(name, mid, rng):
    """The houses, road walls and alleys of one ring hall centred on angle `mid`."""
    w = Walls(f"{name} House")
    floors = []
    lo = mid - (45 - math.degrees(math.asin(W / R_IN))) + ENTRY     # blocks fit inside the inner arc's span
    hi = mid + (45 - math.degrees(math.asin(W / R_IN))) - ENTRY
    alley = math.degrees(ALLEY / ((ROAD_IN + ROAD_OUT) / 2))
    block = (hi - lo - 2 * alley) / 3
    house_no = 0
    prev_tint = None
    houses = []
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
        # A room: a tinted floor tile (a box on the chord: the curve's bulge over a room is a few units).
        cur["rooms"].append((a0, a1, r0, r1))
        x, y = polar((a0 + a1) / 2, rm, 0)
        floors.append(ibox(f"{name} Room {len(floors)}", "Floor", x, y, (a0 + a1) / 2, depth - T,
                           2 * rm * math.sin(math.radians(a1 - a0) / 2) - T, color=tint, z=FLOOR - 3))

    for row, (r0, r1, road) in enumerate(((R_IN, ROAD_IN, ROAD_IN), (ROAD_OUT, R_OUT, ROAD_OUT))):
        for b in range(3):
            b0 = lo + b * (block + alley)
            b1 = b0 + block
            # Cut the block into houses of random width.
            cuts, at = [b0], b0
            while True:
                step = math.degrees(rng.uniform(*HOUSE_W) / road)
                if b1 - (at + step) < math.degrees(HOUSE_W[0] / road): break
                at += step; cuts.append(at)
            cuts.append(b1)
            road_doors, end_doors = [], {}
            for i in range(len(cuts) - 1):
                a0, a1 = cuts[i], cuts[i + 1]
                house_no += 1
                tint = rng.choice([t for t in HOUSE_TINTS if t != prev_tint])    # neighbours never share a colour
                prev_tint = tint
                margin = math.degrees((DOOR / 2 + 60) / road)
                front = [rng.uniform(a0 + margin, a1 - margin)]
                if math.radians(a1 - a0) * road > 1250 and rng.random() < 0.3:   # a wide house may get a second front door
                    other = rng.uniform(a0 + margin, a1 - margin)
                    if abs(math.radians(other - front[0])) * road > 400: front.append(other)
                road_doors += front
                doors = [('a', f) for f in front]
                cur = {"rooms": [], "doors": [], "no": house_no, "row": row, "road": road, "box": (a0, a1, r0, r1),
                       "front": list(front), "side": []}
                # A house at a block's end may also open onto the alley (or the entry space by the dock).
                for edge, first in ((a0, i == 0), (a1, i == len(cuts) - 2)):
                    if first and rng.random() < 0.5:
                        d = rng.uniform(r0 + DOOR / 2 + 50, r1 - DOOR / 2 - 50)
                        end_doors[edge] = d; doors.append(('r', d))
                        cur["side"].append((edge, d))
                split(a0, a1, r0, r1, doors, rng.choice((1, 2, 2)), tint)
                houses.append(house_tag(name, cur))
                if 0 < i: w.radial(a0, r0, r1)       # party wall
            w.arc(road, b0, b1, road_doors)          # the block's road-side wall
            for edge in (b0, b1):                    # block ends
                w.radial(edge, r0, r1, [end_doors[edge]] if edge in end_doors else [])
    return w.out + floors + houses


def house_tag(hall, h):
    """A SpaceBox.StationHouse marker for one house: its room centres, and every doorway with the two rooms it joins
    (-1 = outside: the road or an alley). All station-local (= ship-local). Missions put gangs in these."""
    rooms = h["rooms"]

    def room_at(a, r):
        for i, (a0, a1, r0, r1) in enumerate(rooms):
            if a0 <= a <= a1 and r0 <= r <= r1: return i
        return -1

    def eps(r): return math.degrees(40 / r)     # 40 units either side of a wall, as an angle at radius r

    doors, links = [], []
    for kind, p, q in h["doors"]:
        if kind == "r":     # radial wall at angle p, doorway at radius q
            doors.append(polar(p, q, 0)); links += [room_at(p - eps(q), q), room_at(p + eps(q), q)]
        else:               # arc wall at radius q, doorway at angle p
            doors.append(polar(p, q, 0)); links += [room_at(p, q - 40), room_at(p, q + 40)]
    road = h["road"]
    inward = -40 if h["row"] == 0 else 40       # from the road-side wall into the house
    for f in h["front"]:
        doors.append(polar(f, road, 0)); links += [room_at(f, road + inward), -1]
    a0, a1, _, _ = h["box"]
    for edge, d in h["side"]:
        inside = edge + eps(d) if edge == a0 else edge - eps(d)
        doors.append(polar(edge, d, 0)); links += [room_at(inside, d), -1]

    def v(xy): return f"{xy[0]:.1f},{xy[1]:.1f},{FLOOR}"
    a0, a1, r0, r1 = h["box"]
    centre = polar((a0 + a1) / 2, (r0 + r1) / 2, 0)
    name = f"{hall} House {h['no']}"
    return go(name, [{"__type": "SpaceBox.StationHouse", "__guid": g(name + "/house"), "__enabled": True,
                      "Hall": hall, "Number": h["no"], "Center": v(centre),
                      "Rooms": [v(polar((r[0] + r[1]) / 2, (r[2] + r[3]) / 2, 0)) for r in rooms],
                      "Doors": [v(d) for d in doors], "DoorRooms": links}])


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
    kids += housing(name, mid, random.Random(name))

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


def lamp(name, x, y, yaw=0, head=0):
    """A pillar lamp post (sunk 39 below its origin) with a warm light at the top. head: the post's yaw within the
    lamp (its lamp head is off-centre, so this picks the way it leans)."""
    light = go(f"{name} Light", [{"__type": "Sandbox.PointLight", "__guid": g(name + "/l"), "__enabled": True,
                                  "LightColor": "1,0.8,0.55,1", "Radius": 520, "Attenuation": 1.2, "Shadows": False}],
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

interior = go("Interior", [{"__type": "SpaceBox.ShipInterior", "__guid": g("interior/si"), "__enabled": True,
                            "SpawnPoint": {"_type": "gameobject", "go": g("Plaza Spawn")}, "FloorHeight": FLOOR,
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
