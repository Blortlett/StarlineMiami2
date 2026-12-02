"""
Measures a ship hull's walkable body from its OBJ mesh, in ship-local units at a given scale.

The mesh's triangles are rasterised into a top-down grid that records the hull's top and bottom at
every point. Then, cut into slices along the length, the "body" in each slice is the contiguous run of
cells around the centre line where the hull is at least BODY_HEIGHT_FRACTION as thick as the slice's
thickest point. Wings and fins are thin, so they drop out.

Used by greybox_interiors.py. Run on its own to print a profile:
    python Tools/hull_profile.py SM_Ship_Fighter_01 2.0
"""
import math, os, sys

ART = os.environ.get("SPACEBOX_ART", r"C:\Users\John\Documents\GameDev\space")
REAL_SCALE = 0.3937
BODY_HEIGHT_FRACTION = 0.55
CELL_CM = 10.0


def load(name):
    V, F = [], []
    with open(os.path.join(ART, "OBJ", name + ".obj")) as f:
        for l in f:
            if l.startswith("v "):
                V.append(tuple(map(float, l.split()[1:4])))
            elif l.startswith("f "):
                idx = [int(p.split("/")[0]) - 1 for p in l.split()[1:]]
                for k in range(1, len(idx) - 1):
                    F.append((idx[0], idx[k], idx[k + 1]))
    return V, F


def heightmap(V, F):
    """Grid over (X width, Z length) in cm -> (bottom Y, top Y)."""
    xmin = min(v[0] for v in V); zmin = min(v[2] for v in V)
    grid = {}
    for a, b, c in F:
        A, B, C = V[a], V[b], V[c]
        x0 = math.floor((min(A[0], B[0], C[0]) - xmin) / CELL_CM); x1 = math.ceil((max(A[0], B[0], C[0]) - xmin) / CELL_CM)
        z0 = math.floor((min(A[2], B[2], C[2]) - zmin) / CELL_CM); z1 = math.ceil((max(A[2], B[2], C[2]) - zmin) / CELL_CM)
        det = (B[2] - C[2]) * (A[0] - C[0]) + (C[0] - B[0]) * (A[2] - C[2])
        if abs(det) < 1e-9:
            continue
        for ix in range(x0, x1 + 1):
            px = xmin + (ix + 0.5) * CELL_CM
            for iz in range(z0, z1 + 1):
                pz = zmin + (iz + 0.5) * CELL_CM
                w1 = ((B[2] - C[2]) * (px - C[0]) + (C[0] - B[0]) * (pz - C[2])) / det
                w2 = ((C[2] - A[2]) * (px - C[0]) + (A[0] - C[0]) * (pz - C[2])) / det
                w3 = 1 - w1 - w2
                if w1 < -0.01 or w2 < -0.01 or w3 < -0.01:
                    continue
                y = w1 * A[1] + w2 * B[1] + w3 * C[1]
                lo, hi = grid.get((ix, iz), (y, y))
                grid[(ix, iz)] = (min(lo, y), max(hi, y))
    return grid, xmin, zmin


def profile(name, class_scale, slices=24):
    """Returns (scale, [(x0, x1, half_width, floor_z, ceil_z)]) in ship-local units, rear to nose.
    OBJ axes: X = width, Y = up, Z = length (nose +Z). Ship-local: x = Z, y = X, z = Y."""
    s = REAL_SCALE * class_scale
    V, F = load(name)
    grid, xmin, zmin = heightmap(V, F)
    zmax = max(v[2] for v in V)
    centre_ix = int(round((0 - xmin) / CELL_CM - 0.5))
    nz = math.ceil((zmax - zmin) / CELL_CM)
    out = []
    for i in range(slices):
        iz0 = int(nz * i / slices); iz1 = int(nz * (i + 1) / slices)
        # thickness per column, taking the thinnest along the slice (so a door-sized gap can't sneak in)
        def thick(ix):
            vals = [grid.get((ix, iz)) for iz in range(iz0, iz1)]
            if any(v is None for v in vals) or not vals:
                return 0.0, 0.0, 0.0
            return min(hi - lo for lo, hi in vals), max(lo for lo, _ in vals), min(hi for _, hi in vals)
        cols = {ix: thick(ix) for ix in range(centre_ix - 400, centre_ix + 400)}
        tallest = max(t for t, _, _ in cols.values()) if cols else 0
        a = (zmin + iz0 * CELL_CM) * s; b = (zmin + iz1 * CELL_CM) * s
        if tallest <= 0 or cols[centre_ix][0] < BODY_HEIGHT_FRACTION * tallest:
            out.append((a, b, 0.0, 0.0, 0.0)); continue
        l = r = centre_ix
        while cols.get(l - 1, (0,))[0] >= BODY_HEIGHT_FRACTION * tallest: l -= 1
        while cols.get(r + 1, (0,))[0] >= BODY_HEIGHT_FRACTION * tallest: r += 1
        # symmetric half width (ships are mirrored; take the narrower side to be safe)
        half = min(centre_ix - l, r - centre_ix) * CELL_CM + CELL_CM / 2
        floor = cols[centre_ix][1]; ceil = cols[centre_ix][2]
        out.append((a, b, half * s, floor * s, ceil * s))
    return s, out


if __name__ == "__main__":
    name = sys.argv[1]; cs = float(sys.argv[2]) if len(sys.argv) > 2 else 2.0
    s, prof = profile(name, cs)
    print(f"{name} at {cs}x (scale {s:.4f})\n   x range        half-width   bottom   top")
    for x0, x1, hw, fl, ce in prof:
        print(f"{x0:7.0f}..{x1:6.0f}   {hw:8.0f}   {fl:6.0f}   {ce:6.0f}")
