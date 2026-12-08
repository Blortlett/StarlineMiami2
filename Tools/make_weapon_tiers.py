"""
Builds the recoloured weapon atlases for the weapon tiers (tier 2 uses the stock atlas):
  Assets/materials/weapons/weapon_rusty_color.png   - tier 1: rust browns, dull
  Assets/materials/weapons/weapon_exotic_color.png  - tier 3: polished gold, violet glow
Synty models sample flat swatches of the shared atlas, so recolouring the whole atlas just recolours the gun.
Greys are remapped by brightness onto a gradient; saturated swatches keep a share of their own hue.

Usage:  python Tools/make_weapon_tiers.py   (then the editor compiles the textures on its own)
"""
import os
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "Assets", "materials", "scifi_space", "polygon_scifi_space_color.png")
OUT = os.path.join(ROOT, "Assets", "materials", "weapons")

def lerp(a, b, t): return tuple(a[i] + (b[i] - a[i]) * t for i in range(3))

def gradient(stops, t):
    for (t0, c0), (t1, c1) in zip(stops, stops[1:]):
        if t <= t1: return lerp(c0, c1, (t - t0) / (t1 - t0) if t1 > t0 else 0)
    return stops[-1][1]

TIERS = {
    # name: (gradient stops by brightness, how much saturated swatches keep their hue, brightness gamma)
    "rusty": ([(0.0, (28, 18, 12)), (0.35, (92, 46, 24)), (0.65, (142, 78, 40)), (1.0, (176, 132, 96))], 0.35, 1.1),
    "exotic": ([(0.0, (70, 40, 8)), (0.3, (190, 120, 20)), (0.65, (250, 200, 60)), (1.0, (255, 245, 190))], 0.2, 0.75),
}

def build(stops, keep, gamma):
    # Lookup per (luma, saturation bucket) is overkill; the atlas is 2048^2 so do it with a palette cache.
    src = Image.open(SRC).convert("RGB")
    cache = {}
    def f(p):
        c = cache.get(p)
        if c is None:
            r, g, b = p
            luma = (0.299 * r + 0.587 * g + 0.114 * b) / 255
            sat = (max(p) - min(p)) / 255
            mapped = gradient(stops, luma ** gamma)
            k = keep * min(1.0, sat * 2)
            c = tuple(int(round(mapped[i] * (1 - k) + p[i] * k)) for i in range(3))
            cache[p] = c
        return c
    out = Image.new("RGB", src.size)
    out.putdata([f(p) for p in src.get_flattened_data()])
    return out

os.makedirs(OUT, exist_ok=True)
for name, (stops, keep, gamma) in TIERS.items():
    path = os.path.join(OUT, f"weapon_{name}_color.png")
    build(stops, keep, gamma).save(path)
    print("wrote", path)
