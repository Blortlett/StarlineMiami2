"""Bake the system map's icons (Assets/ui/map): one shaded planet per kind, from the planet textures that
import_art.py bakes (Assets/materials/planets/planet_<kind>.png), and the sun.

Each planet is the texture wrapped round a sphere, lit from the upper left, with a thin atmosphere rim.
Run: python Tools/map_icons.py
"""
import math
import os

from PIL import Image, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "Assets", "materials", "planets")
OUT = os.path.join(ROOT, "Assets", "ui", "map")
SIZE = 256
RADIUS = SIZE / 2 - 8  # room for the glow

# kind -> atmosphere rim colour
PLANETS = {
    "earth": (120, 190, 255),
    "mars": (255, 170, 120),
    "lava": (255, 110, 40),
    "toxic": (190, 255, 90),
}

LIGHT = (-0.55, -0.45, 0.70)  # from the upper left
_l = math.sqrt(sum(c * c for c in LIGHT))
LIGHT = tuple(c / _l for c in LIGHT)


def pixels():
    """Every pixel inside the disc: (x, y, normal x, y, z, distance from the centre 0..1)."""
    c = (SIZE - 1) / 2
    for y in range(SIZE):
        for x in range(SIZE):
            nx, ny = (x - c) / RADIUS, (y - c) / RADIUS
            d2 = nx * nx + ny * ny
            if d2 <= 1.0:
                yield x, y, nx, ny, math.sqrt(1.0 - d2), math.sqrt(d2)


def sample(tex, nx, ny, nz, spin=0.6, repeat=1):
    """The texture wrapped round the sphere: longitude across, latitude down."""
    w, h = tex.size
    lon = math.atan2(nx, nz) + spin
    lat = math.asin(max(-1.0, min(1.0, -ny)))
    u = int(((lon / (2 * math.pi) * repeat) % 1.0) * (w - 1))
    v = int((0.5 - lat / math.pi) * (h - 1))
    return tex.getpixel((u, v))


def with_glow(img, colour, blur, strength):
    alpha = img.getchannel("A").point(lambda a: a * strength // 255)
    glow = Image.new("RGBA", img.size, colour + (0,))
    glow.putalpha(alpha.filter(ImageFilter.GaussianBlur(blur)))
    return Image.alpha_composite(glow, img)


def planet(kind, rim):
    tex = Image.open(os.path.join(SRC, f"planet_{kind}.png")).convert("RGB")
    img = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    px = img.load()
    for x, y, nx, ny, nz, d in pixels():
        r, g, b = sample(tex, nx, ny, nz)
        lam = max(0.0, nx * LIGHT[0] + ny * LIGHT[1] + nz * LIGHT[2])
        shade = 0.12 + 0.95 * lam ** 0.8
        edge = max(0.0, min(1.0, (d - 0.75) / 0.25)) ** 2
        k = 0.55 * edge * (0.25 + lam)
        out = [c / 255 * shade * (1 - 0.5 * edge) + rc / 255 * k for c, rc in zip((r, g, b), rim)]
        px[x, y] = tuple(int(max(0, min(1, c)) * 255) for c in out) + (255,)
    return with_glow(img, rim, 5, 120)


def sun():
    tex = Image.open(os.path.join(SRC, "planet_lava.png")).convert("L")
    img = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    px = img.load()
    for x, y, nx, ny, nz, d in pixels():
        spot = sample(tex, nx, ny, nz, spin=0.0, repeat=2) / 255
        # Hot, granular surface: yellow-white in the middle, deep orange at the limb.
        base = (1.0, 0.78 - 0.38 * d, 0.30 - 0.27 * d)
        f = 0.80 + 0.35 * spot
        px[x, y] = tuple(int(max(0, min(1, c * f)) * 255) for c in base) + (255,)
    return with_glow(img, (255, 140, 30), 9, 255)


def main():
    os.makedirs(OUT, exist_ok=True)
    for kind, rim in PLANETS.items():
        planet(kind, rim).save(os.path.join(OUT, f"planet_{kind}.png"))
    sun().save(os.path.join(OUT, "sun.png"))
    print("wrote", sorted(os.listdir(OUT)))


if __name__ == "__main__":
    main()
