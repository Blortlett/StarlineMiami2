// Station start test: spawn on foot in the plaza with no ship; an unclaimed, fitted ship in each dock; forward-only sprint;
// ride a horizontal elevator (locked in, carried to the far end); board an unclaimed ship from the dock airlock, take its
// helm to claim it; die on foot and wake up aboard it; hold a pistol / rifle (hold type + hand model).
// PLAY MODE (Station start), via run_csharp.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) { ai.Enabled = false; ai.Ship.WorldPosition = new Vector3( 0, 0, -200000 ); }

async Task Seconds( float s ) { var t0 = Time.Now; while ( Time.Now - t0 < s ) { cancellationToken.ThrowIfCancellationRequested(); await Task.Delay( 10 ); } }
Vector2 Flat( Vector3 v ) => new( v.x, v.y );

var station = pilot.StartStation;
var interior = station?.GetComponentInChildren<SpaceBox.ShipInterior>();
var spawn = interior?.SpawnPoint;

// 1) Spawn.
r["1 spawn"] = new { Station = station?.DisplayName, OnStation = ch.Ship == station, HasHomeShip = pilot.HomeShip.IsValid(),
	FromSpawn = spawn.IsValid() ? MathF.Round( Flat( ch.LocalPosition - interior.ToShipLocal( spawn ).Position ).Length ) : -1, spawn?.Name };

// 2) Unclaimed ships.
var unclaimed = scene.GetAllComponents<SpaceBox.UnclaimedShip>().Select( u => u.GetComponent<SpaceBox.Ship>() ).ToList();
var docks = station.GetComponentsInChildren<SpaceBox.DockZone>().ToList();
r["2 unclaimed"] = unclaimed.Select( s => new {
	s.DisplayName, Dock = docks.FirstOrDefault( d => d.Contains( s.WorldPosition ) )?.GameObject.Name,
	Fuel = s.GetComponent<SpaceBox.ShipLoadout>().FuelCount, Cap = s.GetComponent<SpaceBox.ShipLoadout>().FuelCapacity,
	Fit = string.Join( ",", s.GetComponent<SpaceBox.ShipLoadout>().Hardpoints.Select( h => $"{h.Group}:{h.Equipped?.DisplayName}" ) ) } ).ToList();

// 3) Sprint: forward (facing the way you move) vs strafing.
var cam = scene.Camera;
var screenUp = cam.WorldRotation.Up.WithZ( 0 ).Normal;
async Task<float> Speed( Vector2 move, bool sprint )
{
	ch.ScriptedSprint = sprint; ch.ScriptedMove = move;
	await Seconds( 0.3f );
	var a = ch.WorldPosition;
	ch.ScriptedAim = ch.WorldPosition + screenUp * 2000f;
	await Seconds( 0.5f );
	float v = (ch.WorldPosition - a).WithZ( 0 ).Length / 0.5f;
	ch.ScriptedMove = Vector2.Zero; ch.ScriptedSprint = null;
	await Seconds( 0.2f );
	return MathF.Round( v );
}
ch.ScriptedAim = ch.WorldPosition + screenUp * 2000f;
await Seconds( 0.2f );
r["3 sprint"] = new { Walk = await Speed( new Vector2( 0, 1 ), false ), SprintForward = await Speed( new Vector2( 0, 1 ), true ),
	SprintStrafe = await Speed( new Vector2( 1, 0 ), true ), SprintBack = await Speed( new Vector2( 0, -1 ), true ) };
ch.ScriptedAim = null;

// 4) Elevator: Dock 1 Lift A (parked at the hub). Step in, ride, try to walk out sideways and backwards on the way.
var lift = station.GetComponentsInChildren<SpaceBox.HorizontalElevator>().First( e => e.GameObject.Name == "Dock 1 Lift A" );
var liftBase = interior.ToShipLocal( lift.GameObject );
var fwd = liftBase.Rotation.Forward.WithZ( 0 ).Normal;
var startState = lift.State.ToString();
ch.LocalPosition = (liftBase.Position + fwd * (lift.CarPos + lift.CarLength * 0.5f)).WithZ( interior.FloorHeight );
await Seconds( 0.2f );
var prompt = ch.Focus?.GetPrompt( ch );
lift.Depart();
var t0 = Time.Now;
ch.ScriptedMove = new Vector2( 1, -1 );
while ( lift.State == SpaceBox.HorizontalElevator.CarState.Moving && Time.Now - t0 < 20 ) await Task.Delay( 20 );
float trip = Time.Now - t0;
ch.ScriptedMove = Vector2.Zero;
float along = Vector3.Dot( (ch.LocalPosition - liftBase.Position).WithZ( 0 ), fwd );
r["4 elevator"] = new { startState, prompt, End = lift.State.ToString(), Trip = MathF.Round( trip, 1 ), Aboard = lift.IsAboard( ch ),
	CharAlong = MathF.Round( along ), CarFrom = MathF.Round( lift.CarPos ), CarTo = MathF.Round( lift.CarPos + lift.CarLength ), lift.Length };
// Step out at the dock end and try to walk back into the empty lane... the car is here, so walk off forward a bit.
ch.ScriptedMove = new Vector2( 0, 0 );

// 5) Claim: from Dock 1's airlock (board the unclaimed ship), take its helm.
var dock1 = docks.First( d => d.GameObject.Name.StartsWith( "Dock 1" ) );
var dockLock = dock1.GetComponentInChildren<SpaceBox.Airlock>();
ch.MoveAboard( station, dockLock.GameObject );
await Seconds( 0.2f );
var boardPrompt = dockLock.GetPrompt( ch );
dockLock.Interact( ch );
await Seconds( 0.2f );
var claimed = ch.Ship;
var helm = claimed.GetComponentInChildren<SpaceBox.Helm>();
var helmPrompt = helm.GetPrompt( ch );
bool canHelm = helm.CanInteract( ch );
helm.Interact( ch );
await Seconds( 0.3f );
r["5 claim"] = new { boardPrompt, Aboard = claimed?.DisplayName, helmPrompt, canHelm, Home = pilot.HomeShip?.DisplayName, IsHome = pilot.HomeShip == claimed,
	StillUnclaimed = claimed.GetComponent<SpaceBox.UnclaimedShip>().IsValid(), Flying = pilot.Ship == claimed };
pilot.LeaveHelm();
await Seconds( 0.2f );

// 6) Die on foot at the station: respawn aboard the claimed ship (not the station), ship kept.
ch = pilot.Character;
ch.MoveAboard( station );
await Seconds( 0.2f );
ch.ApplyDamage( 1000f, null );   // CanBeDamaged: inside, only shots aboard... call Die directly if that's refused
if ( !pilot.IsDead ) pilot.Die( shipLost: false );
await Seconds( pilot.RespawnDelay + 0.6f );
r["6 respawn"] = new { Dead = pilot.IsDead, On = pilot.Character?.Ship?.DisplayName, OnHome = pilot.Character?.Ship == claimed, HomeKept = pilot.HomeShip == claimed };

// 7) Held guns.
ch = pilot.Character;
ch.MoveAboard( station );
inv.Clear();
var held = new System.Collections.Generic.List<object>();
foreach ( var gun in new[] { SpaceBox.Items.Pistol, SpaceBox.Items.Rifle } )
{
	inv.Clear(); inv.Add( gun, 1, preferHotbar: true ); inv.Add( SpaceBox.Items.SmallRounds, 20 ); inv.ActiveHotbar = 0;
	await Seconds( 0.4f );
	var anim = ch.GameObject.GetComponentInChildren<Sandbox.Citizen.CitizenAnimationHelper>();
	held.Add( new { gun.DisplayName, Hold = anim?.HoldType.ToString(), Model = ch.HeldModelObject.IsValid(), ModelAt = ch.HeldModelObject?.Parent?.Name } );
}
r["7 held"] = held;
return r;
