"""
Mounts the default weapon loadout on each ship prefab, through the running s&box editor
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

# (weapon component, fire group, local muzzle position "x,y,z") - x = forward, y = left. Real-scale units.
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
    comp = {"__type": f"SpaceBox.{weapon}", "__guid": str(uuid.uuid5(uuid.NAMESPACE_URL, f"spacebox/{prefab}/hp{i}/w")),
            "__enabled": True, "Group": group}
    if weapon == "HeavyMissileLauncher":
        comp["MissileModel"] = MISSILE_MODEL
    return {
        "__guid": str(uuid.uuid5(uuid.NAMESPACE_URL, f"spacebox/{prefab}/hp{i}")), "__version": 1, "Flags": 0,
        "Name": f"Hardpoint {i + 1} ({weapon}, {group})", "Position": pos, "Rotation": "0,0,0,1", "Scale": "1,1,1",
        "Tags": "", "Enabled": True, "Components": [comp], "Children": [],
    }


for prefab, loadout in LOADOUTS.items():
    path = f"prefabs/ships/{prefab}.prefab"
    doc = json.loads(cli("asset_read", {"path": path}))
    root = doc["RootObject"]
    root["Children"] = [c for c in root.get("Children", []) if not c["Name"].startswith("Hardpoint")]
    root["Children"] += [hardpoint(prefab, i, *w) for i, w in enumerate(loadout)]
    print(cli("asset_write", {"path": path, "json": json.dumps(doc, separators=(",", ":"))}).strip()[:200])
    print(f"  {prefab}: {', '.join(f'{w} ({g})' for w, g, _ in loadout)}")
