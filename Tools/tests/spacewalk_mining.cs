// Milestone 2 test: airlock, spacewalk, tether, hand miner, damage, pickups. PLAY MODE (WalkableShip), via run_csharp.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var ch = pilot?.Character;
var inv = SpaceBox.PlayerInventory.Local;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) { ai.Enabled = false; ai.Ship.WorldPosition = new Vector3( 0, 0, -200000 ); }
var ship = pilot.HomeShip;
ship.WorldPosition = Vector3.Zero; ship.WorldRotation = Rotation.Identity; ship.SetMotion( Vector3.Zero, 0 );

// 1) Out through the airlock
var airlock = ship.GetComponentInChildren<SpaceBox.Airlock>();
ch.PlaceAt( airlock.GameObject );
await Task.Delay( 100 );
r["1 prompt at airlock"] = ch.Focus?.GetPrompt( ch );
airlock.Interact( ch );
await Task.Delay( 200 );
r["1 after airlock"] = new { ch.IsEva, OutsideDist = MathF.Round( ch.WorldPosition.Distance( airlock.OutsidePoint ), 1 ), Parent = ch.GameObject.Parent?.Name, HullHidden = scene.Camera.RenderExcludeTags.Has( ch.Interior.HideTag ) };

// 2) Drift away for 5 s: the tether must hold
ch.ScriptedMove = new Vector2( 1, 0 );
float maxDist = 0;
var t0 = Time.Now;
while ( Time.Now - t0 < 5f ) { maxDist = MathF.Max( maxDist, ch.WorldPosition.WithZ( 0 ).Distance( airlock.OutsidePoint.WithZ( 0 ) ) ); await Task.Delay( 10 ); }
ch.ScriptedMove = Vector2.Zero;
r["2 max distance vs tether length"] = $"{maxDist:0} / {ch.TetherLength:0}, strain {ch.TetherStrain:0.00}";

// 3) Hand miner on the nearest starter asteroid
inv.Clear(); inv.GiveStarterKit(); inv.ActiveHotbar = 0;
var rock = scene.GetAllComponents<SpaceBox.Mineable>().Where( m => m.GameObject.Name.Contains( "starter" ) )
	.OrderBy( m => m.WorldPosition.Distance( airlock.OutsidePoint ) ).First();
r["3 nearest starter asteroid from airlock"] = MathF.Round( rock.WorldPosition.WithZ( 0 ).Distance( airlock.OutsidePoint.WithZ( 0 ) ) );
var toRock = (rock.WorldPosition - airlock.OutsidePoint).WithZ( 0 ).Normal;
ch.WorldPosition = (rock.WorldPosition - toRock * 380f).WithZ( ship.WorldPosition.z );
ch.ScriptedAim = rock.WorldPosition;
ch.ScriptedUse = true;
int before = rock.Remaining;
await Task.Delay( 6000 );
var shot = new Bitmap( 1280, 720 ); scene.Camera.RenderToBitmap( shot );
ch.ScriptedUse = false;
r["3 mined in 6 s"] = new { RockInInventory = inv.Count( SpaceBox.Items.Rock ), AsteroidBefore = before, AsteroidAfter = rock.Remaining, Aimed = ch.AimedMineable == rock };

// 4) Damage: a bolt aimed at the spacewalker
float hp = ch.Health;
SpaceBox.Projectile.Create( scene, new SpaceBox.Projectile.Settings
{
	Position = ch.WorldPosition + new Vector3( -600, 0, 0 ), Velocity = new Vector3( 8000, 0, 0 ), Damage = 12, Lifetime = 1,
	Authoritative = true, Color = Color.Red, Brightness = 2, Length = 100, Width = 26,
} );
await Task.Delay( 300 );
r["4 health after bolt"] = $"{hp:0} -> {ch.Health:0}";

// 5) Pickup gets collected
int fuelBefore = inv.Count( SpaceBox.Items.Fuel );
SpaceBox.Pickup.Spawn( scene, ch.WorldPosition + new Vector3( 150, 60, 0 ), SpaceBox.Items.Fuel, 7, Vector3.Zero );
await Task.Delay( 2500 );
r["5 pickup collected (fuel)"] = $"{fuelBefore} -> {inv.Count( SpaceBox.Items.Fuel )}";

// 6) Back in through the airlock
ch.ScriptedAim = null;
ch.WorldPosition = airlock.OutsidePoint + new Vector3( -60, 0, 0 );
await Task.Delay( 150 );
r["6 prompt outside"] = ch.Focus?.GetPrompt( ch );
ch.Focus?.Interact( ch );
await Task.Delay( 200 );
r["6 after re-entering"] = new { ch.IsEva, Parent = ch.GameObject.Parent?.Name, HullHidden = scene.Camera.RenderExcludeTags.Has( ch.Interior.HideTag ) };

ch.ScriptedMove = null;
foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>( ).ToList() ) ai.Enabled = true;
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return shot;
