"""
Sets up each ship prefab's weapon slots (Hardpoints) and fuel tank (ShipLoadout), through the running s&box editor
(sbox-cli asset_read -> edit -> asset_write, so the editor validates and recompiles the prefab).

Each weapon goes on its own child object "Hardpoint <n>" placed at the muzzle. Re-running replaces
existing "Hardpoint" children, so it's safe to tweak LOADOUTS and run again. Anything else you've
changed on the prefab in the editor is kept.

Usage (editor must have the project open):  python Tools/mount_loadouts.py
"""
import json, os, subprocess, sys, uuid

ENGINE = os.environ.get("FACEPUNCH_ENGINE", r"C:\Program Files (x86)\Steam\steamapps\common\sbox")
CLI = os.path.join(ENGINE, "bin", "managed", "sbox-cli.exe")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

MISSILE_MODEL = "models/fx/sm_misslebody.vmdl"

# Weapon class -> the ship-module item that fits it into a slot.
ITEM_FOR = {"PulseLaser": "items/pulse_laser.item", "GatlingCannon": "items/gatling_cannon.item",
            "HeavyMissileLauncher": "items/heavy_missile_launcher.item", "MiningLaser": "items/mining_laser.item"}

# The starter ship's slots start EMPTY (you craft weapons). Other ships keep their weapons fitted
# (they aren't obtainable yet; handy in the flight sandbox).
EMPTY_SLOTS = {"fighter"}

# Fuel: (starting fuel, burn per second while piloted). The starter Fighter starts empty: stranded.
FUEL = {"interceptor": (20, 0.05), "fighter": (0, 0.05), "striker": (20, 0.06),
        "heavy_fighter": (20, 0.07), "bomber": (20, 0.09), "prospector": (20, 0.08)}

# (default weapon, fire group, local muzzle position "x,y,z") - x = forward, y = left. Real-scale units.
# Each entry is a weapon SLOT; the weapon is only fitted if the ship isn't in EMPTY_SLOTS.
# Max two weapon types per ship; pulse lasers / gatlings may be paired within a group.
LOADOUTS = {
    # All player ships are 2x walkable ships; positions are ship-local at that size.
    "interceptor":   [("PulseLaser", "Primary", "210,262,0"), ("PulseLaser", "Primary", "210,-262,0"),
                      ("HeavyMissileLauncher", "Secondary", "52,0,0")],
    "fighter":       [("PulseLaser", "Primary", "236,210,0"), ("PulseLaser", "Primary", "236,-210,0"),
                      ("GatlingCannon", "Secondary", "394,0,0")],
    "striker":       [("GatlingCannon", "Primary", "314,158,0"), ("GatlingCannon", "Primary", "314,-158,0"),
                      ("HeavyMissileLauncher", "Secondary", "0,0,0")],
    "heavy_fighter": [("PulseLaser", "Primary", "262,289,0"), ("PulseLaser", "Primary", "262,-289,0"),
                      ("GatlingCannon", "Secondary", "368,105,0"), ("GatlingCannon", "Secondary", "368,-105,0")],
    "bomber":        [("PulseLaser", "Primary", "630,0,0"),
                      ("HeavyMissileLauncher", "Secondary", "158,0,0")],
    "prospector":    [("PulseLaser", "Primary", "682,0,0"),
                      ("GatlingCannon", "Secondary", "314,0,0")],
}


def cli(tool, args):
    r = subprocess.run([CLI, "--call", tool, json.dumps(args)], cwd=ROOT, capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0:
        sys.exit(f"{tool} failed: {r.stderr or r.stdout}")
    return r.stdout


def hardpoint(prefab, i, weapon, group, pos):
    # A Hardpoint slot; the weapon component is spawned at runtime from the equipped item.
    comp = {"__type": "SpaceBox.Hardpoint", "__guid": str(uuid.uuid5(uuid.NAMESPACE_URL, f"spacebox/{prefab}/hp{i}/w")),
            "__enabled": True, "Group": group,
            "Equipped": None if prefab in EMPTY_SLOTS else ITEM_FOR[weapon]}
    return {
        "__guid": str(uuid.uuid5(uuid.NAMESPACE_URL, f"spacebox/{prefab}/hp{i}")), "__version": 1, "Flags": 0,
        "Name": f"Hardpoint {i + 1} ({group})", "Position": pos, "Rotation": "0,0,0,1", "Scale": "1,1,1",
        "Tags": "", "Enabled": True, "Components": [comp], "Children": [],
    }


for prefab, loadout in LOADOUTS.items():
    path = f"prefabs/ships/{prefab}.prefab"
    doc = json.loads(cli("asset_read", {"path": path}))
    root = doc["RootObject"]
    root["Children"] = [c for c in root.get("Children", []) if not c["Name"].startswith("Hardpoint")]
    root["Children"] += [hardpoint(prefab, i, *w) for i, w in enumerate(loadout)]
    start_fuel, burn = FUEL[prefab]
    root["Components"] = [c for c in root["Components"] if c["__type"] != "SpaceBox.ShipLoadout"] + [{
        "__type": "SpaceBox.ShipLoadout", "__guid": str(uuid.uuid5(uuid.NAMESPACE_URL, f"spacebox/{prefab}/loadout")),
        "__enabled": True, "FuelCapacity": 50, "FuelBurnPerSecond": burn, "StartingFuel": start_fuel}]
    print(cli("asset_write", {"path": path, "json": json.dumps(doc, separators=(",", ":"))}).strip()[:200])
    print(f"  {prefab}: {', '.join(f'{w} ({g})' for w, g, _ in loadout)}")
