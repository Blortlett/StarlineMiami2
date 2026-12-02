// Milestone 4 test: out of fuel, refuel, fuel burn, mining laser into the owner's inventory, ammo use.
// PLAY MODE (WalkableShip, Fighter), via run_csharp.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ship = pilot?.HomeShip;
if ( ship is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) { ai.Enabled = false; ai.Ship.WorldPosition = new Vector3( 0, 0, -200000 ); }
var loadout = ship.GetComponent<SpaceBox.ShipLoadout>();
inv.Clear(); inv.GiveStarterKit();
ship.WorldPosition = Vector3.Zero; ship.WorldRotation = Rotation.Identity; ship.SetMotion( Vector3.Zero, 0 );

// A scripted pilot flies the home ship (stands in for the player at the helm).
var bot = ship.GameObject.Components.Create<SpaceBox.ScriptedPilot>();
bot.Possess( ship );
ship.Mode = SpaceBox.FlightMode.Strafe;

// 1) Stranded: full throttle with an empty tank
r["1 starting fuel"] = loadout.FuelCount;
bot.Input = new SpaceBox.ShipInput { Throttle = 1, AimPoint = new Vector3( 100000, 0, 0 ) };
await Task.Delay( 1000 );
r["1 empty tank, full throttle"] = new { ship.OutOfFuel, Speed = MathF.Round( ship.Speed ) };

// 2) Refuel and go
inv.Add( SpaceBox.Items.Fuel, 10 );
loadout.LoadFuelFromInventory( inv, Array.FindIndex( inv.Slots, s => s?.Item == SpaceBox.Items.Fuel ) );
await Task.Delay( 1000 );
r["2 refuelled 10, 1 s of throttle"] = new { ship.OutOfFuel, Speed = MathF.Round( ship.Speed ), Tank = loadout.FuelCount };
bot.Input = new SpaceBox.ShipInput();
ship.SetMotion( Vector3.Zero, 0 );

// 3) Mining laser: craft-free (give it), equip, point at a starter asteroid
var laserItem = SpaceBox.Items.Get( "items/mining_laser.item" );
inv.Add( laserItem, 1 );
var hp = loadout.SlotsIn( SpaceBox.FireGroup.Primary ).First();
loadout.EquipFromInventory( hp, inv, Array.FindIndex( inv.Slots, s => s?.Item == laserItem ) );
var rock = scene.GetAllComponents<SpaceBox.Mineable>().Where( m => m.GameObject.Name.Contains( "starter" ) ).OrderBy( m => m.WorldPosition.Length ).First();
var dir = (rock.WorldPosition - ship.WorldPosition).WithZ( 0 ).Normal;
ship.WorldRotation = Rotation.LookAt( dir );
int rockBefore = inv.Count( SpaceBox.Items.Rock );
bot.Input = new SpaceBox.ShipInput { FirePrimary = true, AimPoint = rock.WorldPosition };
await Task.Delay( 1500 );
var shot = new Bitmap( 1280, 720 ); scene.Camera.RenderToBitmap( shot );
await Task.Delay( 1500 );
bot.Input = new SpaceBox.ShipInput { AimPoint = rock.WorldPosition };
r["3 mining laser 3 s"] = new { Weapon = hp.Weapon?.DisplayName, RockGained = inv.Count( SpaceBox.Items.Rock ) - rockBefore, HandMinerWouldBe = MathF.Round( 3 * 0.85f, 1 ) };

// 4) Gatling: no ammo -> no shots; with ammo -> uses it
var gatItem = SpaceBox.Items.Get( "items/gatling_cannon.item" );
var ammo = SpaceBox.Items.Get( "items/gatling_rounds.item" );
inv.Add( gatItem, 1 );
var hp2 = loadout.SlotsIn( SpaceBox.FireGroup.Secondary ).First();
loadout.EquipFromInventory( hp2, inv, Array.FindIndex( inv.Slots, s => s?.Item == gatItem ) );
ship.WorldRotation = Rotation.FromYaw( 200 );
int bolts0 = scene.GetAllComponents<SpaceBox.Projectile>().Count();
bot.Input = new SpaceBox.ShipInput { FireSecondary = true };
await Task.Delay( 800 );
r["4 gatling with no ammo: bolts"] = scene.GetAllComponents<SpaceBox.Projectile>().Count() - bolts0;
inv.Add( ammo, 50 );
await Task.Delay( 1200 );
bot.Input = new SpaceBox.ShipInput();
r["4 gatling with 50 rounds after 1.2 s: rounds left"] = inv.Count( ammo );

// tidy: back to the stranded starter state
bot.Destroy();
loadout.Unequip( hp, inv ); loadout.Unequip( hp2, inv ); loadout.UnloadFuel( inv );
inv.Clear(); inv.GiveStarterKit();
foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) ai.Enabled = true;
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return shot;
