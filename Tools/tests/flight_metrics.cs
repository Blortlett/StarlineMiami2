// Flight-feel regression test. Run in PLAY MODE with the Game Manager set to FlightSandbox, via:
//   sbox-cli --call run_csharp '{"path":"<abs path>/Tools/tests/flight_metrics.cs"}'
//
// Flies every player ship prefab with exact scripted inputs and reports how it moves in
// scale-free terms: ship-lengths (L) and screen-heights (S, visible height at the flight plane).
// Those are what "feel" is in a top-down game, so the numbers should stay the same when the
// world is rescaled. NPCs and asteroids are parked/disabled for the run so nothing interferes.

var scene = Game.ActiveScene;
var player = SpaceBox.PlayerPilot.Local;
if ( player is null ) return "Not in play mode (no local player)";

var ais = scene.GetAllComponents<SpaceBox.AIPilot>().ToList();
foreach ( var ai in ais )
{
	ai.Enabled = false;
	ai.Ship.WorldPosition = new Vector3( 0, 0, -100000 );
}
foreach ( var c in scene.GetAllComponents<Collider>().ToList() )
	if ( c.GetComponentInParent<SpaceBox.Ship>() is null ) c.Enabled = false; // asteroids etc.

var cam = scene.Camera;
var results = new System.Collections.Generic.List<object>();

async Task Ticks( float seconds )
{
	var t0 = Time.Now;
	while ( Time.Now - t0 < seconds ) await Task.Delay( 10 );
}

for ( int index = 0; index < player.ShipPrefabs.Count; index++ )
{
	cancellationToken.ThrowIfCancellationRequested();
	player.SwapToShip( index );
	await Task.Delay( 200 );
	var ship = player.Ship;

	var bot = ship.GameObject.Components.Create<SpaceBox.ScriptedPilot>();
	bot.Possess( ship );
	ship.Mode = SpaceBox.FlightMode.Strafe;
	ship.FlightAssist = true;

	ship.WorldPosition = Vector3.Zero;
	ship.WorldRotation = Rotation.Identity;
	ship.SetMotion( Vector3.Zero, 0 );
	var ahead = new Vector3( 1_000_000, 0, 0 );
	bot.Input = new SpaceBox.ShipInput { AimPoint = ahead };
	await Ticks( 0.5f );

	float L = ship.GetComponent<BoxCollider>().Scale.x;
	float camHeight = cam.WorldPosition.z - ship.WorldPosition.z;
	float S = 2f * camHeight * MathF.Tan( (cam.FieldOfView * 0.5f).DegreeToRadian() );

	// 1) Full throttle from rest for 1.5 s.
	var p0 = ship.WorldPosition;
	bot.Input = new SpaceBox.ShipInput { AimPoint = ahead, Throttle = 1 };
	await Ticks( 0.75f );
	float v075 = ship.Speed;
	await Ticks( 0.75f );
	float v150 = ship.Speed;
	float d150 = ship.WorldPosition.Distance( p0 );

	// 2) Hard 180: aim behind while still at speed, time until within 10 degrees.
	bot.Input = new SpaceBox.ShipInput { AimPoint = ship.WorldPosition - new Vector3( 1_000_000, 0, 0 ) };
	var tTurn = Time.Now;
	while ( MathF.Abs( MathX.DeltaDegrees( ship.WorldRotation.Angles().yaw, 180f ) ) > 10f && Time.Now - tTurn < 5f )
		await Task.Delay( 10 );
	float turn180 = Time.Now - tTurn;

	// 3) Assist kills the sideways drift left over after the turn: how far did we slide meanwhile?
	await Ticks( 1.0f );
	float driftLeft = MathF.Abs( ship.Velocity.Dot( ship.Right ) );

	// 4) Brake from full speed with S.
	ship.WorldRotation = Rotation.Identity;
	ship.SetMotion( new Vector3( ship.MaxSpeed, 0, 0 ), 0 );
	var pb = ship.WorldPosition;
	bot.Input = new SpaceBox.ShipInput { AimPoint = ahead, Throttle = -1 };
	var tb = Time.Now;
	while ( ship.Velocity.x > 5f && Time.Now - tb < 6f ) await Task.Delay( 10 );
	float brakeTime = Time.Now - tb;
	float brakeDist = ship.WorldPosition.Distance( pb );

	bot.Destroy();
	player.Possess( ship );

	results.Add( new
	{
		Ship = ship.DisplayName,
		LengthUnits = (int)L,
		ScreenHeightUnits = (int)S,
		Speed075_LperSec = MathF.Round( v075 / L, 2 ),
		Speed150_SperSec = MathF.Round( v150 / S, 3 ),
		Dist150_L = MathF.Round( d150 / L, 2 ),
		Turn180_sec = MathF.Round( turn180, 2 ),
		DriftAfter1s_LperSec = MathF.Round( driftLeft / L, 3 ),
		Brake_sec = MathF.Round( brakeTime, 2 ),
		Brake_L = MathF.Round( brakeDist / L, 2 ),
		Brake_S = MathF.Round( brakeDist / S, 3 ),
	} );
}

player.SwapToShip( 1 );
foreach ( var ai in ais ) ai.Enabled = true;
return results;
