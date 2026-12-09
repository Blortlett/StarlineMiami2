"""
Creates/updates the item and recipe data assets (Assets/items/*.item, Assets/recipes/*.recipe) through
the running editor. Values here are starting balance (see docs/plan-meta-game.md); after the first run
you can tune them in the editor instead and stop re-running this.

Usage (editor open):  python Tools/setup_items.py
"""
import json, os, subprocess, sys

ENGINE = os.environ.get("FACEPUNCH_ENGINE", r"C:\Program Files (x86)\Steam\steamapps\common\sbox")
CLI = os.path.join(ENGINE, "bin", "managed", "sbox-cli.exe")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# key: (DisplayName, Kind, MaxStack, ShortName, IconColor, SellPrice, WeaponType, AmmoItem, Description)
ITEMS = {
    "rock": ("Rock", "Resource", 50, "RCK", "0.55,0.45,0.38,1", 1, None, None, "Raw asteroid. Smelt it into Fuel or Metal."),
    "fuel": ("Fuel", "Resource", 50, "FUL", "1,0.58,0.15,1", 3, None, None, "Ship fuel. Drag it into your ship's fuel tank."),
    "metal": ("Metal", "Resource", 50, "MTL", "0.55,0.63,0.72,1", 5, None, None, "Refined metal for crafting."),
    "gatling_rounds": ("Gatling Rounds", "Ammo", 200, "AMO", "0.95,0.82,0.3,1", 1, None, None, "Ammo for gatling cannons."),
    "heavy_missile": ("Heavy Missile", "Ammo", 10, "MSL", "0.9,0.3,0.25,1", 4, None, None, "Ammo for heavy missile launchers."),
    "hand_miner": ("Hand Miner", "Tool", 1, "HM", "0.35,0.8,0.45,1", 15, None, None, "Beam tool. Hold left click on an asteroid during a spacewalk to mine Rock."),
    "mining_laser": ("Mining Laser", "ShipModule", 1, "MLZ", "0.3,0.85,0.75,1", 25, "MiningLaser", None, "Ship beam that mines asteroids far faster than by hand."),
    "pulse_laser": ("Pulse Laser", "ShipModule", 1, "PLS", "0.3,0.75,1,1", 80, "PulseLaser", None, "Accurate energy bolts. No ammo needed."),
    "gatling_cannon": ("Gatling Cannon", "ShipModule", 1, "GAT", "1,0.66,0.3,1", 90, "GatlingCannon", "items/gatling_rounds.item", "Spins up to a stream of tracers. Uses Gatling Rounds."),
    "heavy_missile_launcher": ("Heavy Missile Launcher", "ShipModule", 1, "HML", "0.95,0.42,0.3,1", 120, "HeavyMissileLauncher", "items/heavy_missile.item", "Homing missiles with splash damage. Uses Heavy Missiles."),
    "small_rounds": ("Small Rounds", "Ammo", 100, "SR", "0.85,0.78,0.55,1", 1, None, None, "Ammo for the Pistol and Rifle. One per shot."),
    "pistol": ("Pistol", "HandWeapon", 1, "PST", "0.75,0.8,0.9,1", 15, None, "items/small_rounds.item", "Semi-automatic sidearm. Click to fire, on foot inside ships or on a spacewalk. Uses Small Rounds."),
    "rifle": ("Rifle", "HandWeapon", 1, "RFL", "0.55,0.7,0.95,1", 35, None, "items/small_rounds.item", "Automatic rifle. Hold to fire; longer reach, wider spread. Uses Small Rounds."),
    "shotgun_shells": ("Shotgun Shells", "Ammo", 50, "SHL", "0.9,0.35,0.3,1", 2, None, None, "Ammo for the Shotgun. Loaded one at a time."),
    "baseball_bat": ("Baseball Bat", "MeleeWeapon", 1, "BAT", "0.7,0.5,0.3,1", 8, None, None, "A solid swing at whoever's in front of you. No ammo needed."),
    "shotgun": ("Shotgun", "HandWeapon", 1, "SHG", "0.8,0.55,0.4,1", 25, None, "items/shotgun_shells.item", "Pump shotgun: a spray of pellets, short reach. Holds 5 shells; R loads them one at a time. Uses Shotgun Shells."),
}

# Hand weapon stats (Hand Weapon group on ItemDefinition).
# key: (Damage, FireInterval s, Automatic, Range, Spread degrees either side, TracerColor)
HAND_WEAPONS = {
    "pistol": (15, 0.35, False, 900, 1.5, "1,0.85,0.45,1"),
    "rifle": (10, 0.1, True, 1300, 3.0, "1,0.7,0.35,1"),
    "shotgun": (9, 0.8, False, 650, 8.0, "1,0.6,0.3,1"),
    "baseball_bat": (25, 0.75, False, 60, 0.0, "1,1,1,1"),   # Range = reach past the target's body; Spread unused
}
# Extra hand-weapon settings, merged as-is. Magazine guns load rounds from the bag one at a time (ReloadTime each).
HAND_WEAPON_EXTRA = {
    "pistol": {"HoldType": "Pistol", "Handedness": "Right", "HeldModel": "models/weapons/sm_wep_pistol_01.vmdl"},
    "rifle": {"HoldType": "Rifle", "Handedness": "Both", "HeldModel": "models/weapons/sm_wep_rifle_01.vmdl"},
    "shotgun": {"Pellets": 6, "MagazineSize": 5, "ReloadTime": 0.5, "HoldType": "Shotgun", "Handedness": "Both",
                "HeldModel": "models/weapons/sm_wep_shotgun_01.vmdl"},
    "baseball_bat": {"SwingArc": 100, "HitDelay": 0.2, "HoldType": "Swing", "Handedness": "Both",
                     "HeldModel": "weaponmodels/baseball_bat/mod_baseball_bat.vmdl", "HeldAngles": "33.5,0,0"},
}

# Listed in the order they appear at their station (SortOrder = position in this dict).
# key: (DisplayName, Station, inputs {item: n}, output item or None, output count, placeable prefab, footprint "x,y", description)
RECIPES = {
    "smeltery": ("Smeltery", "Build", {"rock": 5}, None, 0, "prefabs/placeables/smeltery.prefab", "50,50", "Processes Rock into Fuel and Metal."),
    "crafting_station": ("Crafting Station", "Build", {"metal": 5}, None, 0, "prefabs/placeables/crafting_station.prefab", "60,44", "Crafts ship modules and ammo."),
    "smelt_fuel": ("Fuel", "Smeltery", {"rock": 1}, "fuel", 1, None, None, None),
    "smelt_metal": ("Metal", "Smeltery", {"rock": 2}, "metal", 1, None, None, None),
    "craft_mining_laser": ("Mining Laser", "CraftingStation", {"metal": 5}, "mining_laser", 1, None, None, None),
    "craft_pulse_laser": ("Pulse Laser", "CraftingStation", {"metal": 20}, "pulse_laser", 1, None, None, None),
    "craft_gatling_cannon": ("Gatling Cannon", "CraftingStation", {"metal": 30}, "gatling_cannon", 1, None, None, None),
    "craft_gatling_rounds": ("Gatling Rounds", "CraftingStation", {"metal": 3}, "gatling_rounds", 50, None, None, None),
    "craft_heavy_missile_launcher": ("Heavy Missile Launcher", "CraftingStation", {"metal": 40, "fuel": 10}, "heavy_missile_launcher", 1, None, None, None),
    "craft_heavy_missiles": ("Heavy Missiles", "CraftingStation", {"metal": 3, "fuel": 2}, "heavy_missile", 2, None, None, None),
    "craft_pistol": ("Pistol", "CraftingStation", {"metal": 8}, "pistol", 1, None, None, None),
    "craft_rifle": ("Rifle", "CraftingStation", {"metal": 20}, "rifle", 1, None, None, None),
    "craft_shotgun": ("Shotgun", "CraftingStation", {"metal": 14}, "shotgun", 1, None, None, None),
    "craft_small_rounds": ("Small Rounds", "CraftingStation", {"metal": 2}, "small_rounds", 30, None, None, None),
    "craft_shotgun_shells": ("Shotgun Shells", "CraftingStation", {"metal": 2}, "shotgun_shells", 12, None, None, None),
    "craft_baseball_bat": ("Baseball Bat", "CraftingStation", {"metal": 4}, "baseball_bat", 1, None, None, None),
    "craft_hand_miner": ("Hand Miner", "CraftingStation", {"metal": 10}, "hand_miner", 1, None, None, None),
}


def cli(tool, args, ok_fail=False):
    r = subprocess.run([CLI, "--call", tool, json.dumps(args)], cwd=ROOT, capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0 and not ok_fail:
        sys.exit(f"{tool} failed: {r.stderr or r.stdout}")
    return r.returncode == 0, r.stdout


def upsert(path, ext, data):
    doc = json.dumps(data)
    ok, _ = cli("create_asset", {"type": ext, "path": path, "json": doc}, ok_fail=True)
    if not ok:  # exists: overwrite
        cli("asset_write", {"path": path, "json": doc})
    print(path)


only = sys.argv[1:]  # optional: "items" or "recipes", and/or item/recipe keys to limit to
keys = [a for a in only if a not in ("items", "recipes")]
only = [a for a in only if a in ("items", "recipes")]
if not only or "items" in only:
    for key, (name, kind, stack, short, color, price, wtype, ammo, desc) in ITEMS.items():
        if keys and key not in keys: continue
        d = {"DisplayName": name, "Description": desc, "Kind": kind, "MaxStack": stack, "ShortName": short,
             "IconColor": color, "SellPrice": price}
        if wtype: d["WeaponType"] = wtype
        if ammo: d["AmmoItem"] = ammo
        if key in HAND_WEAPONS:
            dmg, interval, auto, rng, spread, tracer = HAND_WEAPONS[key]
            d.update({"Damage": dmg, "FireInterval": interval, "Automatic": auto, "Range": rng, "Spread": spread, "TracerColor": tracer})
            d.update(HAND_WEAPON_EXTRA.get(key, {}))
        upsert(f"items/{key}.item", "item", d)

if not only or "recipes" in only:
    for order, (key, (name, station, inputs, out, n, prefab, footprint, desc)) in enumerate(RECIPES.items()):
        if keys and key not in keys: continue
        d = {"DisplayName": name, "Station": station, "Description": desc, "SortOrder": order,
             "Inputs": [{"Item": f"items/{i}.item", "Count": c} for i, c in inputs.items()]}
        if out: d["Output"] = f"items/{out}.item"; d["OutputCount"] = n
        if prefab: d["PlaceablePrefab"] = prefab; d["Footprint"] = footprint
        upsert(f"recipes/{key}.recipe", "recipe", d)

# New assets are registered with default values in memory; reload them from their files.
print(cli("run_csharp", {"path": os.path.join(ROOT, "Tools", "reload_resources.cs").replace("\\", "/")})[1].strip())
