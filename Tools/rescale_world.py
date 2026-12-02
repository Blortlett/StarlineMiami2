"""
Rescales distances and speeds stored in the ship prefabs and in the open scene by a factor,
through the running s&box editor (sbox-cli). Used for the move to real scale (factor 2.6247 =
0.3937 / 0.15, see docs/plan-walkable-ships.md).

What gets multiplied:
  - Ship stats that are distances/speeds (MaxSpeed, accelerations, AssistGrip, ...)
  - Every saved GameObject's local position (ships, hardpoints, set dressing, ...)
  - Distance properties on SpaceBox/engine components in the scene (camera heights, ZFar, AI
    distances, weapon speeds/ranges/sizes, asteroid field, starfield, backdrop)
  - The backdrop plane's scale (the dev plane model doesn't change with our import scale)
Never multiplied: angles, turn rates, times, damage, health, ratios.

Code defaults are NOT touched - change those in code. Model sizes come from Tools/import_art.py.

Usage (editor open, NOT in play mode):  python Tools/rescale_world.py 2.6247
"""
import json, os, subprocess, sys, tempfile

FACTOR = float(sys.argv[1]) if len(sys.argv) > 1 else sys.exit("usage: rescale_world.py <factor>")
ENGINE = os.environ.get("FACEPUNCH_ENGINE", r"C:\Program Files (x86)\Steam\steamapps\common\sbox")
CLI = os.path.join(ENGINE, "bin", "managed", "sbox-cli.exe")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

SHIP_FIELDS = ["MaxSpeed", "ForwardAcceleration", "ReverseAcceleration", "MaxReverseSpeed", "StrafeAcceleration",
               "MaxStrafeSpeed", "OverspeedDeceleration", "AssistGrip"]

# Component type name -> distance/speed properties (float or RangedFloat)
SCENE_FIELDS = {
    "Ship": SHIP_FIELDS,
    "AIPilot": ["OrbitDistance", "ChaseDistance", "WanderRadius", "BoostDistance", "FireRange", "AimError"],
    "PulseLaser": ["Speed", "Range", "Length", "Width", "LightRadius", "ImpactImpulse"],
    "GatlingCannon": ["Speed", "Range", "Length", "Width", "LightRadius", "ImpactImpulse"],
    "HeavyMissileLauncher": ["LaunchSpeed", "MaxSpeed", "Acceleration", "BlastRadius", "BlastImpulse", "LockRadius"],
    "ShipCamera": ["Height", "MinHeight", "MaxHeight"],
    "CameraComponent": ["ZFar", "ZNear"],
    "AsteroidField": ["Radius", "ClearRadius", "BackgroundDepth"],
    "Starfield": ["Depth", "Size"],
    "Backdrop": ["Depth", "MaxSlide"],
    "SpaceGameManager": ["SpawnRadius"],
}


def cli(tool, args):
    r = subprocess.run([CLI, "--call", tool, json.dumps(args)], cwd=ROOT, capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0:
        sys.exit(f"{tool} failed: {r.stderr or r.stdout}")
    return r.stdout


def scale_vec(s):
    return ",".join(f"{float(v) * FACTOR:.4f}" for v in s.split(","))


status = json.loads(cli("editor_status", {}))
if status["IsPlaying"]:
    sys.exit("Stop play mode first - scene edits during play are discarded.")

# ── Prefabs
for name in ["interceptor", "fighter", "striker", "heavy_fighter", "bomber", "prospector"]:
    path = f"prefabs/ships/{name}.prefab"
    doc = json.loads(cli("asset_read", {"path": path}))
    root = doc["RootObject"]
    for comp in root["Components"]:
        if comp["__type"] == "SpaceBox.Ship":
            for f in SHIP_FIELDS:
                if f in comp: comp[f] = round(comp[f] * FACTOR, 2)
    for child in root.get("Children", []):
        child["Position"] = scale_vec(child.get("Position", "0,0,0"))
    cli("asset_write", {"path": path, "json": json.dumps(doc, indent=2)})
    print("prefab", path)

# ── Scene (bulk edit of the scene open in the editor)
fields_cs = ",\n".join(f'    ["{t}"] = new[] {{ {", ".join(chr(34) + f + chr(34) for f in fs)} }}' for t, fs in SCENE_FIELDS.items())
script = f"""
const float k = {FACTOR}f;
var scene = Editor.SceneEditorSession.Active.Scene;
var fields = new System.Collections.Generic.Dictionary<string, string[]> {{
{fields_cs}
}};
int moved = 0, props = 0;
foreach ( var go in scene.GetAllObjects( true ).ToList() )
{{
    if ( go.Flags.HasFlag( GameObjectFlags.NotSaved ) ) continue;
    go.LocalPosition *= k; moved++;
    if ( go.Components.Get<SpaceBox.Backdrop>( true ) is not null ) go.LocalScale *= k;
    foreach ( var c in go.Components.GetAll() )
    {{
        if ( !fields.TryGetValue( c.GetType().Name, out var names ) ) continue;
        foreach ( var n in names )
        {{
            var p = c.GetType().GetProperty( n );
            if ( p is null ) continue;
            var v = p.GetValue( c );
            if ( v is float f ) p.SetValue( c, f * k );
            else if ( v is RangedFloat r ) p.SetValue( c, new RangedFloat( r.Min * k, r.Max * k ) );
            else continue;
            props++;
        }}
    }}
}}
Editor.SceneEditorSession.Active.HasUnsavedChanges = true; // direct edits don't mark the scene dirty
return new {{ moved, props }};
"""
with tempfile.NamedTemporaryFile("w", suffix=".cs", delete=False, encoding="utf-8") as f:
    f.write(script)
print("scene", cli("run_csharp", {"path": f.name}).strip())
os.unlink(f.name)
print(cli("save_scene", {}).strip())
