"""
Creates/updates the pirate station prefab (prefabs/stations/pirate_station.prefab) through the editor: a static Ship
using the Station_04 model (a ring of 4 big modules round a hub on 4 spokes) at 1.1x real size across (~11,150) and
0.6x in height (squashed, so the hub tower stays under the flying camera). It was 2.2x / 1.2x with two pads per bay;
halved (K below) so each bay holds exactly one ship: a bay is 2,700 wide, the bomber (the biggest ship) 2,369.

Grey-box only (plan-sectors milestone 4):
    2 bays        in two opposite ring modules (15 and 195 degrees), open to space on the outside, 1 pad (fits the
                  biggest player ship, whose nose may overhang the open edge), a walkway on the hub side, an airlock;
                  a doorway each side
                  into the ring
    ring hall     one plain walkway all the way round the ring, between the bays: floor and its two curved walls
    no rooms, no dressing, no hub or spokes inside (yet)

The model is raised so the flight plane (z 0) runs through the ring band: ships fly into a bay at z 0 above its floor
(z -400). Every horizontal distance below is the 2.2x layout times K. The hull collider is the hub, plus ring segments with a gap at each bay, a wall behind each bay and one down each side.

Station-local axes: +X forward, +Y left; angles are yaw, counter-clockwise from +X. Bay frame: u out along the bay's
axis from the centre, v to its left.

Usage (editor open):  python Tools/setup_pirate_station.py [--dry]
"""
import json, math, os, random, subprocess, sys, uuid

import dress_kit as dk

ENGINE = os.environ.get("FACEPUNCH_ENGINE", r"C:\Program Files (x86)\Steam\steamapps\common\sbox")
CLI = os.path.join(ENGINE, "bin", "managed", "sbox-cli.exe")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PATH = "prefabs/stations/pirate_station.prefab"

MODEL = "models/props/sm_ship_station_04.vmdl"   # real size: 10,140 across, z -5,820..+30
K = 0.5                     # scale against the original 2.2x layout
S_XY, S_Z = 2.2 * K, 1.2 * K
VISUAL_Z = 2350             # ring band (scaled) z ~-3,125..-1,580, raised to ~-775..+770 round the flight plane
TINT = "0.78,0.62,0.56,1"   # rusty

FLOOR = -400                # walkable floor; ships hover above it at z 0
T = 24                      # wall thickness
H = 150                     # wall height
RAIL = 40                   # a bay's open edge: walkers can't cross it, ships fly over it

R_IN, R_OUT = 7000 * K, 10500 * K   # the ring hall's inner and outer walls (the ring band is ~6,900..10,700 x K)
BAND_IN, BAND_OUT = 6900 * K, 10700 * K
HUB_R = 2600 * K               # hub collider
STEP = 3.0                  # degrees per straight piece of a curved wall

BAYS = {15: "Bay 1", 195: "Bay 2"}   # in the modules at 15 and 195 degrees (the other two are at 105 and 285)
W = 2700 * K                # bay half-width (a module is ~5,400 x K across)
U1 = 10600 * K                 # the bay's open edge
U_BACK = math.sqrt(R_IN ** 2 - W ** 2)   # where the side walls meet the ring's inner wall (6,458)
DOOR_U = (7100 * K, 7500 * K)      # the doorway in each side wall, into the ring hall
PAD_BACK = R_IN + 250       # the walkway between the pad and the back wall (the ring's inner wall)
PAD_DEPTH, PAD_W = U1 - 50 - PAD_BACK, 2500
PAD_U = U1 - 50 - PAD_DEPTH / 2
PAD_TINT = "0.36,0.22,0.18,1"
RING_TINT = "0.14,0.13,0.13,1"
BAY_TINT = "0.20,0.19,0.18,1"
DOCK_ZONE_OUT = U1 + 1000       # the dock zone reaches past the ring's outer face, so the roof hides as you fly in
BAY_HALF = math.degrees(math.atan2(W, math.sqrt(R_OUT ** 2 - W ** 2)))   # the outer wall stops this far either side


def g(n): return str(uuid.uuid5(uuid.NAMESPACE_URL, "spacebox/pirate_station/" + n))


dk.NAMESPACE = "spacebox/pirate_station/dress/"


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
    kids.append(bbox(f"{bay} Pad", "Floor", theta, PAD_U, 0, PAD_DEPTH, PAD_W, color=PAD_TINT, z=FLOOR - 2))
    lx, ly = polar(theta, PAD_U, 0)
    kids.append(label(bay, f"BAY {n_}", lx, ly, theta + 90))

    zu = (R_IN + DOCK_ZONE_OUT) / 2
    zx, zy = polar(theta, zu, 0)

    def local(u, v):    # bay-frame (u, v) -> the zone's own frame
        return f"{u - zu:.1f},{v:.1f},{FLOOR}"

    kids.append(go(f"{bay} Zone", [
        {"__type": "SpaceBox.DockZone", "__guid": g(f"{bay}/zone"), "__enabled": True,
         "Size": f"{DOCK_ZONE_OUT - R_IN},{2 * W}", "Entry": {"_type": "gameobject", "go": g(f"{bay} Entry")},
         "Parking": {"_type": "gameobject", "go": g(f"{bay} Parking")}, "PadCount": 1},
    ], [
        go(f"{bay} Airlock", [{"__type": "SpaceBox.Airlock", "__guid": g(f"{bay}/airlock"), "__enabled": True,
                               "Prompt": "Spacewalk", "Range": 100, "OutsideGap": 90,
                               "OutsideMarker": {"_type": "gameobject", "go": g(f"{bay} Outer Door")}}],
           pos=local(R_IN + 130, -W + 300)),
        go(f"{bay} Outer Door", pos=local(U1 + 100, 0)),
        go(f"{bay} Entry", pos=local(R_IN + 130, 0)),
        go(f"{bay} Parking", pos=local(PAD_U, 0)),
    ], pos=f"{zx:.1f},{zy:.1f},0", rot=yaw_rot(theta)))

# ── The ring's rooms (grey-box). Angles below are phi: degrees counter-clockwise from Bay 1 (world angle 15 + phi), so
# Bay 2 is at phi 180. Left side (phi 0..180, the +Y half): a lobby off each bay, a hallway with rooms both sides, and
# a maze of rooms in the middle joining the two hallways. Right side (phi 180..360): a lobby off each bay, a cluster of
# closed rooms, and between them a big open area wrecked in an old battle (a few broken walls, no doorways).
DOOR = 140                  # doorway width (characters have radius 16)
WIDE = 420                  # a breach into the battle area
ROOM_MIN = 400              # smallest room side
WALL_STEP = 3.0             # degrees per straight piece of a curved wall
COR_IN, COR_OUT = 4200, 4520            # the hallways: rooms inside (R_IN..COR_IN) and outside (COR_OUT..R_OUT)
COR_MID = (COR_IN + COR_OUT) / 2
LOBBY = 12                  # each lobby runs this far round from its bay's axis
HALL = 38                   # each hallway's length
TINTS = {"hall": (0.25, 0.23, 0.21), "maze": (0.22, 0.21, 0.25), "rooms": (0.26, 0.21, 0.18),
         "battle": (0.15, 0.13, 0.11), "scorch": (0.06, 0.05, 0.05), "lobby": (0.20, 0.19, 0.18)}
rng = random.Random(1979)


def A(phi): return 15 + phi


DOORS = []      # every doorway made by Walls: (station-local x, y, half-width), for the dressing to keep clear


class Walls:
    """Wall pieces for one zone, named '<prefix> W<n>'. Doors are (centre, half-width in units)."""
    def __init__(self, prefix): self.prefix, self.n, self.segs = prefix, 0, []

    def _seg(self, x0, y0, x1, y1):
        self.n += 1
        self.segs.append((x0, y0, x1, y1))
        kids.append(seg(f"{self.prefix} W{self.n}", x0, y0, x1, y1))

    @staticmethod
    def _solid(lo, hi, gaps):
        cuts = sorted((c - h, c + h) for c, h in gaps)
        parts, at = [], lo
        for a, b in cuts:
            if a > at: parts.append((at, min(a, hi)))
            at = max(at, b)
        if at < hi: parts.append((at, hi))
        return [(a, b) for a, b in parts if b - a > 1e-6]

    def arc(self, r, p0, p1, doors=()):
        """Wall at radius r from phi p0 to p1; doors = (phi, half-width in units)."""
        DOORS.extend((*polar(A(d), r, 0), h) for d, h in doors)
        for b0, b1 in self._solid(p0, p1, [(d, math.degrees(h / r)) for d, h in doors]):
            n = max(1, math.ceil((b1 - b0) / WALL_STEP))
            pts = [polar(A(b0 + (b1 - b0) * i / n), r, 0) for i in range(n + 1)]
            for i in range(n): self._seg(*pts[i], *pts[i + 1])

    def radial(self, p, r0, r1, doors=()):
        """Wall at phi p from radius r0 to r1; doors = (radius, half-width)."""
        DOORS.extend((*polar(A(p), d, 0), h) for d, h in doors)
        for b0, b1 in self._solid(r0, r1, doors):
            self._seg(*polar(A(p), b0, 0), *polar(A(p), b1, 0))


n_rooms = [0]


def room(zone, p0, p1, r0, r1, tint=None):
    """A room's floor tile, on the chord at its middle radius (tinted a little differently from its neighbours)."""
    n_rooms[0] += 1
    i = n_rooms[0]
    base = TINTS[tint or zone]
    j = rng.uniform(-0.025, 0.025)
    color = ",".join(f"{max(0, c + j):.3f}" for c in base) + ",1"
    rm = (r0 + r1) / 2
    n = max(1, math.ceil((p1 - p0) / 6))       # big rooms in strips, so the chords stay inside the ring
    for k in range(n):
        a, b = p0 + (p1 - p0) * k / n, p0 + (p1 - p0) * (k + 1) / n
        x, y = polar(A((a + b) / 2), rm, 0)
        width = 2 * (r1 if n > 1 else rm) * math.sin(math.radians(b - a) / 2) + (6 if n > 1 else 0)
        kids.append(ibox(f"Room {i} ({zone})" + (f" {k + 1}" if n > 1 else ""), "Floor", x, y, A((a + b) / 2),
                         r1 - r0, width, color=color, z=FLOOR - 3 + (i % 3) * 0.2))


def door_in(lo, hi, half=DOOR / 2, margin=60):
    return rng.uniform(lo + half + margin, hi - half - margin)


def bay_wall_phi(r, side):
    """phi where a bay's side wall (side +1 = towards larger phi) crosses radius r, for Bay 1 at phi 0."""
    return side * math.degrees(math.asin((W + T) / r))


HOUSE_ROOM_MIN = 280        # a house's smallest room side (about a small slum house on the trade station)
HOUSE_TINTS = ["0.34,0.26,0.20,1", "0.22,0.28,0.25,1", "0.30,0.23,0.28,1", "0.23,0.26,0.32,1", "0.33,0.31,0.21,1",
               "0.28,0.28,0.28,1"]
hrng = random.Random(2412)  # the houses' rooms and all the dressing: their own stream, so the layout round the ring stays
houses = []                 # (hall name, house) for the dressing, in the shape dress_kit wants (world angles)
house_no = [0]


def house_split(w, h, a0, a1, r0, r1, rdoors, adoors, lv, rnd=None, m=HOUSE_ROOM_MIN):
    """Split a house (phi a0..a1, radius r0..r1) into rooms with a doorway in every new wall, keeping new walls clear
    of the doorways already in its sides: rdoors (radius, half) in radial walls, adoors (phi, half) in arc walls."""
    rm = (r0 + r1) / 2
    width, depth = math.radians(a1 - a0) * rm, r1 - r0
    clear = 50                  # a new wall's end stays this far past the edge of a doorway in the wall it meets
    rnd = rnd or hrng
    for attempt in range(40 if lv > 0 else 0):
        radial_first = (width >= depth) != (attempt >= 24)     # the long way first, then across
        mid = attempt % 24 < 12                                 # near the middle first, then anywhere that fits
        if radial_first and width >= 2 * m:
            lo, hi = a0 + math.degrees(m / rm), a1 - math.degrees(m / rm)
            at = rnd.uniform(max(lo, a0 + (a1 - a0) * 0.3), min(hi, a0 + (a1 - a0) * 0.7)) if mid else rnd.uniform(lo, hi)
            if any(abs(math.radians(at - p)) * rm < clear + hh for p, hh in adoors): continue
            d = rnd.uniform(r0 + DOOR / 2 + 60, r1 - DOOR / 2 - 60)
            w.radial(at, r0, r1, [(d, DOOR / 2)])
            h["doors"].append(("r", A(at), d))
            house_split(w, h, a0, at, r0, r1, rdoors + [(d, DOOR / 2)], [x for x in adoors if x[0] < at], lv - 1, rnd, m)
            house_split(w, h, at, a1, r0, r1, rdoors + [(d, DOOR / 2)], [x for x in adoors if x[0] > at], lv - 1, rnd, m)
            return
        if not radial_first and depth >= 2 * m:
            at = (rnd.uniform(max(r0 + m, r0 + depth * 0.3), min(r1 - m, r0 + depth * 0.7)) if mid
                  else rnd.uniform(r0 + m, r1 - m))
            if any(abs(at - p) < clear + hh for p, hh in rdoors): continue
            half = math.degrees((DOOR / 2 + 60) / at)
            d = rnd.uniform(a0 + half, a1 - half)
            w.arc(at, a0, a1, [(d, DOOR / 2)])
            h["doors"].append(("a", A(d), at))
            house_split(w, h, a0, a1, r0, at, [x for x in rdoors if x[0] < at], adoors + [(d, DOOR / 2)], lv - 1, rnd, m)
            house_split(w, h, a0, a1, at, r1, [x for x in rdoors if x[0] > at], adoors + [(d, DOOR / 2)], lv - 1, rnd, m)
            return
    h["rooms"].append((A(a0), A(a1), r0, r1))


def hallway(name, p0, p1):
    """Houses both sides of a hallway from phi p0 to p1 (the hallway itself is open ring floor), each with one front
    door onto the hallway and two to five rooms inside. Returns the front doors' phi per row (0 inner, 1 outer)."""
    w = Walls(name)
    span = (p0, p1) if p0 < p1 else (p1, p0)
    fronts = {}
    for row, (r0, r1, wall_r) in enumerate(((R_IN, COR_IN, COR_IN), (COR_OUT, R_OUT, COR_OUT))):
        rm = (r0 + r1) / 2
        cuts, at = [span[0]], span[0]
        while True:
            step = math.degrees(rng.uniform(560, 900) / rm)
            if at + step > span[1] - math.degrees(400 / rm): break
            at += step
            cuts.append(at)
        cuts.append(span[1])
        for a, b in zip(cuts, cuts[1:]):    # (the first grey-box's draws, so the layout further round is unchanged)
            half = math.degrees((DOOR / 2 + 60) / wall_r)
            rng.uniform(a + half, b - half); rng.uniform(-0.025, 0.025); n_rooms[0] += 1
        for c in cuts[1:-1]:      # party walls: every house is closed off from its neighbours
            if rng.random() < 0.35: door_in(r0, r1)
            w.radial(c, r0, r1)
        doors = []
        for k, (a, b) in enumerate(zip(cuts, cuts[1:])):
            house_no[0] += 1
            h = {"rooms": [], "doors": [], "no": house_no[0], "row": row, "road": wall_r, "box": (A(a), A(b), r0, r1),
                 "front": [], "side": [], "warehouse": False, "fixed": {}, "wide": []}
            house_split(w, h, a, b, r0, r1, [], [], 3)
            # The front door goes in after the rooms, in one of the rooms on the hallway, clear of its walls.
            on_road = [q for q in h["rooms"] if wall_r in (q[2], q[3])]
            wa0, wa1, _, _ = max(on_road, key=lambda q: q[1] - q[0] + hrng.uniform(0, 3))
            half = math.degrees((DOOR / 2 + 50) / wall_r)
            d = hrng.uniform(wa0 + half, wa1 - half) - 15
            doors.append((d, DOOR / 2))
            h["front"].append(A(d))
            tint = HOUSE_TINTS[house_no[0] % len(HOUSE_TINTS)]
            for i, (wa0, wa1, q0, q1) in enumerate(h["rooms"]):
                qm = (q0 + q1) / 2
                x, y = polar((wa0 + wa1) / 2, qm, 0)
                kids.append(ibox(f"{name} H{h['no']} Room {i}", "Floor", x, y, (wa0 + wa1) / 2, q1 - q0 - T,
                                 2 * qm * math.sin(math.radians(wa1 - wa0) / 2) - T, color=tint, z=FLOOR - 3))
            houses.append((name, h))
        w.arc(wall_r, span[0], span[1], doors)
        fronts[row] = [d for d, _ in doors]
    return span, fronts


def hallway_dressing(name, span, fronts):
    """Along both hallway walls: plants, planters, bins, junk and lamp posts, kept off the front doors and the ends;
    litter on the floor."""
    out = []
    for row, (wall_r, sgn) in enumerate(((COR_IN, 1), (COR_OUT, -1))):
        length = math.radians(span[1] - span[0]) * wall_r
        doors = [math.radians(f - span[0]) * wall_r for f in fronts[row]]
        s, last_lamp, k = hrng.uniform(60, 200), -1e9, 0
        while s < length - 60:
            pick = hrng.choices(["plant", "planter", "bins", "junk", "lamp", None], [3, 2, 3, 2, 2, 1])[0]
            if pick == "lamp" and s - last_lamp < 650: pick = "plant"
            gp = None if pick in (None, "lamp") else {"plant": dk.plant, "planter": dk.planter_box, "bins": dk.bins,
                                                     "junk": dk.junk}[pick](hrng)
            half = 25 if pick in (None, "lamp") else gp.fy / 2
            blocked = [d for d in doors if abs(s - d) <= DOOR / 2 + 50 + half]
            if blocked:         # slide on past the doorway
                s = max(blocked) + DOOR / 2 + 51 + half
                continue
            if pick and s - half > 40 and s + half < length - 40:
                k += 1
                deep = 50 if pick == "lamp" else gp.fx
                r = wall_r + sgn * (T / 2 + deep / 2 + 1)
                phi = span[0] + math.degrees(s / wall_r)
                x, y = polar(A(phi), r, 0)
                yaw = A(phi) if sgn > 0 else A(phi) + 180
                n = f"{name} Street {row}-{k}"
                if pick == "lamp":
                    color = hrng.choice(dk.NEON) if hrng.random() < 0.35 else "1,0.8,0.55,1"
                    out.append(dk.lamp(n, x, y, yaw, head=hrng.choice((0, 180)), color=color, radius=420))
                    last_lamp = s
                else:
                    out.append(gp.build(n, x, y, yaw))
            s += 2 * half + hrng.uniform(30, 160)
    for i in range(hrng.randint(6, 10)):       # food packets and trays dropped in the hallway
        phi = hrng.uniform(span[0] + 1, span[1] - 1)
        r = hrng.uniform(COR_IN + 60, COR_OUT - 60)
        x, y = polar(A(phi), r, 0)
        gp = dk.Grp(14, 14, block=False).add(hrng.choice(("foodpacket_01", "foodpacket_02", "foodpacket_03",
                                                           "foodpacket_04", "foodtray_01")), yaw=hrng.uniform(0, 360))
        out.append(gp.build(f"{name} Litter {i}", x, y, 0))
    return out


def maze(name, p0, p1, bands, enter_r, exit_r):
    """Bands of rooms whose dividing walls don't line up from band to band, joined by a random spanning tree (plus a
    few loops and a few walls knocked right through): enter at phi p0 and leave at p1, in the bands holding enter_r and
    exit_r. Rooms in neighbouring bands touch wherever their spans overlap; a door goes in an overlap long enough."""
    w = Walls(name)
    rs = [R_IN + (R_OUT - R_IN) * i / bands for i in range(bands + 1)]
    cells = []      # (band, phi0, phi1)
    for b in range(bands):
        rm = (rs[b] + rs[b + 1]) / 2
        cuts, at = [p0], p0
        while True:
            at += math.degrees(rng.uniform(520, 1050) / rm)
            if at > p1 - math.degrees(450 / rm): break
            cuts.append(at)
        cuts.append(p1)
        cells += [(b, a, c) for a, c in zip(cuts, cuts[1:])]
    edges = {}      # frozenset of cell ids -> ('r', phi, band) or ('a', r, phi0, phi1)
    for i, (b, a0, a1) in enumerate(cells):
        for j, (b2, c0, c1) in enumerate(cells):
            if j <= i: continue
            if b2 == b and abs(a1 - c0) < 1e-9: edges[frozenset((i, j))] = ("r", a1, b)
            elif b2 == b + 1 and min(a1, c1) - max(a0, c0) > 1e-6:
                edges[frozenset((i, j))] = ("a", rs[b2], max(a0, c0), min(a1, c1))

    def doorable(e):
        k = edges[e]
        return k[0] == "r" or math.radians(k[3] - k[2]) * k[1] >= DOOR + 160
    band_of = lambda r: max(i for i in range(bands) if rs[i] <= r)
    start = next(i for i, c in enumerate(cells) if c[0] == band_of(enter_r) and abs(c[1] - p0) < 1e-9)
    nbrs = lambda i: [j for e in edges if i in e and doorable(e) for j in e if j != i]
    seen, stack, links = {start}, [start], set()
    while stack:
        nxt = [j for j in nbrs(stack[-1]) if j not in seen]
        if not nxt: stack.pop(); continue
        j = rng.choice(nxt)
        links.add(frozenset((stack[-1], j))); seen.add(j); stack.append(j)
    assert len(seen) == len(cells), "maze: a room can't be reached"
    closed = sorted((e for e in edges if e not in links and doorable(e)), key=sorted)
    rng.shuffle(closed)
    links |= set(closed[:3])                                        # a few loops
    opened = set(rng.sample(sorted((e for e in links if edges[e][0] == "r"), key=sorted), 3))   # knocked through
    for e, k in edges.items():
        if e in opened:         # knocked right through: a doorway as wide as the wall, for the dressing to keep clear
            _, p, b = k
            DOORS.append((*polar(A(p), (rs[b] + rs[b + 1]) / 2, 0), (rs[b + 1] - rs[b]) / 2))
            continue
        door = e in links
        if k[0] == "r":
            _, p, b = k
            w.radial(p, rs[b], rs[b + 1], [(door_in(rs[b], rs[b + 1]), DOOR / 2)] if door else [])
        else:
            _, r, a0, a1 = k
            half = math.degrees((DOOR / 2 + 70) / r)
            w.arc(r, a0, a1, [(rng.uniform(a0 + half, a1 - half), DOOR / 2)] if door else [])
    for b, a0, a1 in cells:
        room("maze", a0, a1, rs[b], rs[b + 1])
    return [(a0, a1, rs[b], rs[b + 1]) for b, a0, a1 in cells]


def cluster(name, p0, p1, doors0, doors1, levels=5, leaves=None):
    """Closed rooms from phi p0 to p1, split at random with a door in every new wall (so all of them connect).
    doors0 / doors1: (radius, half) doorways in the end walls, which new walls keep clear of."""
    w = Walls(name)
    clear = DOOR / 2 + 70

    def split(a0, a1, r0, r1, rdoors, adoors, lv):
        rm = (r0 + r1) / 2
        width = math.radians(a1 - a0) * rm
        depth = r1 - r0
        for attempt in range(16 if lv > 0 and not (lv <= 1 and rng.random() < 0.3) else 0):
            radial_first = (width >= depth) != (attempt >= 10)    # the long way first, ten tries, then across
            if radial_first and width >= 2 * ROOM_MIN:
                lo, hi = a0 + math.degrees(ROOM_MIN / rm), a1 - math.degrees(ROOM_MIN / rm)
                at = rng.uniform(max(lo, a0 + (a1 - a0) * 0.3), min(hi, a0 + (a1 - a0) * 0.7))
                if any(abs(math.radians(at - p)) * rm < clear + h for p, h in adoors): continue
                d = door_in(r0, r1)
                w.radial(at, r0, r1, [(d, DOOR / 2)])
                split(a0, at, r0, r1, rdoors + [(d, DOOR / 2)], [x for x in adoors if x[0] < at], lv - 1)
                split(at, a1, r0, r1, rdoors + [(d, DOOR / 2)], [x for x in adoors if x[0] > at], lv - 1)
                return
            if not radial_first and depth >= 2 * ROOM_MIN:
                at = rng.uniform(max(r0 + ROOM_MIN, r0 + depth * 0.3), min(r1 - ROOM_MIN, r0 + depth * 0.7))
                if any(abs(at - p) < clear + h for p, h in rdoors): continue
                half = math.degrees((DOOR / 2 + 60) / at)
                d = rng.uniform(a0 + half, a1 - half)
                w.arc(at, a0, a1, [(d, DOOR / 2)])
                split(a0, a1, r0, at, [x for x in rdoors if x[0] < at], adoors + [(d, DOOR / 2)], lv - 1)
                split(a0, a1, at, r1, [x for x in rdoors if x[0] > at], adoors + [(d, DOOR / 2)], lv - 1)
                return
        room("rooms", a0, a1, r0, r1)
        if leaves is not None: leaves.append((a0, a1, r0, r1))

    split(p0, p1, R_IN, R_OUT, list(doors0) + list(doors1), [], levels)


# Lobbies: from the bay's side wall to a wall with a doorway on into the hallway or rooms.
ends = Walls("Lobby")
for bay_phi in (0, 180):
    for side in (1, -1):
        p = bay_phi + side * (math.degrees(math.asin((W + T) / R_IN)) + LOBBY - 9)
        ends.radial(p, R_IN, R_OUT, [(COR_MID, DOOR / 2)])
        a, b = sorted((bay_phi + side * bay_wall_phi(R_OUT, 1), p))
        room("lobby", a, b, R_IN, R_OUT)

L0 = math.degrees(math.asin((W + T) / R_IN)) + LOBBY - 9    # the lobby walls' phi off a bay's axis (~26.2)

# Left side.
halls = [("Hall 1", *hallway("Hall 1", L0, L0 + HALL)), ("Hall 2", *hallway("Hall 2", 180 - L0 - HALL, 180 - L0))]
ends.radial(L0 + HALL, R_IN, R_OUT, [(COR_MID, DOOR / 2)])
ends.radial(180 - L0 - HALL, R_IN, R_OUT, [(COR_MID, DOOR / 2)])
lab_cells = maze("Maze", L0 + HALL, 180 - L0 - HALL, 3, COR_MID, COR_MID)

# Right side: rooms, the battle area, rooms.
B0, B1 = 245, 295
work_rooms = {"Rooms 2": [], "Rooms 1": []}
cluster("Rooms 2", 180 + L0, B0, [(COR_MID, DOOR / 2)], [(3850, WIDE / 2), (4950, DOOR / 2)], leaves=work_rooms["Rooms 2"])
cluster("Rooms 1", B1, 360 - L0, [(3800, DOOR / 2), (4700, WIDE / 2)], [(COR_MID, DOOR / 2)], leaves=work_rooms["Rooms 1"])
ends.radial(B0, R_IN, R_OUT, [(3850, WIDE / 2), (4950, DOOR / 2)])
ends.radial(B1, R_IN, R_OUT, [(3800, DOOR / 2), (4700, WIDE / 2)])

room("battle", B0, B1, R_IN, R_OUT)
# Stubs of what were rooms: (radial, phi, r0, r1) or (arc, r, phi0, phi1), and which ends are broken off (the others
# meet the hull or another stub). Built (ragged, like the rest of the ruins) with the ruined area's dressing below.
BW_LINES = [("radial", 252, 4650, R_OUT, (1, 0)), ("arc", 4000, 257, 265.5, (1, 1)), ("radial", 262, 4520, 4800, (1, 1)),
            ("radial", 271, 4450, 4980, (0, 1)), ("arc", 4450, 271, 278, (0, 1)),       # an L, half a room
            ("arc", 4980, 274.5, 276.5, (1, 1)), ("radial", 284, R_IN, 3950, (0, 0)), ("arc", 4850, 285.5, 290, (1, 1)),
            ("arc", 3950, 281, 284, (1, 0))]


class Ghost(Walls):     # only works out where the stubs' pieces lie (for keeping the rest of the ruins off them)
    def _seg(self, x0, y0, x1, y1): self.segs.append((x0, y0, x1, y1))


bw = Ghost("Battle")
for kind, c, lo, hi, _ in BW_LINES: getattr(bw, kind)(c, lo, hi)
for i, (p, r, s) in enumerate(((258, 4500, 420), (268, 3800, 520), (279, 4700, 360), (288, 4250, 300))):   # scorch
    x, y = polar(A(p), r, 0)
    kids.append(ibox(f"Scorch {i + 1}", "Floor", x, y, A(p) + rng.uniform(0, 90), s, s * rng.uniform(0.6, 1.0),
                     color=",".join(f"{c:.3f}" for c in TINTS["scorch"]) + ",1", z=FLOOR - 2))


# ── Workshops (the right side's room clusters): long rooms cut across, now and then a small room walled off in a corner
# of a big one, then each room gets a role: storage hall (crate groups in rows with aisles between), workshop, or for
# the small ones an office or a store cupboard. Own random stream (wrng), so the housing above stays as it is.
wrng = random.Random(5150)
PALLET = "0.36,0.28,0.18,1"


def to_polar(x, y):
    """(phi, r) of a station-local point."""
    return (math.degrees(math.atan2(y, x)) - 15) % 360, math.hypot(x, y)


def doors_of(a0, a1, r0, r1, pad=40):
    """The doorways in a polar box's walls: (rdoors, adoors, points) - rdoors (radius, half) in its radial sides,
    adoors (phi, half) in its arc sides, points (x, y) of all of them (wide ones as three points across)."""
    rd, ad, pts = [], [], []
    for x, y, h in DOORS:
        p, r = to_polar(x, y)
        e = math.degrees(pad / r)
        if not (a0 - e <= p <= a1 + e and r0 - pad <= r <= r1 + pad): continue
        if abs(r - r0) < 5 or abs(r - r1) < 5:
            ad.append((p, h))
            more = [polar(A(p + s * math.degrees(h * 0.7 / r)), r, 0) for s in (-1, 1)] if h > 100 else []
        else:
            rd.append((r, h))
            more = [polar(A(p), r + s * h * 0.7, 0) for s in (-1, 1)] if h > 100 else []
        pts += [(x, y)] + more
    return rd, ad, pts


def long_stack(rnd, n):     # a pallet of big crates two wide and n long, some stacked two high
    gp = dk.Grp(116, 58 * n).box(0, 0, 116, 58 * n, 6, PALLET)
    for x in (-29, 29):
        for j in range(n):
            y = (j - (n - 1) / 2) * 58
            if rnd.random() < 0.88:
                gp.add("crate_01", x=x, y=y, z=6, yaw=rnd.choice((0, 90, 180, 270)), s=2.0)
                if rnd.random() < 0.4: gp.add("crate_01", x=x, y=y, z=54, yaw=rnd.choice((0, 90)), s=1.8)
    if rnd.random() < 0.35:
        gp.add(rnd.choice(("crate_ammo_01", "crate_health_01", "crate_shield_01")), y=(rnd.random() - 0.5) * 58 * (n - 1),
               z=54, yaw=rnd.uniform(0, 360), s=1.6)
    return gp


def place_at(fill, gp, x, y, yaw, name, margin):
    """Put a group at (x, y) in the room's frame if it fits (walls, other groups, clear of the doorways). Racks stand
    100 off the walls, so each is an island with a walkway all round: they can't cut a room in two."""
    ex, ey = (gp.fx / 2, gp.fy / 2) if yaw % 180 == 0 else (gp.fy / 2, gp.fx / 2)
    if not fill._ok(x, y, ex, ey, margin, False): return False
    fill.rects.append((x, y, ex, ey))
    (wx, wy), ang = fill.world(x, y)
    fill.out.append(gp.build(name, wx, wy, ang + yaw))
    return True


def storage_hall(fill, rnd, name):
    rows_hall(fill, rnd, name, long_stack, 116, 58)


def rows_hall(fill, rnd, name, make, depth, unit, label="Rack", walkway=100, aisles=(105, 140)):
    """Groups standing in rows with aisles between (crate racks, specimen jars, cryo beds...), the room in one or two
    blocks (each its own way round, like the user's sketch). make(rnd, n) builds a row n units long, depth deep."""
    hx, hy = fill.hx - walkway, fill.hy - walkway       # keep a walkway round the walls
    if min(hx, hy) < 60: return
    halves = [(-hy, hy)] if hy < 1.3 * hx or hy < 400 else [(-hy, -15), (15, hy)]
    k = 0
    for y0, y1 in halves:
        along_y = rnd.random() < 0.5 if len(halves) == 1 else (y1 - y0) < 2 * hx    # racks lie the region's long way
        span_l, span_a = ((y1 - y0), 2 * hx) if along_y else (2 * hx, (y1 - y0))      # along the racks / across them
        aisle = rnd.uniform(*aisles)
        n = max(2, min(6, int((span_l - 20) // unit)))
        rows = max(1, int((span_a + aisle) // (depth + aisle)))
        total = rows * depth + (rows - 1) * aisle
        for i in range(rows):
            c = -total / 2 + depth / 2 + i * (depth + aisle)
            m0 = n if rnd.random() < 0.7 else max(2, n - 1)
            k += 1
            done = False
            for m in range(m0, 1, -1):          # shorter, and slid to either end, until it's clear of the doorways' paths
                slack = (n - m) * unit / 2
                for off in sorted({0.0, slack, -slack}, key=abs):
                    yc = (y0 + y1) / 2 + (off if along_y else 0)
                    x, y = (c, yc) if along_y else (off, (y0 + y1) / 2 + c)
                    if place_at(fill, make(rnd, m), x, y, 0 if along_y else 90, f"{name} {label} {k}", 30):
                        done = True; break
                if done: break


def back_room(w, room, rnd):
    """Wall off a small room in one corner of a big room, against walls with no doorway in that stretch. Returns
    (main room, small room) or None."""
    a0, a1, r0, r1 = room
    rm = (r0 + r1) / 2
    width, depth = math.radians(a1 - a0) * rm, r1 - r0
    opts = []
    for side in ("in", "out", "lo", "hi"):
        for end in (0, 1):
            dd, ll = rnd.uniform(300, 380), rnd.uniform(380, 560)
            if side in ("in", "out"):       # against an arc wall: ll along it, dd deep
                if ll > width - 320 or dd > depth - 320: continue
                q0, q1 = (r0, r0 + dd) if side == "in" else (r1 - dd, r1)
                da = math.degrees(ll / rm)
                b0, b1 = (a0, a0 + da) if end == 0 else (a1 - da, a1)
            else:                           # against a radial wall: ll along it (radially), dd across
                if ll > depth - 320 or dd > width - 320: continue
                q0, q1 = (r0, r0 + ll) if end == 0 else (r1 - ll, r1)
                da = math.degrees(dd / rm)
                b0, b1 = (a0, a0 + da) if side == "lo" else (a1 - da, a1)
            if doors_of(b0, b1, q0, q1, pad=110)[2]: continue     # a doorway along that stretch
            opts.append((side, end, b0, b1, q0, q1))
    if not opts: return None
    side, end, b0, b1, q0, q1 = rnd.choice(opts)
    # Two new walls: the one facing into the big room (with the doorway) and the short end wall back to the outer wall.
    if side in ("in", "out"):
        face_r = q1 if side == "in" else q0
        half = math.degrees((DOOR / 2 + 60) / face_r)
        w.arc(face_r, b0, b1, [(rnd.uniform(b0 + half, b1 - half), DOOR / 2)])
        w.radial(b1 if end == 0 else b0, q0, q1)
    else:
        face_p = b1 if side == "lo" else b0
        w.radial(face_p, q0, q1, [(rnd.uniform(q0 + DOOR / 2 + 60, q1 - DOOR / 2 - 60), DOOR / 2)])
        w.arc(q1 if end == 0 else q0, b0, b1)
    return room, (b0, b1, q0, q1)


def dress_room(name, room, role, rnd, holes=()):
    """Furnish one workshop-quarter room (phi box) for its role; holes = phi boxes inside it to keep out of."""
    a0, a1, r0, r1 = room
    pts = doors_of(*room)[2]
    fill = dk.RoomFill((A(a0), A(a1), r0, r1), pts, rnd)
    for h in holes:
        c = [fill.local(polar(A(p), r, 0)) for p in (h[0], h[1]) for r in (h[2], h[3])]
        xs, ys = [q[0] for q in c], [q[1] for q in c]
        fill.rects.append(((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, (max(xs) - min(xs)) / 2 + 14,
                           (max(ys) - min(ys)) / 2 + 14))
    k = 0
    if role == "storage":
        storage_hall(fill, rnd, name)
        kit = [(dk.long_crates, "wall"), (dk.oxygen, "corner"), (dk.cart, "wall"), (dk.tank, "wall"), (dk.battery, "wall")]
        extras = (0.0, [])
    elif role == "workshop":
        kit = dk.ROOM_KIT["workshop"]
        extras = dk.ROOM_FILL["workshop"]
    elif role == "office":
        kit, extras = dk.ROOM_KIT["office"], dk.ROOM_FILL["office"]
    else:   # a store cupboard
        kit = [(dk.long_crates, "wall"), (dk.oxygen, "corner"), (dk.crate_stack, "middle"), (dk.tank, "wall")]
        extras = (0.2, [(dk.junk, "wall"), (dk.cart, "wall"), (dk.oxygen, "corner")])
    for build, where in kit:
        k += 1
        fill.place(build(rnd), where.rstrip("+"), f"{name} {build.__name__} {k}")
    target, more = extras
    fails = 0
    while more and fails < 6 and sum(4 * ex * ey for _, _, ex, ey in fill.rects) < target * 4 * fill.hx * fill.hy:
        build, where = rnd.choice(more)
        k += 1
        if not fill.place(build(rnd), where, f"{name} {build.__name__} {k}"): fails += 1
    (cx, cy), ang = fill.world(0, 0)
    out = list(fill.out)
    tile = {"workshop": "0.24,0.25,0.27,1", "office": "0.36,0.34,0.30,1"}.get(role)
    if tile:
        out.append(ibox(f"{name} Tiles", "Floor", cx, cy, ang, 2 * fill.hx, 2 * fill.hy, color=tile,
                        z=FLOOR - 2.5 + (0.2 if holes == () else 0)))
    out.append(go(f"{name} Light", [{"__type": "Sandbox.PointLight", "__guid": g(name + "/light"), "__enabled": True,
                                     "LightColor": "0.85,0.92,1,1", "Radius": round(1.4 * max(fill.hx, fill.hy, 200)),
                                     "Attenuation": 1.4, "Shadows": False}], pos=f"{cx:.1f},{cy:.1f},{FLOOR + 190}"))
    return out


work_zone = {}      # cluster -> (rooms, back rooms) as phi boxes, for the patrol zones


def workshops():
    out = []
    for zone, leaves in work_rooms.items():
        w = Walls(f"{zone} Split")
        rooms = []
        for leaf in leaves:     # cut the long rooms across (rooms at least 380 deep), off-centre now and then
            a0, a1, r0, r1 = leaf
            rm = (r0 + r1) / 2
            long_side = max(math.radians(a1 - a0) * rm, r1 - r0)
            if long_side < 1300:
                rooms.append(leaf); continue
            rd, ad, _ = doors_of(*leaf)
            h = {"rooms": [], "doors": []}
            house_split(w, h, a0, a1, r0, r1, rd, ad, 1, wrng, 420)
            rooms += [(p0 - 15, p1 - 15, q0, q1) for p0, p1, q0, q1 in h["rooms"]]
        work_zone[zone] = (rooms, [])
        for i, room in enumerate(rooms):
            a0, a1, r0, r1 = room
            rm = (r0 + r1) / 2
            width, depth = math.radians(a1 - a0) * rm, r1 - r0
            area = width * depth
            name = f"{zone} Room {i}"
            holes = ()
            if area > 380000 and min(width, depth) >= 640 and wrng.random() < 0.6:
                got = back_room(w, room, wrng)
                if got:
                    holes = (got[1],)
                    work_zone[zone][1].append(got[1])
                    out += dress_room(f"{name} Back", got[1], wrng.choice(("office", "store", "store")), wrng)
            if area > 330000 and min(width, depth) >= 520:
                role = "storage" if wrng.random() < 0.55 else "workshop"
            elif area > 200000:
                role = "workshop" if wrng.random() < 0.7 else "storage"
            else:
                role = wrng.choice(("store", "office", "workshop"))
            out += dress_room(name, room, role, wrng, holes)
    return out


work_dressing = workshops()

# ── The lab (the left side's maze): research labs with benches of glassware, specimen halls (rows of big glass jars),
# surgeries (an operating table under a scanner arch with a dead alien on it, a ring scanner), cryo wards (rows of cryo
# beds), control rooms of consoles, and small lab stores and offices. A big cell may get a small room walled off in a
# corner. Own random stream (lrng).
lrng = random.Random(8086)
dk.MB.update({      # lab models, measured in the editor: size x, size y, min x, min y, min z, back (see dress_kit.MB)
    "testtubes_01": (20, 20, -10, -10, 0, 0), "test_tube_01": (21, 20, -11, -10, 0, 0),
    "test_tube_02": (21, 20, -11, -10, 0, 0), "medical_isolator_01": (46, 32, -23, -15, 0, 180),
    "medical_machine_01": (185, 116, -93, -58, 0, 0), "medical_scanner_01": (24, 118, -12, -59, 0, 0),
    "medical_tube_01": (78, 103, -39, -51, 0, 180), "medical_cart_01": (67, 41, -33, -20, 0, 90),   # cart faced sideways with back 0 (user, 2026-12-08)
   
    "medical_cart_02": (22, 22, -11, -11, 0, 0), "bed_medical_01": (145, 33, -73, -17, 0, 0),
    "cryobed_01": (136, 68, -68, -34, 0, 0), "centertube_01": (149, 149, -74, -74, 0, 0),
    "centertube_02": (149, 149, -74, -74, 0, 0), "controlpanel_02": (101, 368, -1, -184, 0, 0),
    # 03 and 04 faced the wall with back 0 (user, 2026-12-08: turn them round)
    "controlpanel_03": (100, 209, 0, -209, 0, 180), "controlpanel_04": (84, 144, -51, -72, 0, 180),
    "screen_03": (9, 16, -5, -8, 0, 0), "deadzub_01": (68, 33, -39, -17, -1, 0),
    "oxygen_tank_small": (13, 13, -7, -7, 0, 0),
})
dk.FLAT |= {"screen_03"}
LAB_WHITE, LAB_TRIM = "0.74,0.78,0.80,1", "0.20,0.62,0.70,1"
JAR = 3.4                   # specimen jars: test_tube_02 at this scale is ~71 across and 88 tall


def lab_bench(rnd, double=False):
    """A white bench (one-sided against a wall, or a double island) with glassware, isolators and screens on top."""
    length = rnd.choice((130, 170, 210))
    depth = 100 if double else 52
    gp = dk.Grp(depth, length).box(0, 0, depth, length, 36, LAB_WHITE)
    for fx in ((-depth / 2 + 3, depth / 2 - 3) if double else (depth / 2 - 3,)):     # a coloured strip on the working edge
        gp.box(fx, 0, 6, length, 1, LAB_TRIM, z=36)
    for side in ((-25, 25) if double else (0,)):
        y = -length / 2 + 18
        while y < length / 2 - 18:
            pick = rnd.random()
            if pick < 0.3:   gp.add("testtubes_01", x=side, y=y + 6, z=38, yaw=rnd.choice((0, 90)), s=1.6, solid=False); y += 40
            elif pick < 0.5: gp.add("test_tube_01", x=side, y=y + 6, z=38, yaw=0, s=1.1, solid=False); y += 34
            elif pick < 0.7: gp.add("medical_isolator_01", x=side, y=y + 18, z=38, yaw=90 if not double else rnd.choice((90, 270)), s=0.9, solid=False); y += 50
            elif pick < 0.85: gp.add("screen_03", x=side, y=y + 14, z=38.5, yaw=0, s=(2.6, 2.6, 1)); y += 44
            else: y += 30
    return gp


def lab_island(rnd): return lab_bench(rnd, double=True)


def jar_row(rnd, n):
    """A row of big specimen jars on a dark plinth."""
    gp = dk.Grp(80, 78 * n).box(0, 0, 80, 78 * n, 8, dk.DARK)
    for j in range(n):
        gp.add(rnd.choice(("test_tube_01", "test_tube_02")), y=(j - (n - 1) / 2) * 78, z=8, yaw=rnd.choice((0, 90)), s=JAR)
    return gp


def jar_wall(rnd): return jar_row(rnd, rnd.choice((2, 3)))


def cryo_row(rnd, n):
    """Cryo beds side by side, heads to one end."""
    gp = dk.Grp(136, 74 * n)
    for j in range(n): gp.add("cryobed_01", y=(j - (n - 1) / 2) * 74, yaw=0)
    return gp


def stasis(rnd): return dk.single("medical_tube_01", 1.0)
def vat(rnd): return dk.single(rnd.choice(("centertube_01", "centertube_02")), 1.0)
def mri(rnd): return dk.single("medical_machine_01", 1.0)
def med_cart(rnd): return dk.single(rnd.choice(("medical_cart_01", "medical_cart_02", "medical_cart_01")), 1.2)


def console(rnd):
    m = rnd.choice(("controlpanel_03", "controlpanel_04", "controlpanel_04", "controlpanel_01"))
    return dk.single(m, 0.9)


def surgery_table(rnd):
    """An operating table along X with a scanner arch over it and, usually, a dead alien on it."""
    gp = dk.Grp(145, 118).add("bed_medical_01", yaw=0, s=(1, 1.5, 1)).add("medical_scanner_01", x=30, yaw=0)
    if rnd.random() < 0.75: gp.add("deadzub_01", x=-20, z=42, yaw=rnd.choice((0, 180)) + rnd.uniform(-8, 8), s=1.1, solid=False)
    return gp


def small_tanks(rnd):
    gp = dk.Grp(44, 44)
    for _ in range(rnd.randint(3, 5)):
        for _ in range(12):
            x, y = rnd.uniform(-14, 14), rnd.uniform(-14, 14)
            if gp.free(x, y, 8, 8): gp.add("oxygen_tank_small", x=x, y=y, s=1.2); break
    return gp


LAB_KIT = {     # (builder, where) most important first, then extras added until the floor is about this full
    "research": ([(lab_bench, "wall"), (lab_bench, "wall"), (console, "wall"), (lab_island, "middle"), (med_cart, "wall"),
                  (stasis, "corner")], (0.22, [(lab_bench, "wall"), (jar_wall, "wall"), (med_cart, "wall"),
                                              (small_tanks, "corner"), (dk.cabinet, "wall")])),
    "specimens": ([(stasis, "corner"), (stasis, "corner"), (console, "wall")],
                  (0.22, [(stasis, "wall"), (jar_wall, "wall"), (lab_bench, "wall")])),
    "surgery": ([(surgery_table, "middle"), (med_cart, "wall"), (mri, "middle"), (console, "wall"), (lab_bench, "wall"),
                 (stasis, "corner")], (0.18, [(med_cart, "wall"), (lab_bench, "wall"), (dk.cabinet, "wall"), (small_tanks, "corner")])),
    "cryo": ([(console, "wall"), (stasis, "corner")],
             (0.24, [(stasis, "wall"), (med_cart, "wall"), (console, "wall"), (lab_bench, "wall")])),
    "control": ([(console, "wall"), (console, "wall"), (console, "wall"), (vat, "middle"), (dk.desk, "wall")],
                (0.18, [(console, "wall"), (dk.cabinet, "wall"), (small_tanks, "corner")])),
    "labstore": ([(dk.cabinet, "wall"), (small_tanks, "corner"), (jar_wall, "wall"), (med_cart, "wall")],
                 (0.22, [(dk.cabinet, "wall"), (dk.long_crates, "wall"), (small_tanks, "corner"), (jar_wall, "wall")])),
    "office": (dk.ROOM_KIT["office"], dk.ROOM_FILL["office"]),
}
LAB_FLOOR = {"research": "0.62,0.66,0.68,1", "surgery": "0.52,0.66,0.64,1", "cryo": "0.42,0.52,0.62,1",
             "specimens": "0.36,0.44,0.42,1", "control": "0.22,0.24,0.28,1", "labstore": "0.46,0.48,0.50,1"}


def dress_lab(name, room, role, rnd, holes=()):
    a0, a1, r0, r1 = room
    fill = dk.RoomFill((A(a0), A(a1), r0, r1), doors_of(*room)[2], rnd)
    for h in holes:
        c = [fill.local(polar(A(p), r, 0)) for p in (h[0], h[1]) for r in (h[2], h[3])]
        xs, ys = [q[0] for q in c], [q[1] for q in c]
        fill.rects.append(((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, (max(xs) - min(xs)) / 2 + 14,
                           (max(ys) - min(ys)) / 2 + 14))
    if role == "specimens": rows_hall(fill, rnd, name, jar_row, 80, 78, "Jars", 85, (90, 120))
    if role == "cryo": rows_hall(fill, rnd, name, cryo_row, 136, 74, "Beds", 85, (90, 120))
    kit, (target, more) = LAB_KIT[role]
    k = 0
    for build, where in kit:
        k += 1
        fill.place(build(rnd), where, f"{name} {build.__name__} {k}")
    fails = 0
    while more and fails < 6 and sum(4 * ex * ey for _, _, ex, ey in fill.rects) < target * 4 * fill.hx * fill.hy:
        build, where = rnd.choice(more)
        k += 1
        if not fill.place(build(rnd), where, f"{name} {build.__name__} {k}"): fails += 1
    (cx, cy), ang = fill.world(0, 0)
    out = list(fill.out)
    if role in LAB_FLOOR:
        out.append(ibox(f"{name} Tiles", "Floor", cx, cy, ang, 2 * fill.hx, 2 * fill.hy, color=LAB_FLOOR[role],
                        z=FLOOR - 2.5 + (0 if holes else 0.2)))
    out.append(go(f"{name} Light", [{"__type": "Sandbox.PointLight", "__guid": g(name + "/light"), "__enabled": True,
                                     "LightColor": "0.75,0.95,1,1" if role != "control" else "0.45,0.85,1,1",
                                     "Radius": round(1.4 * max(fill.hx, fill.hy, 200)), "Attenuation": 1.4,
                                     "Shadows": False}], pos=f"{cx:.1f},{cy:.1f},{FLOOR + 190}"))
    return out


lab_backs = {}     # lab cell index -> the small back room walled off in it (phi box), for the patrol zones


def lab():
    out = []
    w = Walls("Maze Split")
    for i, room in enumerate(lab_cells):
        a0, a1, r0, r1 = room
        rm = (r0 + r1) / 2
        width, depth = math.radians(a1 - a0) * rm, r1 - r0
        area = width * depth
        name = f"Lab Room {i}"
        holes = ()
        if area > 420000 and width >= 800 and lrng.random() < 0.55:
            got = back_room(w, room, lrng)
            if got:
                holes = (got[1],)
                lab_backs[i] = got[1]
                out += dress_lab(f"{name} Back", got[1], lrng.choice(("labstore", "office", "labstore")), lrng)
        if area > 420000:
            role = lrng.choice(("specimens", "cryo", "surgery", "research", "research"))
        elif area > 260000:
            role = lrng.choice(("research", "research", "surgery", "control", "specimens"))
        else:
            role = lrng.choice(("labstore", "office", "control"))
        out += dress_lab(name, room, role, lrng, holes)
    return out


lab_dressing = lab()

# ── The ruined area (the right side's middle): a block of rooms either side of a street, blown apart in an old battle.
# What's left of the old walls stands in broken stretches with jagged tops, stepping down at the blown ends (now and
# then knocked down to waist height: cover to shoot over), rubble heaped by the breaks. The rooms are full of wreckage,
# fallen ceiling, knocked-over furniture and burn marks; the street has barricades, burnt-out dumpsters and carts, fire
# drums. No ceiling lights: only fires and a few red emergency lamps, so there are dark corners to get jumped from.
# Own random stream (rrng).
rrng = random.Random(6660)
RU_IN, RU_OUT = 4180, 4640          # the old street down the middle, between two rows of rooms
RUIN_WALL = ["0.21,0.19,0.18,1", "0.17,0.16,0.15,1", "0.25,0.22,0.20,1"]
ruin_kids, ruin_debris, ruin_gaps = [], [], []


def seg_dist(px, py, x0, y0, x1, y1):
    dx, dy = x1 - x0, y1 - y0
    t = max(0.0, min(1.0, ((px - x0) * dx + (py - y0) * dy) / (dx * dx + dy * dy or 1)))
    return math.hypot(px - (x0 + t * dx), py - (y0 + t * dy))


ENTRANCES = [(x, y) for x, y, h in DOORS if min(abs(to_polar(x, y)[0] - B0), abs(to_polar(x, y)[0] - B1)) < 0.5]


def ruin_clear(pt, s0, s1):
    """Can a stretch of old wall stand here: clear of the broken walls already there and of the ways in."""
    for k in range(9):
        x, y = pt(s0 + (s1 - s0) * k / 8)
        if any(seg_dist(x, y, *q) < 120 for q in bw.segs): return False
        if any(math.hypot(x - ex, y - ey) < 300 for ex, ey in ENTRANCES): return False
    return True


def ruin_line(name, pt, normal, L, keep):
    """An old wall along pt(s), s = 0..L units (normal(s) = its sideways direction), broken up into what still stands."""
    runs, s = [], (rrng.uniform(0, 220) if rrng.random() < 0.5 else 0.0)
    while s < L - 60:
        e = min(L, s + rrng.uniform(150, 480))
        if e - s >= 90 and rrng.random() < keep and ruin_clear(pt, s, e): runs.append((s, e))
        s = e + rrng.uniform(180, 420)
    edges = [0.0] + [v for r in runs for v in r] + [L]
    for a, b in zip(edges[0::2], edges[1::2]):      # where it was blown out: keep the way through clear of props
        if b - a > 120: ruin_gaps.append(pt((a + b) / 2))
    for j, (s0, s1) in enumerate(runs):
        ruin_run(f"{name} R{j + 1}", pt, normal, s0, s1, (s0 > 0, s1 < L), rrng.random() < 0.22)


def ruin_run(name, pt, normal, s0, s1, broken, low=False):
    """A stretch of old wall still standing, in chunks each its own height: a ragged top, stepping down at the broken
    ends (broken = which ends were blown off; the others meet another wall), rubble heaped by them."""
    h = rrng.uniform(60, 90) if low else H
    col = rrng.choice(RUIN_WALL)
    n = max(2, math.ceil((s1 - s0) / 70))
    for i in range(n):
        a, b = s0 + (s1 - s0) * i / n, s0 + (s1 - s0) * (i + 1) / n
        end, near_b = min(i, n - 1 - i), i > (n - 1) / 2
        k = (rrng.uniform(0.35, 0.8) if end == 0 and broken[near_b] else rrng.uniform(0.6, 1.0) if end == 1 and broken[near_b]
             else rrng.uniform(0.7, 0.92) if rrng.random() < 0.15 else 1.0)
        (x0, y0), (x1, y1) = pt(a), pt(b)
        ruin_kids.append(ibox(f"{name} {i + 1}", "Wall", (x0 + x1) / 2, (y0 + y1) / 2,
                              math.degrees(math.atan2(y1 - y0, x1 - x0)), math.hypot(x1 - x0, y1 - y0) + T, T,
                              round(max(40, h * k)), color=col))
    for s, sign, brk in ((s0, -1, broken[0]), (s1, 1, broken[1])):
        if not brk or rrng.random() > 0.65: continue
        gp = dk.rubble(rrng)
        (x, y), (nx, ny) = pt(s - sign * gp.fx * 0.3), normal(s)
        off = rrng.choice((-1, 1)) * (gp.fx / 2 + T / 2 + 4)
        ruin_debris.append((f"{name} Rubble {'ab'[sign > 0]}", gp, x + nx * off, y + ny * off, rrng.uniform(0, 360)))


def radial_line(p, r0):
    return (lambda s: polar(A(p), r0 + s, 0)), (lambda s: (-math.sin(math.radians(A(p))), math.cos(math.radians(A(p)))))


def arc_line(r, p0):
    def pt(s): return polar(A(p0 + math.degrees(s / r)), r, 0)
    def nrm(s):
        a = math.radians(A(p0 + math.degrees(s / r)))
        return math.cos(a), math.sin(a)
    return pt, nrm


def slab(rnd):          # a slab of fallen ceiling, pebbles and a broken pipe on it
    w, l, t = rnd.uniform(110, 160), rnd.uniform(160, 250), rnd.uniform(14, 22)
    gp = dk.Grp(w, l).box(0, 0, w - 12, l - 16, t, rnd.choice(RUIN_WALL), yaw=rnd.uniform(-3, 3))
    gp.add("rubble_pebbles_02", x=rnd.uniform(-15, 15), y=rnd.uniform(-l / 4, l / 4), z=t, s=1.2, yaw=rnd.uniform(0, 360), solid=False)
    if rnd.random() < 0.6:
        gp.add("detail_pipe_broken_01", x=rnd.uniform(-20, 20), y=rnd.uniform(-l / 4, l / 4), z=t + 6, yaw=rnd.uniform(0, 360), solid=False)
    return gp


RUIN_ROOM = [(dk.rubble, "middle"), (dk.rubble, "corner"), (dk.rubble, "wall"), (dk.wreckage, "middle"),
             (dk.spilled_crates, "middle"), (dk.junk, "wall"), (dk.tipped_fridge, "middle"), (dk.tipped_wardrobe, "wall"),
             (dk.tipped_chair, "middle"), (dk.tipped_stool, "middle"), (dk.mattress, "wall"), (slab, "middle"),
             (dk.burnt_cart, "wall"), (dk.barricade, "middle")]
RUIN_STREET = [(dk.barricade, "middle"), (dk.barricade, "middle"), (dk.burnt_dumpster, "wall"), (dk.burnt_cart, "wall"),
               (dk.fire_barrel, "wall"), (dk.rubble, "middle"), (dk.wreckage, "middle"), (dk.junk, "wall"), (slab, "middle")]


def ruins():
    for i, (kind, c, lo, hi, broken) in enumerate(BW_LINES):       # the stubs from the grey-box
        pt, nrm = radial_line(c, lo) if kind == "radial" else arc_line(c, lo)
        ruin_run(f"Battle W{i + 1}", pt, nrm, 0, hi - lo if kind == "radial" else math.radians(hi - lo) * c, broken)
    # The old block: rooms in a row each side of the street (their dividing walls at random spacing), the street walls.
    cells = []
    for tag, r0, r1 in (("In", R_IN, RU_IN), ("Out", RU_OUT, R_OUT)):
        ps = [B0]
        while ps[-1] + 5.5 < B1 - 4.5:
            ps.append(ps[-1] + rrng.uniform(5.5, 8.5))
        ps = [p for p in ps if p < B1 - 4.5] + [B1]
        cells += [(f"Ruin {tag} {i + 1}", a, b, r0, r1, RUIN_ROOM, 0.15) for i, (a, b) in enumerate(zip(ps, ps[1:]))]
        for i, p in enumerate(ps[1:-1]):
            pt, nrm = radial_line(p, r0)
            ruin_line(f"Ruin {tag} W{i + 1}", pt, nrm, r1 - r0, 0.85)
    for tag, r in (("In", RU_IN), ("Out", RU_OUT)):
        pt, nrm = arc_line(r, B0)
        ruin_line(f"Ruin Street {tag}", pt, nrm, math.radians(B1 - B0) * r, 0.8)
    n = 5
    cells += [(f"Ruin Street {i + 1}", B0 + (B1 - B0) * i / n, B0 + (B1 - B0) * (i + 1) / n, RU_IN, RU_OUT, RUIN_STREET, 0.08)
              for i in range(n)]

    out = []
    for name, a0, a1, r0, r1, kit, target in cells:
        def near(x, y, pad):
            p, r = to_polar(x, y)
            return a0 - math.degrees(pad / r) <= p <= a1 + math.degrees(pad / r) and r0 - pad <= r <= r1 + pad
        fill = dk.RoomFill((A(a0), A(a1), r0, r1), doors_of(a0, a1, r0, r1)[2] + [q for q in ruin_gaps if near(*q, 40)], rrng)
        for x0, y0, x1, y1 in bw.segs:      # the broken walls already there, and the rubble by the breaks
            (u0, v0), (u1, v1) = fill.local((x0, y0)), fill.local((x1, y1))
            fill.rects.append(((u0 + u1) / 2, (v0 + v1) / 2, abs(u1 - u0) / 2 + 30, abs(v1 - v0) / 2 + 30))
        for _, gp, x, y, _ in ruin_debris:
            if near(x, y, 80):
                u, v = fill.local((x, y))
                fill.rects.append((u, v, gp.fx / 2, gp.fy / 2))
        k = 0
        for _ in range(rrng.randint(4, 7)):
            build, where = rrng.choice(kit)
            k += 1
            fill.place(build(rrng), where, f"{name} {build.__name__} {k}")
        fails = 0
        while fails < 6 and sum(4 * ex * ey for _, _, ex, ey in fill.rects) < target * 4 * fill.hx * fill.hy:
            build, where = rrng.choice(kit)
            k += 1
            if not fill.place(build(rrng), where, f"{name} {build.__name__} {k}"): fails += 1
        if rrng.random() < 0.3:
            fill.place(dk.fire_heap(rrng), "middle", f"{name} Fire")
        area = 4 * fill.hx * fill.hy / 10000
        out += dk.litter(name, fill, rrng, round(0.55 * area), dk.LITTER + ["rubble_pebbles_01", "rubble_pebbles_02"] * 3)
        for j in range(rrng.choice((0, 1, 1, 2))):
            (sx, sy), _ = fill.world(rrng.uniform(-fill.hx / 2, fill.hx / 2), rrng.uniform(-fill.hy / 2, fill.hy / 2))
            out += dk.scorch(f"{name} Scorch {j}", sx, sy, rrng, rrng.uniform(0.9, 1.6))
        if rrng.random() < 0.3:     # an emergency lamp still glowing red on a wall
            (lx, ly), _ = fill.world(rrng.choice((-1, 1)) * (fill.hx - 10), rrng.uniform(-fill.hy, fill.hy) * 0.7)
            out.append(go(f"{name} Lamp", [{"__type": "Sandbox.PointLight", "__guid": g(name + "/lamp"), "__enabled": True,
                                            "LightColor": "1,0.14,0.08,1", "Radius": 460, "Attenuation": 1.6,
                                            "Shadows": False}], pos=f"{lx:.1f},{ly:.1f},{FLOOR + 150}"))
        out += fill.out
    out += [gp.build(name, x, y, yaw) for name, gp, x, y, yaw in ruin_debris]
    kids.extend(ruin_kids)
    return out


ruin_dressing = ruins()

# ── Patrol zones: a SpaceBox.PatrolZone per house and one for the whole lab - each room's span round the ring and every
# doorway with the two rooms it joins (-1 = outside), so the station's pirates and scientists can walk room to room
# (Code/Game/PirateStationSpawner.cs). All world angles (A applied), station-local.
def zone_tag(name, kind, rooms, doors):
    """rooms: (a0, a1, r0, r1) world angles; doors: ((x, y), room, room)."""
    def v(xy): return f"{xy[0]:.1f},{xy[1]:.1f},{FLOOR}"
    return go(name, [{"__type": "SpaceBox.PatrolZone", "__guid": g(name + "/zone"), "__enabled": True,
                      "Kind": kind, "RoomBoxes": [f"{r[0]:.3f},{r[1]:.3f},{r[2]:.1f},{r[3]:.1f}" for r in rooms],
                      "Doors": [v(d[0]) for d in doors], "DoorRooms": [x for d in doors for x in d[1:3]]}])


def phi_zone(name, kind, cells, back_rooms):
    """A block of rooms (phi boxes) as one zone: the rooms, then the back rooms walled off in some (a back room wins over
    the room it's in). Doorways come from the DOORS registry: whichever of its rooms lie just either side of each one; a
    doorway at either end of the block with a room on one side only leads outside."""
    rooms = [(A(a0), A(a1), r0, r1) for a0, a1, r0, r1 in cells]
    backs = [(A(b[0]), A(b[1]), b[2], b[3]) for b in back_rooms]
    allr = rooms + backs
    lo, hi = min(r[0] for r in rooms), max(r[1] for r in rooms)

    def room_at(a, r):
        for i in range(len(allr) - 1, -1, -1):
            a0, a1, r0, r1 = allr[i]
            if a0 + 1e-6 < a < a1 - 1e-6 and r0 + 1e-6 < r < r1 - 1e-6: return i
        return None
    doors = []
    for x, y, half in DOORS:
        r = math.hypot(x, y)
        a = math.degrees(math.atan2(y, x)) % 360
        if not lo - 0.5 <= a <= hi + 0.5: continue
        e = math.degrees(45 / r)
        hit = []
        for pa, pr in ((a - e, r), (a + e, r), (a, r - 45), (a, r + 45)):
            k = room_at(pa, pr)
            if k is not None and k not in hit: hit.append(k)
        if len(hit) == 2: doors.append(((x, y), hit[0], hit[1]))
        elif len(hit) == 1 and (abs(a - lo) < 0.5 or abs(a - hi) < 0.5): doors.append(((x, y), hit[0], -1))
    return zone_tag(name, kind, allr, doors)


zones = []
for hall, h in houses:
    hd = dk.house_doors(h)
    zones.append(zone_tag(f"{hall} House {h['no']}", "house", h["rooms"], [(d[0], d[1], d[2]) for d in hd]))
zones.append(phi_zone("Lab", "lab", lab_cells, [b for _, b in sorted(lab_backs.items())]))
for cl, (rooms, backs) in work_zone.items():
    zones.append(phi_zone(f"Workshops ({cl})", "workshop", rooms, backs))
# The ruined area: open ground among broken walls, one big "room" with no doorways; its pirates keep to their own patch.
zones.append(zone_tag("Ruins", "open", [(A(B0), A(B1), R_IN, R_OUT)], []))
for z in zones[len(houses):]:
    c = z["Components"][0]
    print(f"zone {z['Name']}: {len(c['RoomBoxes'])} rooms, {len(c['Doors'])} doorways")


# ── Dressing (the housing quarter so far): every house furnished room by room, and the hallways' street furniture.
dressing = []
for hall, h in houses:
    dressing += dk.dress_house(hall, h, hrng)
for name, span, fronts in halls:
    dressing += hallway_dressing(name, span, fronts)
dressing += work_dressing
dressing += lab_dressing
dressing += ruin_dressing
kids.append(go("Dressing", children=dressing))

interior = go("Interior", [{"__type": "SpaceBox.ShipInterior", "__guid": g("interior/si"), "__enabled": True,
                            "SpawnPoint": {"_type": "gameobject", "go": g("Bay 1 Entry")}, "FloorHeight": FLOOR,
                            "ShowGreybox": True}], kids)

# ── Hull colliders on the flight plane: the hub, ring segments with a gap at each bay's mouth, a wall behind each bay.
hull = [go("Hub Collider", [{"__type": "Sandbox.HullCollider", "__guid": g("hubcol/c"), "__enabled": True, "Type": "Cylinder",
                              "Center": "0,0,0", "Radius": HUB_R, "Height": 2000, "Slices": 16, "IsTrigger": False, "Static": False}])]
SEGMENTS = 60
seg_len = 2 * math.pi * BAND_OUT / SEGMENTS + 60
# A ring segment is left out wherever it would reach into a bay's box (its inner corners are the widest angle), and a
# side collider along each bay wall fills the ring band out to the first segment kept.
GAP_HALF = math.degrees(math.atan2(W, U_BACK)) + 180 / SEGMENTS + 1
SIDE_T = BAND_OUT * math.sin(math.radians(GAP_HALF)) - W
SIDE_STRIP = 200
for i in range(SEGMENTS):
    a = (i + 0.5) * 360 / SEGMENTS
    if near_bay(a, GAP_HALF): continue
    x, y = polar(a, (BAND_IN + BAND_OUT) / 2, 0)
    hull.append(collider_box(f"Ring Collider {i}", x, y, a, BAND_OUT - BAND_IN, seg_len))
for theta, bay in BAYS.items():
    x, y = polar(theta, U_BACK - 150, 0)
    hull.append(collider_box(f"{bay} Back Collider", x, y, theta, 300, 2 * W + 300))
    for tag, sv in (("L", 1), ("R", -1)):
        # thick, but stopping where its outer corner meets the ring's outer face; a thin strip runs on to the mouth
        u_end = math.sqrt(BAND_OUT ** 2 - (W + T + SIDE_T) ** 2)
        x, y = polar(theta, (U_BACK + u_end) / 2, sv * (W + T + SIDE_T / 2))
        hull.append(collider_box(f"{bay} Side Collider {tag}", x, y, theta, u_end - U_BACK, SIDE_T))
        x, y = polar(theta, (u_end + U1) / 2, sv * (W + T + SIDE_STRIP / 2))
        hull.append(collider_box(f"{bay} Side Strip {tag}", x, y, theta, U1 - u_end, SIDE_STRIP))

visual = go("Visual", [{"__type": "Sandbox.ModelRenderer", "__guid": g("visual/r"), "__enabled": True, "Model": MODEL,
                        "BodyGroups": 18446744073709551615, "RenderType": "On", "Tint": TINT}],
            pos=f"0,0,{VISUAL_Z}", scale=f"{S_XY},{S_XY},{S_Z}")
root = go("Pirate Station", [
    {"__type": "Sandbox.Rigidbody", "__guid": g("rb"), "__enabled": True, "Gravity": False, "MotionEnabled": False,
     "Locking": {"X": True, "Y": True, "Z": True, "Pitch": True, "Yaw": True, "Roll": True}},
    {"__type": "SpaceBox.Ship", "__guid": g("ship"), "__enabled": True, "DisplayName": "Pirate Station",
     "Description": "A pirate den. Fly into one of its two bays.",
     "IsStatic": True, "MaxHull": 1000000, "Armor": 1000, "MaxShield": 0, "AutoFitCollider": False,
     "FootprintOverride": BAND_OUT, "Visual": {"_type": "gameobject", "go": g("Visual")}},
], [visual, interior, go("Hull", children=hull),
    go("Patrol Zones", [{"__type": "SpaceBox.PirateStationSpawner", "__guid": g("zones/spawner"), "__enabled": True}],
       zones)])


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
