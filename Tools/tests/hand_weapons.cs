// M4: craft guns + rounds, shoot an NPC dummy inside (walls block) and on EVA; ammo used; ships unhurt.
// PLAY MODE (WalkableShip), ~12 s after play_start. Results go to the log (Log.Info); returns "done".
// Expect:
//  - the three crafts succeed: Pistol 1, Rifle 1, Rounds 30;
//  - pistol, clear shot: Clear true; 3 shots in 0.9 s (scripted use clicks as fast as the gun allows),
//    dummy 60 -> 15, Rounds 27;
//  - behind a wall: Placed true, Clipped true, dummy still 60 (rounds are used, nothing lands). The Fighter is one open
//    room, so the dummy stands just past a hull wall (see NpcCharacter.PlaceBehindWallFrom);
//  - killed: IsDead true, drops Pistol and Small Rounds as pickups inside our ship;
//  - no ammo: FiredWhileEmpty 0, hull unchanged;
//  - rifle on EVA: the dummy takes 10 per hit (automatic, ~6 shots in 0.6 s), ship hull unchanged;
//  - hull between (Gap < Range): every shot Blocked, dummy unhurt, hull unchanged; back inside at the end.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) { ai.Enabled = false; ai.Ship.WorldPosition = new Vector3( 0, 0, -200000 ); }
var ship = pilot.HomeShip; var interior = ship.GetComponentInChildren<SpaceBox.ShipInterior>();
if ( !ch.IsOnFoot ) pilot.LeaveHelm();

// Craft: Pistol, Rifle, Small Rounds from Metal.
inv.Clear(); inv.GiveStarterKit(); inv.Add( SpaceBox.Items.Metal, 40 );
foreach ( var id in new[] { "craft_pistol", "craft_rifle", "craft_small_rounds" } )
	r[$"craft {id}"] = SpaceBox.Recipes.Get( id ).TryCraft( inv );
r["have"] = new { Pistol = inv.Count( SpaceBox.Items.Pistol ), Rifle = inv.Count( SpaceBox.Items.Rifle ), Rounds = inv.Count( SpaceBox.Items.SmallRounds ), MetalLeft = inv.Count( SpaceBox.Items.Metal ) };

// Dummy NPC in our own ship, in clear line of sight.
var dummy = SpaceBox.NpcCharacter.Spawn( interior, interior.SpawnPoint.LocalPosition + new Vector3( 200, 0, 0 ) );
await Task.Delay( 100 );
inv.ActiveHotbar = Array.FindIndex( inv.Slots, s => s?.Item == SpaceBox.Items.Pistol );
int shots0 = ch.ShotsFired;
ch.ScriptedAim = dummy.WorldPosition; ch.ScriptedUse = true;
await Task.Delay( 900 ); ch.ScriptedUse = false;               // 3 semi-auto shots (0, 0.35, 0.7 s): 45 of its 60
r["pistol, clear shot"] = new { Clear = !interior.ClipSegment( ch.LocalPosition, dummy.LocalPosition ).Hit, Shots = ch.ShotsFired - shots0, dummy.MaxHealth, dummy.Health, Rounds = inv.Count( SpaceBox.Items.SmallRounds ) };

// Behind a wall: shots are clipped, dummy unhurt.
dummy.Health = dummy.MaxHealth;
bool placed = dummy.PlaceBehindWallFrom( ch );                 // test helper: picks a point with a wall between
await Task.Delay( 100 );
shots0 = ch.ShotsFired;
ch.ScriptedAim = dummy.WorldPosition; ch.ScriptedUse = true;
await Task.Delay( 1100 ); ch.ScriptedUse = false;
r["behind a wall"] = new { Placed = placed, Distance = MathF.Round( ch.LocalPosition.WithZ( 0 ).Distance( dummy.LocalPosition.WithZ( 0 ) ) ), Shots = ch.ShotsFired - shots0, dummy.Health, Clipped = interior.ClipSegment( ch.LocalPosition, dummy.LocalPosition ).Hit };

// The damage rule: inside, only hand weapons fired aboard the same ship.
float hp = dummy.Health;
dummy.ApplyDamage( 10, attacker: null ); dummy.ApplyDamage( 10, attacker: ship.GameObject ); await Task.Delay( 100 );
r["inside: ship / unknown damage ignored"] = dummy.Health == hp;

// Kill it: drops its gun and rounds as interior pickups.
dummy.ApplyDamage( 999, attacker: ch.GameObject ); await Task.Delay( 300 );
r["dummy killed"] = new { dummy.IsDead, Drops = ship.GetComponentsInChildren<SpaceBox.Pickup>().Select( p => $"{p.Item.DisplayName} x{p.Count}" ) };

// Out of ammo: clicks empty.
inv.Remove( SpaceBox.Items.SmallRounds, inv.Count( SpaceBox.Items.SmallRounds ) );
var hullBefore = ship.Hull;
shots0 = ch.ShotsFired;
ch.ScriptedAim = ship.WorldPosition + ship.WorldRotation.Forward * 300f; ch.ScriptedUse = true; await Task.Delay( 500 ); ch.ScriptedUse = false;
r["no ammo"] = new { FiredWhileEmpty = ch.ShotsFired - shots0, HullUnchanged = ship.Hull == hullBefore };

// EVA: rifle at a spacewalking dummy, out away from our hull; ship hulls never take damage.
inv.Add( SpaceBox.Items.SmallRounds, 30 );
inv.ActiveHotbar = Array.FindIndex( inv.Slots, s => s?.Item == SpaceBox.Items.Rifle );
var airlock = ship.GetComponentInChildren<SpaceBox.Airlock>();
ch.PlaceAt( airlock.GameObject ); airlock.Interact( ch ); await Task.Delay( 100 );
var outward = (ch.WorldPosition - ship.WorldPosition).WithZ( 0 ).Normal;
var evaDummy = SpaceBox.NpcCharacter.SpawnInSpace( scene, ch.WorldPosition + outward * 400f );
shots0 = ch.ShotsFired; int rounds0 = inv.Count( SpaceBox.Items.SmallRounds );
ch.ScriptedAim = evaDummy.WorldPosition; ch.ScriptedUse = true; await Task.Delay( 600 ); ch.ScriptedUse = false;
r["rifle on EVA"] = new { IsEva = ch.IsEva, Shots = ch.ShotsFired - shots0, RoundsUsed = rounds0 - inv.Count( SpaceBox.Items.SmallRounds ), evaDummy.Health, ShipHull = ship.Hull == hullBefore };

// EVA, blocked: our own hull between us and the dummy stops the shot (the same scene trace stops asteroids).
evaDummy.Health = evaDummy.MaxHealth;
evaDummy.WorldPosition = (ship.WorldPosition - outward * (ship.Radius + 120f)).WithZ( ch.WorldPosition.z );
await Task.Delay( 100 );
var blocked = new System.Collections.Generic.List<bool>();
for ( int i = 0; i < 5; i++ ) blocked.Add( SpaceBox.HandWeapon.Fire( ch, SpaceBox.Items.Rifle, evaDummy.WorldPosition ).Blocked );
await Task.Delay( 100 );
r["rifle on EVA, hull between"] = new { Gap = MathF.Round( ch.WorldPosition.Distance( evaDummy.WorldPosition ) ), SpaceBox.Items.Rifle.Range, Blocked = blocked, evaDummy.Health, ShipHull = ship.Hull == hullBefore };

ch.WorldPosition = airlock.OutsidePoint; await Task.Delay( 100 );
airlock.Interact( ch ); ch.ScriptedAim = null;
r["back inside"] = !ch.IsEva;
evaDummy.GameObject.Destroy();
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return "done";
