"""Slice the control-hint key icons (Assets/ui/keys) out of the keycap sheet, Assets/ui/keys/keys_sheet.png.

The sheet is a 17 x 16 grid of 64 px cells (row 0 is a mouse header). Most keys come twice: a filled white cap
and an outlined one. KEYS names the filled ones by (row, col); to use another key in a hint, add it here and
re-run. The hint UI (Code/UI/ControlHints.razor) draws Assets/ui/keys/<name>.png.
Run: python Tools/slice_keys.py
"""
import os

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DIR = os.path.join(ROOT, "Assets", "ui", "keys")
CELL = 64

KEYS = {
    # letters
    "a": (14, 4), "b": (12, 3), "c": (11, 2), "d": (10, 1), "e": (10, 5), "f": (9, 0), "g": (8, 11),
    "h": (8, 13), "i": (7, 0), "j": (7, 4), "k": (7, 6), "l": (7, 8), "m": (7, 10), "n": (7, 14),
    "p": (6, 10), "q": (5, 9), "r": (5, 15), "s": (4, 2), "t": (3, 3), "u": (3, 13), "v": (2, 0),
    "w": (2, 2), "x": (2, 6), "y": (2, 8), "z": (2, 10),
    # digits
    "0": (15, 1), "1": (15, 3), "2": (15, 5), "3": (15, 7), "4": (15, 9), "5": (15, 11), "6": (15, 13),
    "7": (15, 15), "8": (14, 0), "9": (14, 2),
    # wide keys
    "tab": (3, 5), "shift": (4, 8), "space": (4, 16), "alt": (14, 6), "esc": (10, 13), "enter": (6, 1),
    # mouse
    "mouse": (2, 12), "mouse_move": (2, 16), "lmb": (2, 14),
}


def main():
    sheet = Image.open(os.path.join(DIR, "keys_sheet.png")).convert("RGBA")
    for name, (row, col) in KEYS.items():
        cell = sheet.crop((col * CELL, row * CELL, (col + 1) * CELL, (row + 1) * CELL))
        cell = cell.crop(cell.getbbox())  # trimmed to the cap, so wide keys can be drawn as tall as letters
        cell.save(os.path.join(DIR, f"{name}.png"))
    print(f"wrote {len(KEYS)} keys to {DIR}")


if __name__ == "__main__":
    main()
