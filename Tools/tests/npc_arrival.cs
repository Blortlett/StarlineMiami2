// NPC arrival test: NPCs hidden at start, nothing happens until the player powers up (helm + fuel),
// then they arrive after the delay (shortened here). PLAY MODE (WalkableShip), via run_csharp.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var arrival = scene.GetAllComponents<SpaceBox.NpcArrival>().FirstOrDefault();
if ( pilot?.HomeShip is null || arrival is null ) return "Need play mode with NpcArrival on the Game Manager";
var r = new System.Collections.Generic.Dictionary<string, object>();
int ActiveNpcs() => scene.GetAllComponents<SpaceBox.AIPilot>().Count();   // only enabled ones are found

r["at start"] = new { ActiveNpcs = ActiveNpcs(), arrival.PoweredUp };
await Task.Delay( 3000 );
r["3 s later, not powered up"] = new { ActiveNpcs = ActiveNpcs(), arrival.PoweredUp };

// Take the helm with an empty tank: not powered up yet
arrival.Delay = 2f;
var ship = pilot.HomeShip;
var helm = ship.GetComponentInChildren<SpaceBox.Helm>();
pilot.TakeHelm( helm );
await Task.Delay( 500 );
r["at helm, empty tank"] = new { ship.OutOfFuel, arrival.PoweredUp };

// Fuel it: that's the power-up
var inv = SpaceBox.PlayerInventory.Local;
var loadout = ship.GetComponent<SpaceBox.ShipLoadout>();
inv.Add( SpaceBox.Items.Fuel, 5 );
loadout.LoadFuelFromInventory( inv, Array.FindIndex( inv.Slots, s => s?.Item == SpaceBox.Items.Fuel ) );
await Task.Delay( 300 );
r["fuelled at helm"] = new { arrival.PoweredUp, ArrivesIn = MathF.Round( arrival.ArrivesIn, 1 ), ActiveNpcs = ActiveNpcs() };
await Task.Delay( 2500 );
var npcs = scene.GetAllComponents<SpaceBox.AIPilot>().ToList();
r["after the delay"] = new { arrival.Arrived, ActiveNpcs = npcs.Count, Distances = npcs.Select( a => MathF.Round( a.WorldPosition.WithZ( 0 ).Distance( ship.WorldPosition.WithZ( 0 ) ) ) ) };

// After arriving they must actually fly: piloted by their AI, moving, closing in, and firing at some point.
var ais = scene.GetAllComponents<SpaceBox.AIPilot>().ToList();
var startDist = ais.ToDictionary( a => a, a => a.WorldPosition.WithZ( 0 ).Distance( ship.WorldPosition.WithZ( 0 ) ) );
var fired = new System.Collections.Generic.HashSet<string>();
float maxSpeed = 0;
int maxBolts = 0; // trigger pulled isn't enough: the guns must actually be collected and shooting
var t0 = Time.Now;
while ( Time.Now - t0 < 12f )
{
	foreach ( var a in ais )
	{
		if ( a.Ship?.LastInput.FirePrimary == true ) fired.Add( a.GameObject.Name );
		maxSpeed = MathF.Max( maxSpeed, a.Ship?.Speed ?? 0 );
	}
	maxBolts = Math.Max( maxBolts, pilot.Scene.GetAllComponents<SpaceBox.Projectile>().Count() );
	await Task.Delay( 50 );
}
r["12 s after arriving"] = ais.Select( a => new
{
	a.GameObject.Name,
	PilotedByAi = a.Ship?.Pilot == a,
	a.Ship.CruiseControl,
	DistanceStart = MathF.Round( startDist[a] ),
	DistanceNow = MathF.Round( a.WorldPosition.WithZ( 0 ).Distance( ship.WorldPosition.WithZ( 0 ) ) ),
	Fired = fired.Contains( a.GameObject.Name ),
	Weapons = a.Ship?.Weapons.Count ?? 0,
} ).ToList();
r["most bolts in flight (player isn't firing)"] = maxBolts;
r["fastest NPC speed seen"] = MathF.Round( maxSpeed );

pilot.LeaveHelm();
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return "done";
