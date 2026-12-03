// M6: crimes near the station -> Wanted -> police chase and fire; far away -> unseen; expiry; miners flee and come back;
// attacking police anywhere; knocked out -> still Wanted; home ship destroyed -> Wanted cleared. Plus the admin Rock key.
// PLAY MODE (WalkableShip), via run_csharp.
// Departures from the plan's sketch:
//  - the user's rule: Wanted clears ONLY when the home ship is destroyed (fresh start), so the sketch's `pilot.Die()` step
//    is "home ship destroyed -> cleared", and there's a "knocked out aboard a miner -> still Wanted" step before it;
//  - extra steps: the admin Rock key's handler (called directly), a miner that can't be boarded while fleeing and resumes
//    after a (shortened) flee, an NPC on foot near / far from the station, the home ship actually taking police fire;
//  - the home ship parks across the station from the miner (-5000, not +5000: a Prospector fleeing from 1,000 units away
//    shoves a parked Fighter clear out of police range);
//  - the home ship's hull is topped up after the police pursuit so the knock-out step has a home to wake up in;
//  - results are returned as well as logged.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var wanted = pilot?.GetComponent<SpaceBox.Wanted>();
var inv = SpaceBox.PlayerInventory.Local;
if ( wanted is null || pilot.Character is null ) return "Need play mode (and a PlayerPilot with Wanted)";
var r = new System.Collections.Generic.Dictionary<string, object>();
if ( pilot.Ship.IsValid() ) pilot.LeaveHelm();
string J( object o ) => System.Text.Json.JsonSerializer.Serialize( o );

// Admin key (numpad 5, editor only): fills the bag with Rock up to 500.
inv.Clear();
int gave = pilot.GiveAdminRock();
int gaveFull = 0;
for ( int i = 0; i < 20 && inv.SpaceFor( SpaceBox.Items.Rock ) > 0; i++ ) gaveFull += pilot.GiveAdminRock();
int gaveNone = pilot.GiveAdminRock();
r["admin rock"] = new { Key = SpaceBox.PlayerPilot.AdminRockKey, Game.IsEditor, Gave = gave, Capacity = inv.Capacity( SpaceBox.Items.Rock ), GaveWhenFull = gaveNone, RockFull = inv.Count( SpaceBox.Items.Rock ) };
inv.Clear(); inv.GiveStarterKit();

var station = scene.GetAllComponents<SpaceBox.PoliceStation>().First();
var hullR = station.GetComponent<SpaceBox.Ship>()?.Radius ?? 0f;   // "near the station" = this far outside its hull
var ship = pilot.HomeShip;
SpaceBox.MineJob miner = null; var t0 = Time.Now;
while ( Time.Now - t0 < 20f && (miner = scene.GetAllComponents<SpaceBox.MineJob>().FirstOrDefault()) is null ) await Task.Delay( 200 );
if ( miner is null ) return "No miner spawned in 20 s";
var mship = miner.GetComponent<SpaceBox.Ship>();
var board = miner.GetComponent<SpaceBox.Boardable>();
wanted.Clear();

// Far from the station: shooting a miner is unseen, but it flees (and can't be boarded while it does).
mship.WorldPosition = station.WorldPosition + new Vector3( station.PoliceRange + 8000, 0, 0 );
mship.ApplyDamage( 5, mship.WorldPosition, ship.GameObject ); await Task.Delay( 500 );
r["crime far away"] = new { wanted.IsWanted, MinerState = miner.State.ToString(), Boardable = board?.CanBoard };   // false, Fleeing, false

// The flee ends (shortened to 2 s) and it goes back to work.
var fleeTime = miner.FleeTime; miner.FleeTime = 2f; miner.Scare( ship.GameObject );
await Task.Delay( 3000 );
r["miner resumes"] = new { MinerState = miner.State.ToString() };   // Travelling / Mining / Searching
miner.FleeTime = fleeTime;

// An NPC on foot: far away unseen, near the station a crime.
var farNpc = SpaceBox.NpcCharacter.SpawnInSpace( scene, station.WorldPosition + new Vector3( 0, station.PoliceRange + 5000, 0 ) );
farNpc.ApplyDamage( 5, ship.GameObject ); await Task.Delay( 100 );
bool farNpcWanted = wanted.IsWanted;
var nearNpc = SpaceBox.NpcCharacter.SpawnInSpace( scene, station.WorldPosition + new Vector3( 0, hullR + 4000, 0 ) );
nearNpc.ApplyDamage( 5, pilot.Character.GameObject ); await Task.Delay( 100 );
r["npc on foot"] = new { FarHurt = farNpc.Health < farNpc.MaxHealth, FarWanted = farNpcWanted, NearHurt = nearNpc.Health < nearNpc.MaxHealth, NearWanted = wanted.IsWanted };   // true, false, true, true
farNpc.GameObject.Destroy(); nearNpc.GameObject.Destroy();
wanted.Clear();

// Near the station: Wanted, and police switch to pursuit and fire.
var patrols = scene.GetAllComponents<SpaceBox.PatrolJob>().ToList();
r["police before"] = new { Count = patrols.Count, States = patrols.Select( p => p.State.ToString() ).ToList() };
mship.WorldPosition = station.WorldPosition + new Vector3( hullR + 4000, 0, 0 );
ship.WorldPosition = station.WorldPosition + new Vector3( -(hullR + 5000), 0, 0 ); ship.SetMotion( Vector3.Zero, 0 );   // across the station from the miner, so it doesn't shove us when it flees
mship.ApplyDamage( 5, mship.WorldPosition, ship.GameObject ); await Task.Delay( 300 );
r["crime near station"] = new { wanted.IsWanted, Seconds = MathF.Round( wanted.WantedFor ) };   // true, 180
float hp0 = ship.Hull + ship.Shield;
bool policeFired = false; t0 = Time.Now; float closest = float.MaxValue;
while ( Time.Now - t0 < 15f )
{
	foreach ( var p in scene.GetAllComponents<SpaceBox.PatrolJob>() )
	{
		policeFired |= p.GetComponent<SpaceBox.Ship>().LastInput.FirePrimary;
		closest = MathF.Min( closest, p.WorldPosition.Distance( ship.WorldPosition ) );
	}
	await Task.Delay( 100 );
}
r["police response"] = new { policeFired, Closest = MathF.Round( closest ), States = scene.GetAllComponents<SpaceBox.PatrolJob>().Select( p => p.State.ToString() ).ToList(), HomeShipDamage = MathF.Round( hp0 - ship.Hull - ship.Shield ), HomeShipDead = ship.IsDead, ShipFromStation = MathF.Round( ship.WorldPosition.Distance( station.WorldPosition ) ), PlayerFromStation = MathF.Round( wanted.PlayerPosition?.Distance( station.WorldPosition ) ?? -1 ), wanted.IsWanted, Char = pilot.Character?.Ship?.GameObject.Name, Eva = pilot.Character?.IsEva };
ship.Hull = ship.MaxHull; ship.Shield = ship.MaxShield;

// Expiry (shortened): police return to patrol.
wanted.WantedFor = 1f; await Task.Delay( 2000 );
r["after expiry"] = new { wanted.IsWanted, States = scene.GetAllComponents<SpaceBox.PatrolJob>().Select( p => p.State.ToString() ).ToList(), Firing = scene.GetAllComponents<SpaceBox.PatrolJob>().Any( p => p.GetComponent<SpaceBox.Ship>().LastInput.FirePrimary ) };

// Attacking police anywhere (here: far outside police range): Wanted.
var cop = scene.GetAllComponents<SpaceBox.PatrolJob>().First().GetComponent<SpaceBox.Ship>();
var copHome = cop.WorldPosition;
cop.WorldPosition = station.WorldPosition + new Vector3( 0, -(station.PoliceRange + 20000), 0 );
cop.ApplyDamage( 1, cop.WorldPosition, ship.GameObject ); await Task.Delay( 200 );
r["hit police far away"] = wanted.IsWanted;   // true
cop.WorldPosition = copHome;
ship.WorldPosition = station.WorldPosition + new Vector3( 0, station.PoliceRange + 30000, 0 );   // out of police range: no pursuit while we test the rest

// Knocked out aboard a miner: still Wanted (you lost your pockets, not your ship).
var m2 = scene.GetAllComponents<SpaceBox.MineJob>().FirstOrDefault( j => j.GetComponentInChildren<SpaceBox.NpcCharacter>( true ) is SpaceBox.NpcCharacter c && !c.IsDead );
if ( m2 is not null )
{
	var c2 = m2.GetComponentInChildren<SpaceBox.NpcCharacter>( true );
	var ch = pilot.Character;
	ch.TeleportAboard( m2.GetComponent<SpaceBox.Ship>() ); await Task.Delay( 500 );
	ch.ApplyDamage( 999, attacker: c2.GameObject ); await Task.Delay( 800 );
	r["knocked out"] = new { pilot.IsDead, InOwnShip = pilot.Character?.Ship == pilot.HomeShip, wanted.IsWanted, Seconds = MathF.Round( wanted.WantedFor ) };   // false, true, true, ~178
}
else r["knocked out"] = "no miner with a captain";

// Home ship destroyed: you start over in a new ship, Wanted cleared.
ship.TakeDamage( 99999 ); await Task.Delay( 300 );
r["home ship destroyed"] = new { pilot.IsDead, wanted.IsWanted, Seconds = wanted.WantedFor };   // true, false, 0
await Task.Delay( (int)(pilot.RespawnDelay * 1000) + 1000 );
r["respawned"] = new { pilot.IsDead, NewShip = pilot.HomeShip.IsValid() && pilot.HomeShip != ship, wanted.IsWanted };   // false, true, false

var text = string.Join( "\n", r.Select( kv => $"{kv.Key}: {J( kv.Value )}" ) );
Log.Info( text );
return text;
