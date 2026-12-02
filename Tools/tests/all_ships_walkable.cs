// Every player ship is walkable: run in PLAY MODE (WalkableShip mode) via sbox-cli run_csharp.
// For each ship prefab: swap the home ship to it (number-key path), then check spawn/stand points are
// clear of walls, walk the interior hard (ship still, then flying fast and spinning) without passing
// through a wall, and do a helm round trip. Finally checks that swapping while flying keeps you at a helm.

var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
if ( pilot is null || !pilot.WalkableMode ) return "Need play mode in WalkableShip mode";

var ais = scene.GetAllComponents<SpaceBox.AIPilot>().ToList();
foreach ( var ai in ais ) { ai.Enabled = false; ai.Ship.WorldPosition = new Vector3( 0, 0, -200000 ); }
foreach ( var c in scene.GetAllComponents<Collider>().ToList() )
	if ( c.GetComponentInParent<SpaceBox.Ship>() is null ) c.Enabled = false; // no asteroids in the way

float Gap( SpaceBox.PlayerCharacter ch )
{
	var p = new Vector2( ch.LocalPosition.x, ch.LocalPosition.y );
	float best = float.MaxValue;
	foreach ( var w in ch.Interior.Walls )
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

var rows = new System.Collections.Generic.List<object>();
for ( int i = 0; i < pilot.ShipPrefabs.Count; i++ )
{
	cancellationToken.ThrowIfCancellationRequested();
	if ( pilot.Ship is not null ) pilot.LeaveHelm();
	pilot.SwapHomeShip( i );
	await Task.Delay( 300 );
	var ship = pilot.HomeShip;
	var ch = pilot.Character;
	ship.WorldPosition = Vector3.Zero; ship.WorldRotation = Rotation.Identity; ship.SetMotion( Vector3.Zero, 0 );

	float spawnGap = Gap( ch );
	var helm = ship.GetComponentInChildren<SpaceBox.Helm>();
	ch.PlaceAt( helm.StandPoint );
	float standGap = Gap( ch );
	var bounds = ch.Interior.Walls.Aggregate( (min: float.MaxValue, max: float.MinValue ), ( a, w ) => (MathF.Min( a.min, w.Center.x ), MathF.Max( a.max, w.Center.x )) );

	// Walk: long legs in 8 directions so every wall gets hit. First 8 s still, then 6 s flying + spinning.
	var dirs = new[] { new Vector2( 0, 1 ), new Vector2( 1, 0 ), new Vector2( 0, -1 ), new Vector2( -1, 0 ), new Vector2( 1, 1 ), new Vector2( -1, -1 ), new Vector2( 1, -1 ), new Vector2( -1, 1 ) };
	float worst = float.MaxValue, worstMoving = float.MaxValue;
	var t0 = Time.Now;
	while ( Time.Now - t0 < 14f )
	{
		float t = Time.Now - t0;
		ch.ScriptedMove = dirs[(int)(t / 1.75f) % dirs.Length];
		bool moving = t > 8f;
		if ( moving ) ship.SetMotion( ship.Forward * 2600f, 90f );
		float g = Gap( ch );
		if ( moving ) worstMoving = MathF.Min( worstMoving, g ); else worst = MathF.Min( worst, g );
		await Task.Delay( 10 );
	}
	ch.ScriptedMove = Vector2.Zero;

	ch.PlaceAt( helm.StandPoint );
	await Task.Delay( 100 );
	bool focus = ch.Focus == helm;
	helm.Interact( ch );
	await Task.Delay( 100 );
	bool flying = pilot.Ship == ship && !ship.CruiseControl;
	pilot.LeaveHelm();
	await Task.Delay( 100 );
	bool back = pilot.IsOnFoot && ship.CruiseControl;

	rows.Add( new
	{
		Ship = ship.DisplayName,
		LengthUnits = (int)ship.GetComponent<BoxCollider>().Scale.x,
		Walls = ch.Interior.Walls.Count,
		InteriorSpanX = $"{bounds.min:0}..{bounds.max:0}",
		SpawnGap = MathF.Round( spawnGap, 1 ),
		StandGap = MathF.Round( standGap, 1 ),
		WorstGapStill = MathF.Round( worst, 2 ),
		WorstGapFlyingSpinning = MathF.Round( worstMoving, 2 ),
		HelmFocus = focus, TakeHelm = flying, LeaveHelm = back,
	} );
}

// Swap while flying: should land you at the new ship's helm.
pilot.SwapHomeShip( 0 );
await Task.Delay( 200 );
var h = pilot.HomeShip.GetComponentInChildren<SpaceBox.Helm>();
h.Interact( pilot.Character );
await Task.Delay( 100 );
pilot.SwapHomeShip( 3 );
await Task.Delay( 300 );
var swapWhileFlying = new { NewShip = pilot.HomeShip.DisplayName, StillFlying = pilot.Ship == pilot.HomeShip, OnFoot = pilot.IsOnFoot };
pilot.LeaveHelm();

foreach ( var ai in ais ) ai.Enabled = true;
foreach ( var c in scene.GetAllComponents<Collider>( ).ToList() ) c.Enabled = true;
pilot.Character.ScriptedMove = null;
return new { rows, swapWhileFlying };
