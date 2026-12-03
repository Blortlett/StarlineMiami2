// Miner cargo test (plan-npc-life-boarding M2): miners mine asteroids into their ShipCargo; a full hold stays
// capped (beam on, nothing added); a destroyed miner drops 60% of its hold; the CargoLoss rule itself.
// PLAY MODE (WalkableShip), via run_csharp. Give the miners ~10 s after play_start to spawn.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var miners = scene.GetAllComponents<SpaceBox.MineJob>().Where( j => !j.GetComponent<SpaceBox.Ship>().IsDead ).ToList();
if ( pilot is null || miners.Count == 0 ) return "Need play mode with miners spawned";
var r = new System.Collections.Generic.Dictionary<string, object>();
r["miners alive"] = miners.Count;   // 3

// Watch the miner that's closest to an asteroid (soonest to start).
var m = miners.OrderBy( j => j.State == SpaceBox.MineJob.States.Mining ? 0 : 1 ).First();
var cargo = m.GetComponent<SpaceBox.ShipCargo>();
var ship = m.GetComponent<SpaceBox.Ship>();
var laser = ship.Weapons.OfType<SpaceBox.MiningLaser>().FirstOrDefault();
int Rock() => cargo.Count( SpaceBox.Items.Rock );
r["miner"] = new { m.GameObject.Name, Slots = cargo.Slots.Length, Laser = laser is not null, LaserGroup = laser?.Group.ToString() };

// 1) It reaches an asteroid, stops, and mines into its hold.
var t0 = Time.Now; int rock0 = Rock();
while ( Time.Now - t0 < 40f && Rock() == rock0 ) await Task.Delay( 200 );
r["started mining"] = new { Seconds = MathF.Round( Time.Now - t0 ), State = m.State.ToString(), Speed = MathF.Round( ship.Speed ), Rock = Rock(), ToRock = m.Target.IsValid() ? MathF.Round( ship.WorldPosition.Distance( m.Target.WorldPosition ) ) : -1 };
int rockA = Rock(); float maxSpeed = 0; var ta = Time.Now;
while ( Time.Now - ta < 5f ) { maxSpeed = MathF.Max( maxSpeed, ship.Speed ); await Task.Delay( 100 ); }
// ~4 Rock/s (fewer if the rock ran out and it moved on), speed ~0
r["5 s later"] = new { Rock = Rock(), PerSecond = MathF.Round( (Rock() - rockA) / (Time.Now - ta), 1 ), MaxSpeed = MathF.Round( maxSpeed ), State = m.State.ToString(), Beam = laser?.BeamOn };

// 2) Fill the hold: it stays put with the beam on, hold unchanged.
var target = m.Target;
cargo.Clear(); cargo.Add( SpaceBox.Items.Rock, cargo.Capacity( SpaceBox.Items.Rock ) );
int full = Rock(); int rockLeft = target.IsValid() ? target.Remaining : -1;
maxSpeed = 0; bool beamAlways = true; var tf = Time.Now;
while ( Time.Now - tf < 3f ) { maxSpeed = MathF.Max( maxSpeed, ship.Speed ); beamAlways &= laser?.BeamOn == true; await Task.Delay( 100 ); }
r["hold full"] = new { Full = !cargo.CanAdd( SpaceBox.Items.Rock, 1 ), m.HoldFull, Rock = Rock(), Unchanged = Rock() == full, AsteroidUnchanged = target.IsValid() && target.Remaining == rockLeft, State = m.State.ToString(), BeamOnThroughout = beamAlways, MaxSpeed = MathF.Round( maxSpeed ) };

// 3) Destroy it with a known hold: 100 Rock + 1 Metal -> 60 Rock (+ the Metal 60% of the time) as pickups.
cargo.Clear(); cargo.Add( SpaceBox.Items.Rock, 50 ); cargo.Add( SpaceBox.Items.Rock, 50 ); cargo.Add( SpaceBox.Items.Metal, 1 );
var before = scene.GetAllComponents<SpaceBox.Pickup>().ToHashSet();
var at = ship.WorldPosition;
ship.TakeDamage( 99999 );
await Task.Delay( 300 );
var drops = scene.GetAllComponents<SpaceBox.Pickup>().Where( p => !before.Contains( p ) && p.WorldPosition.Distance( at ) < 1500 ).ToList();
r["destroyed miner drops"] = new { ship.IsDead, Rock = drops.Where( p => p.Item == SpaceBox.Items.Rock ).Sum( p => p.Count ), Metal = drops.Where( p => p.Item == SpaceBox.Items.Metal ).Sum( p => p.Count ), HoldAfter = cargo.TotalCount };   // 60, 0 or 1, 0

// 4) The rule itself, deterministic.
var stacks = new System.Collections.Generic.List<SpaceBox.ItemStack> { new( SpaceBox.Items.Rock, 50 ), new( SpaceBox.Items.Metal, 7 ) };
var kept = SpaceBox.CargoLoss.Apply( stacks, 0.4f, seed: 1 );
r["CargoLoss 50 Rock, 7 Metal"] = kept.Select( s => $"{s.Item.DisplayName} {s.Count}" );   // Rock 30, Metal 4
int singles = 0;
for ( int i = 0; i < 1000; i++ ) singles += SpaceBox.CargoLoss.Apply( new[] { new SpaceBox.ItemStack( SpaceBox.Items.Metal, 1 ) }, 0.4f, seed: i ).Sum( s => s.Count );
r["single item survives (of 1000)"] = singles;   // ~600

Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) );
