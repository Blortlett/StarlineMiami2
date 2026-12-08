"""
Set-dressing kit shared by the station generators: the furniture library (prop groups with one tight collision box each),
room roles for a house, and the room filler that pushes props against walls clear of the doorways.

Taken from Tools/setup_station.py (which still has its own copy) so the pirate station can furnish its houses the same
way. Rooms are polar boxes (a0, a1, r0, r1) in station-local degrees and units; a house is a dict with "rooms",
"doors" (("a", angle, radius) for a doorway in an arc wall, ("r", angle, radius) in a radial wall), "front" (doorway
angles in its road-side wall), "road" (that wall's radius), "row" (0 = the road is its outer side, 1 = inner),
"box", "side", "fixed" and "warehouse".

Set NAMESPACE before building anything: object ids are uuid5 of it plus the object's name.
"""
import itertools, math, uuid

NAMESPACE = "spacebox/dress/"
FLOOR = -400
T = 24
H = 150


def g(n): return str(uuid.uuid5(uuid.NAMESPACE_URL, NAMESPACE + n))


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
    "controlpanel_01": (100, 209, 0, 0, 0, 180),   # back 0 faced the wall (user, 2026-12-08)
    "engine_construction_01": (101, 60, -50, -30, 0, 90),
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


# ── Warzone props (looted rooms, wrecks, burning junk), from the trade station's warzone quarter.
GRIME = ["0.34,0.31,0.26,1", "0.28,0.30,0.27,1", "0.36,0.29,0.24,1", "0.26,0.25,0.28,1"]
DIRTY = "0.52,0.50,0.44,1"
LITTER = ["foodpacket_01", "foodpacket_02", "foodpacket_03", "foodpacket_04"]
BURNT = "0.12,0.10,0.09,1"


def mattress(rng):      # a mattress on the floor with a rumpled blanket
    gp = Grp(70, 130).box(0, 0, 70, 130, 12, rng.choice(GRIME))
    return gp.box(rng.uniform(-6, 6), rng.uniform(-5, 30), 64, rng.uniform(55, 80), 3, rng.choice(RUGS), z=12,
                  yaw=rng.uniform(-12, 12))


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


def fire_heap(rng):     # a smouldering heap: rubble with a low orange glow (you can wade through it)
    return Grp(60, 60, block=False).add("rubble_pile_02", s=rng.uniform(1.2, 1.8), yaw=rng.uniform(0, 360)).light(
        0, 0, 30, rng.choice(("1,0.45,0.12,1", "1,0.55,0.2,1")), rng.randint(220, 340))


def fire_barrel(rng):   # a burning drum: a barrel with an orange glow
    return Grp(36, 36).add("barrel_01", s=2.4, tint="0.35,0.25,0.2,1").light(0, 0, 80, "1,0.5,0.15,1", 420)


def burnt_dumpster(rng): return Grp(62, 130).box(0, 0, 62, 130, 48, "0.07,0.06,0.05,1").box(0, 0, 66, 134, 3, "0.03,0.03,0.03,1", z=48)
def burnt_cart(rng): return single("cart_01", 1.3, tint=BURNT)
def barricade(rng):     # crates and bits of panel piled in a row
    row = [rng.choice(JUNK[:2]) for _ in range(rng.randint(3, 4))]
    length = sum(l for *_, l in row) + 2 * (len(row) - 1)
    gp = Grp(26 * 1.8, length)
    y = -length / 2
    for m, yaw, d, l in row:
        gp.add(m, y=y + l / 2, yaw=rng.uniform(-3, 3), s=1.8)
        y += l + 2
    return gp.add("detail_panel_broken_01", y=rng.uniform(-length / 4, length / 4), z=CRATE_H, yaw=rng.uniform(0, 360), s=1.2)
