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


class Walls:
    """Wall pieces for one zone, named '<prefix> W<n>'. Doors are (centre, half-width in units)."""
    def __init__(self, prefix): self.prefix, self.n = prefix, 0

    def _seg(self, x0, y0, x1, y1):
        self.n += 1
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
        for b0, b1 in self._solid(p0, p1, [(d, math.degrees(h / r)) for d, h in doors]):
            n = max(1, math.ceil((b1 - b0) / WALL_STEP))
            pts = [polar(A(b0 + (b1 - b0) * i / n), r, 0) for i in range(n + 1)]
            for i in range(n): self._seg(*pts[i], *pts[i + 1])

    def radial(self, p, r0, r1, doors=()):
        """Wall at phi p from radius r0 to r1; doors = (radius, half-width)."""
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


def house_split(w, h, a0, a1, r0, r1, rdoors, adoors, lv):
    """Split a house (phi a0..a1, radius r0..r1) into rooms with a doorway in every new wall, keeping new walls clear
    of the doorways already in its sides: rdoors (radius, half) in radial walls, adoors (phi, half) in arc walls."""
    rm = (r0 + r1) / 2
    width, depth = math.radians(a1 - a0) * rm, r1 - r0
    clear = 50                  # a new wall's end stays this far past the edge of a doorway in the wall it meets
    m = HOUSE_ROOM_MIN
    for attempt in range(40 if lv > 0 else 0):
        radial_first = (width >= depth) != (attempt >= 24)     # the long way first, then across
        mid = attempt % 24 < 12                                 # near the middle first, then anywhere that fits
        if radial_first and width >= 2 * m:
            lo, hi = a0 + math.degrees(m / rm), a1 - math.degrees(m / rm)
            at = hrng.uniform(max(lo, a0 + (a1 - a0) * 0.3), min(hi, a0 + (a1 - a0) * 0.7)) if mid else hrng.uniform(lo, hi)
            if any(abs(math.radians(at - p)) * rm < clear + hh for p, hh in adoors): continue
            d = hrng.uniform(r0 + DOOR / 2 + 60, r1 - DOOR / 2 - 60)
            w.radial(at, r0, r1, [(d, DOOR / 2)])
            h["doors"].append(("r", A(at), d))
            house_split(w, h, a0, at, r0, r1, rdoors + [(d, DOOR / 2)], [x for x in adoors if x[0] < at], lv - 1)
            house_split(w, h, at, a1, r0, r1, rdoors + [(d, DOOR / 2)], [x for x in adoors if x[0] > at], lv - 1)
            return
        if not radial_first and depth >= 2 * m:
            at = (hrng.uniform(max(r0 + m, r0 + depth * 0.3), min(r1 - m, r0 + depth * 0.7)) if mid
                  else hrng.uniform(r0 + m, r1 - m))
            if any(abs(at - p) < clear + hh for p, hh in rdoors): continue
            half = math.degrees((DOOR / 2 + 60) / at)
            d = hrng.uniform(a0 + half, a1 - half)
            w.arc(at, a0, a1, [(d, DOOR / 2)])
            h["doors"].append(("a", A(d), at))
            house_split(w, h, a0, a1, r0, at, [x for x in rdoors if x[0] < at], adoors + [(d, DOOR / 2)], lv - 1)
            house_split(w, h, a0, a1, at, r1, [x for x in rdoors if x[0] > at], adoors + [(d, DOOR / 2)], lv - 1)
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
        if e in opened: continue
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
    exit_cell = next(c for c in cells if c[0] == band_of(exit_r) and abs(c[2] - p1) < 1e-9)
    return rs


def cluster(name, p0, p1, doors0, doors1, levels=5):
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
maze("Maze", L0 + HALL, 180 - L0 - HALL, 3, COR_MID, COR_MID)

# Right side: rooms, the battle area, rooms.
B0, B1 = 245, 295
cluster("Rooms 2", 180 + L0, B0, [(COR_MID, DOOR / 2)], [(3850, WIDE / 2), (4950, DOOR / 2)])
cluster("Rooms 1", B1, 360 - L0, [(3800, DOOR / 2), (4700, WIDE / 2)], [(COR_MID, DOOR / 2)])
ends.radial(B0, R_IN, R_OUT, [(3850, WIDE / 2), (4950, DOOR / 2)])
ends.radial(B1, R_IN, R_OUT, [(3800, DOOR / 2), (4700, WIDE / 2)])

room("battle", B0, B1, R_IN, R_OUT)
bw = Walls("Battle")
bw.radial(252, 4650, R_OUT)                  # stubs of what were rooms
bw.arc(4000, 257, 265.5)
bw.radial(262, 4520, 4800)
bw.radial(271, 4450, 4980); bw.arc(4450, 271, 278)          # an L, half a room
bw.arc(4980, 274.5, 276.5)
bw.radial(284, R_IN, 3950)
bw.arc(4850, 285.5, 290)
bw.arc(3950, 281, 284)
for i, (p, r, s) in enumerate(((258, 4500, 420), (268, 3800, 520), (279, 4700, 360), (288, 4250, 300))):   # scorch
    x, y = polar(A(p), r, 0)
    kids.append(ibox(f"Scorch {i + 1}", "Floor", x, y, A(p) + rng.uniform(0, 90), s, s * rng.uniform(0.6, 1.0),
                     color=",".join(f"{c:.3f}" for c in TINTS["scorch"]) + ",1", z=FLOOR - 2))


# ── Dressing (the housing quarter so far): every house furnished room by room, and the hallways' street furniture.
dressing = []
for hall, h in houses:
    dressing += dk.dress_house(hall, h, hrng)
for name, span, fronts in halls:
    dressing += hallway_dressing(name, span, fronts)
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
