// Walkable-ship regression test. Run in PLAY MODE (walkable start mode) via:
//   sbox-cli --call run_csharp '{"path":"<abs path>/Tools/tests/walkable_ship.cs"}'
//
// Checks the risky bits of walking on a moving ship:
//  1. walls hold (character never closer to a wall than its radius) - standing still and while the
//     ship flies fast, spins, and rams an asteroid
//  2. no drift: with no input the character doesn't move relative to the ship, whatever the ship does
//  3. helm: take it (pilot possesses, cruise control off), leave it (stand point, cruise control on)
//  4. cruise control stops an abandoned ship
// NPCs are parked for the run so they don't interfere.

var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var ch = SpaceBox.PlayerCharacter.Local;
if ( pilot is null || ch is null ) return "Need play mode in walkable start mode";
var ship = pilot.HomeShip;
var interior = ch.Interior;

var ais = scene.GetAllComponents<SpaceBox.AIPilot>().ToList();
foreach ( var ai in ais ) { ai.Enabled = false; ai.Ship.WorldPosition = new Vector3( 0, 0, -200000 ); }

var results = new System.Collections.Generic.Dictionary<string, object>();

// Smallest gap between the character's circle and any wall (negative = overlapping).
float MinWallGap()
{
	var p = new Vector2( ch.LocalPosition.x, ch.LocalPosition.y );
	float best = float.MaxValue;
	foreach ( var w in interior.Walls )
	{
		var d = p - w.Center;
		float lx = Vector2.Dot( d, w.AxisX ), ly = Vector2.Dot( d, w.AxisY );
		float ox = lx - Math.Clamp( lx, -w.HalfX, w.HalfX ), oy = ly - Math.Clamp( ly, -w.HalfY, w.HalfY );
		float dist = MathF.Sqrt( ox * ox + oy * oy );
		if ( MathF.Abs( lx ) < w.HalfX && MathF.Abs( ly ) < w.HalfY ) dist = -1f;
		best = MathF.Min( best, dist - ch.Radius );
	}
	return best;
}

// Walk a pattern of directions for `seconds`, tracking the worst wall gap.
async Task<float> Walk( float seconds, Action perFrame = null )
{
	var dirs = new[] { new Vector2( 0, 1 ), new Vector2( 1, 0 ), new Vector2( 0, -1 ), new Vector2( -1, 0 ), new Vector2( 1, 1 ), new Vector2( -1, -1 ) };
	float worst = float.MaxValue;
	var t0 = Time.Now;
	while ( Time.Now - t0 < seconds )
	{
		int i = (int)((Time.Now - t0) / 1.8f) % dirs.Length;   // long legs: each one ends against a wall
		ch.ScriptedMove = dirs[i];
		perFrame?.Invoke();
		worst = MathF.Min( worst, MinWallGap() );
		await Task.Delay( 10 );
	}
	ch.ScriptedMove = Vector2.Zero;
	return worst;
}

// 1) Stationary ship.
ship.WorldPosition = Vector3.Zero; ship.WorldRotation = Rotation.Identity; ship.SetMotion( Vector3.Zero, 0 );
await Task.Delay( 200 );
results["1 walls, ship still: worst gap"] = MathF.Round( await Walk( 11f ), 2 );

// 2) Ship flying fast and spinning (forced every frame - cruise control would otherwise stop it).
results["2 walls, ship at 2600 u/s spinning 90 deg/s: worst gap"] = MathF.Round( await Walk( 11f, () =>
{
	ship.SetMotion( ship.Forward * 2600f, 90f );
} ), 2 );

// 3) No drift: no input for 1.5 s while the ship flies and spins.
ch.ScriptedMove = Vector2.Zero;
await Task.Delay( 100 );
var still = ch.LocalPosition;
var tn = Time.Now;
while ( Time.Now - tn < 1.5f ) { ship.SetMotion( ship.Forward * 2600f, -120f ); await Task.Delay( 10 ); }
results["3 drift relative to ship with no input (units)"] = MathF.Round( ch.LocalPosition.Distance( still ), 3 );

// 4) Ram the nearest asteroid while walking.
// Asteroids are static colliders now (no Rigidbody), so look them up by Mineable; take a big one.
var rock = scene.GetAllComponents<SpaceBox.Mineable>().Where( m => m.GetComponent<SphereCollider>() is SphereCollider c && c.Radius * m.WorldScale.x > 100f )
	.OrderBy( r => r.WorldPosition.Distance( ship.WorldPosition ) ).FirstOrDefault();
if ( rock is not null )
{
	var toRock = (rock.WorldPosition - ship.WorldPosition).WithZ( 0 );
	ship.WorldPosition = rock.WorldPosition.WithZ( 0 ) - toRock.Normal * 2500f;
	ship.WorldRotation = Rotation.LookAt( toRock );
	float yaw0 = ship.WorldRotation.Yaw();
	float speedBefore = 0f; bool hit = false;
	// Drive into it for the first second (cruise control would brake otherwise), then let physics play out.
	var tr = Time.Now;
	results["4 walls while ramming an asteroid: worst gap"] = MathF.Round( await Walk( 3.5f, () =>
	{
		if ( Time.Now - tr < 1.2f && !hit ) { ship.SetMotion( toRock.Normal * 2400f, 0 ); speedBefore = ship.Speed; }
		if ( ship.Velocity.Dot( toRock.Normal ) < 1500f ) hit = true;
	} ), 2 );
	results["4 hit the asteroid"] = hit;
	results["4 ship yaw change from impact (deg)"] = MathF.Round( MathF.Abs( MathX.DeltaDegrees( yaw0, ship.WorldRotation.Yaw() ) ), 1 );
}

// 5) Helm round trip. Move to open space first: the home ship spawns inside the starter asteroid ring
// (rocks 800-1,200 units out), and step 6's ~2,000-unit coast would ram one and read as an instant stop.
ship.WorldPosition = new Vector3( -8000, 0, 0 ); ship.WorldRotation = Rotation.Identity; ship.SetMotion( Vector3.Zero, 0 );
await Task.Delay( 100 );
var helm = ship.GetComponentInChildren<SpaceBox.Helm>();
ch.PlaceAt( helm.StandPoint );
await Task.Delay( 100 );
results["5 focus at stand point"] = ch.Focus?.Prompt ?? "none";
helm.Interact( ch );
await Task.Delay( 200 );
results["5 after Take helm"] = new { pilot.IsOnFoot, Flying = pilot.Ship == ship, ship.CruiseControl, BodyHidden = !ch.GameObject.Children.First( g => g.Name == "Body" ).Enabled };
pilot.LeaveHelm();
ship.SetMotion( ship.Forward * 2500f, 60f );
await Task.Delay( 100 );
var stand = interior.ToShipLocal( helm.StandPoint ).Position;
results["5 after Leave helm"] = new { pilot.IsOnFoot, Flying = pilot.Ship is not null, ship.CruiseControl, DistFromStandPoint = MathF.Round( ch.LocalPosition.WithZ( 0 ).Distance( stand.WithZ( 0 ) ), 1 ) };

// 6) Cruise control stops the abandoned ship.
var tc = Time.Now;
var curve = new System.Collections.Generic.List<string>();
while ( (ship.Speed > 5f || MathF.Abs( ship.YawRate ) > 1f) && Time.Now - tc < 10f )
{
	if ( curve.Count < 12 ) curve.Add( $"{Time.Now - tc:0.00}s {ship.Speed:0}u/s {ship.YawRate:0}deg/s" );
	await Task.Delay( 150 );
}
results["6 braking curve"] = curve;
results["6 cruise control: seconds to stop from 2500 u/s + 60 deg/s"] = MathF.Round( Time.Now - tc, 2 );

foreach ( var ai in ais ) ai.Enabled = true;
ch.ScriptedMove = null;
return results;
