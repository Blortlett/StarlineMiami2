"""Grey line-art ghosts for the empty armor slots (head, torso, legs) -> Assets/ui/armor/*.png.
Drawn 4x and downsampled for smooth lines. Run: python Tools/make_armor_ghosts.py"""
import os
from PIL import Image, ImageDraw

S = 128          # output size
K = 4            # supersampling
W = 5 * K        # line width
COL = (255, 255, 255, 255)   # white; the HUD fades it to grey with opacity
OUT = os.path.join(os.path.dirname(__file__), "..", "Assets", "ui", "armor")

def canvas():
    im = Image.new("RGBA", (S * K, S * K), (0, 0, 0, 0))
    return im, ImageDraw.Draw(im)

def p(*pts):
    return [(x * K, y * K) for x, y in pts]

def save(im, name):
    im.resize((S, S), Image.LANCZOS).save(os.path.join(OUT, name + ".png"))

def head():
    im, d = canvas()
    # dome
    d.arc([24 * K, 18 * K, 104 * K, 104 * K], 180, 360, fill=COL, width=W)
    # sides down to the jaw, chin guard
    d.line(p((24, 61), (26, 92), (40, 104), (88, 104), (102, 92), (104, 61)), fill=COL, width=W, joint="curve")
    # visor
    d.rounded_rectangle([34 * K, 52 * K, 98 * K, 74 * K], radius=10 * K, outline=COL, width=W)
    # crest line
    d.line(p((64, 20), (64, 40)), fill=COL, width=W)
    save(im, "head")

def torso():
    im, d = canvas()
    d.line(p((48, 18), (30, 24), (12, 48), (24, 60), (34, 50), (34, 112), (94, 112), (94, 50), (104, 60), (116, 48), (98, 24), (80, 18)),
           fill=COL, width=W, joint="curve")
    # collar
    d.arc([48 * K, 6 * K, 80 * K, 34 * K], 0, 180, fill=COL, width=W)
    # zip / plate seam
    d.line(p((64, 34), (64, 112)), fill=COL, width=W)
    save(im, "torso")

def legs():
    im, d = canvas()
    # trousers
    d.line(p((34, 12), (94, 12), (98, 96), (72, 96), (64, 40), (56, 96), (30, 96), (34, 12)), fill=COL, width=W, joint="curve")
    d.line(p((34, 24), (94, 24)), fill=COL, width=W)   # waistband
    # boots
    d.line(p((30, 102), (56, 102), (56, 116), (22, 116), (22, 110), (30, 102)), fill=COL, width=W, joint="curve")
    d.line(p((72, 102), (98, 102), (106, 110), (106, 116), (72, 116), (72, 102)), fill=COL, width=W, joint="curve")
    save(im, "legs")

os.makedirs(OUT, exist_ok=True)
head(); torso(); legs()
print("wrote", OUT)
