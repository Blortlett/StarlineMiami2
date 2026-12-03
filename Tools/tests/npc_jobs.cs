// NPC jobs test (plan-npc-life-boarding M1): no aggro; police patrol the station; explorers roam; the spawner
// keeps the counts and refills losses; NPC airlocks are locked from outside. PLAY MODE (WalkableShip), via run_csharp.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var spawner = scene.GetAllComponents<SpaceBox.NpcSpawner>().FirstOrDefault();
if ( pilot?.HomeShip is null || spawner is null ) return "Need play mode with an NpcSpawner";
var r = new System.Collections.Generic.Dictionary<string, object>();
var station = scene.GetAllComponents<SpaceBox.PoliceStation>().First();
System.Collections.Generic.List<SpaceBox.NpcJob> Jobs<T>() where T : SpaceBox.NpcJob => scene.GetAllComponents<T>().Cast<SpaceBox.NpcJob>().ToList();
int Alive<T>() where T : SpaceBox.NpcJob => Jobs<T>().Count( j => !j.GetComponent<SpaceBox.Ship>().IsDead );

r["counts at start"] = new { Police = Alive<SpaceBox.PatrolJob>(), Explorers = Alive<SpaceBox.ExploreJob>() };
// (M2: miners carry a Mining Laser - a tool, not a gun - and fire it at rocks, so they're left out of the fire checks.)
r["only police are armed"] = scene.GetAllComponents<SpaceBox.AIPilot>().All( a => a.Ship.Weapons.All( w => w is SpaceBox.MiningLaser ) || a.GetComponent<SpaceBox.PatrolJob>() is not null );
r["nobody engaged"] = scene.GetAllComponents<SpaceBox.AIPilot>().All( a => a.EngageTarget is null );

// Fly the player near the station and sit there for 20 s with fuel: nobody may fire.
var ship = pilot.HomeShip;
pilot.TakeHelm( ship.GetComponentInChildren<SpaceBox.Helm>() );
SpaceBox.PlayerInventory.Local.Add( SpaceBox.Items.Fuel, 10 );
ship.GetComponent<SpaceBox.ShipLoadout>().LoadFuelFromInventory( SpaceBox.PlayerInventory.Local, Array.FindIndex( SpaceBox.PlayerInventory.Local.Slots, s => s?.Item == SpaceBox.Items.Fuel ) );
ship.WorldPosition = station.WorldPosition + new Vector3( 3000, 0, 0 );
ship.SetMotion( Vector3.Zero, 0 );
bool anyFired = false; float policeMax = 0, policeMin = float.MaxValue, explorerTravel = 0, policeSpeed = 0;
var startPos = scene.GetAllComponents<SpaceBox.ExploreJob>().ToDictionary( j => j, j => j.WorldPosition );
var orders = new System.Collections.Generic.HashSet<string>();
var t0 = Time.Now;
while ( Time.Now - t0 < 20f )
{
	foreach ( var a in scene.GetAllComponents<SpaceBox.AIPilot>() )
	{
		if ( a.GetComponent<SpaceBox.MineJob>() is null )
			anyFired |= a.Ship?.LastInput.FirePrimary == true || a.Ship?.LastInput.FireSecondary == true;
		orders.Add( $"{a.GameObject.Name}: {a.CurrentOrder}" );
	}
	foreach ( var p in scene.GetAllComponents<SpaceBox.PatrolJob>() )
	{
		float d = p.WorldPosition.WithZ( 0 ).Distance( station.WorldPosition.WithZ( 0 ) );
		policeMax = MathF.Max( policeMax, d ); policeMin = MathF.Min( policeMin, d );
		policeSpeed = MathF.Max( policeSpeed, p.GetComponent<SpaceBox.Ship>().Speed );
	}
	await Task.Delay( 100 );
}
foreach ( var kv in startPos ) if ( kv.Key.IsValid() ) explorerTravel = MathF.Max( explorerTravel, kv.Key.WorldPosition.Distance( kv.Value ) );
r["20 s near the station"] = new { anyFired, PoliceFromStation = $"{MathF.Round( policeMin )}..{MathF.Round( policeMax )}", station.PatrolRadius, PoliceTopSpeed = MathF.Round( policeSpeed ), ExplorerFurthestTravel = MathF.Round( explorerTravel ) };
r["orders seen"] = orders;

// Refill: destroy one explorer; the spawner replaces it after the (shortened) delay.
float oldDelay = spawner.RefillDelay;
spawner.RefillDelay = 2f;
var victim = Jobs<SpaceBox.ExploreJob>().First( j => !j.GetComponent<SpaceBox.Ship>().IsDead ).GetComponent<SpaceBox.Ship>();
victim.TakeDamage( 99999 );
await Task.Delay( 500 );
r["right after the kill"] = new { Explorers = Alive<SpaceBox.ExploreJob>(), VictimRespawns = victim.RespawnAfterDeath };
await Task.Delay( 3000 );
r["after refill delay"] = new { Explorers = Alive<SpaceBox.ExploreJob>(), WreckRemoved = !victim.IsValid() };
spawner.RefillDelay = oldDelay;

// Airlocks from outside: own ship and station yes, NPC ships no.
pilot.LeaveHelm();
await Task.Delay( 200 );
var ch = pilot.Character;
var home = ship.GetComponentInChildren<SpaceBox.Airlock>();
ch.PlaceAt( home.GameObject ); home.Interact( ch );
await Task.Delay( 200 );
var pol = Jobs<SpaceBox.PatrolJob>().First().GetComponentInChildren<SpaceBox.Airlock>();
var exp = Jobs<SpaceBox.ExploreJob>().First().GetComponentInChildren<SpaceBox.Airlock>();
var stationLock = station.GetComponentInChildren<SpaceBox.Airlock>();
r["airlocks usable on a spacewalk"] = new { ch.IsEva, Own = home.CanInteract( ch ), Station = stationLock.CanInteract( ch ), Police = pol.CanInteract( ch ), Explorer = exp.CanInteract( ch ) };
home.Interact( ch );
await Task.Delay( 200 );
r["back aboard"] = new { ch.IsEva, In = ch.Ship?.DisplayName };

Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return "done";
