// Police on foot in the Ring SE slums: 3 block officers (each on its own stretch of road: hall end - alley - alley - hall
// end) and a pair walking the whole hall together. They patrol, ignore you while you're clean, chase and shoot you on sight
// once you're Wanted (calling in the partner), and go back to patrol when Wanted clears. Run in PLAY MODE (offline/host).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var wanted = pilot?.GetComponent<SpaceBox.Wanted>();
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null || wanted is null ) return "Need play mode (with Wanted on the pilot)";
wanted.Clear();

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await GameTask.DelayRealtimeSeconds( 8f );
var spawner = scene.GetAllComponents<SpaceBox.CivilianSpawner>().First();
var cops = spawner.Civilians.Where( c => c.IsPolice && !c.IsDead ).ToList();
var BF = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
float Get( SpaceBox.NpcCharacter c, string f ) => (float)typeof( SpaceBox.NpcCharacter ).GetField( f, BF ).GetValue( c );
SpaceBox.NpcCharacter Partner( SpaceBox.NpcCharacter c ) => (SpaceBox.NpcCharacter)typeof( SpaceBox.NpcCharacter ).GetField( "_partner", BF ).GetValue( c );
var street = cops.FirstOrDefault()?.Street;
if ( street is null ) return "FAIL: no police";
var pair = cops.Where( c => Partner( c ).IsValid() ).ToList();
var solo = cops.Except( pair ).OrderBy( c => Get( c, "_beatLo" ) ).ToList();
lines.Add( $"{cops.Count} officers: road {street.Lo:0.000}..{street.Hi:0.000}; block beats " + string.Join( ", ", solo.Select( c => $"{Get( c, "_beatLo" ):0.000}..{Get( c, "_beatHi" ):0.000}" ) ) + $"; pair {pair.Count}" );
if ( solo.Count != 3 ) fails.Add( $"{solo.Count} block officers, want 3" );
if ( pair.Count != 2 ) fails.Add( $"{pair.Count} in the pair, want 2" );
for ( int i = 0; i + 1 < solo.Count; i++ )
	if ( MathF.Abs( Get( solo[i], "_beatHi" ) - Get( solo[i + 1], "_beatLo" ) ) > 0.001f ) fails.Add( "block beats don't meet at an alley" );
if ( pair.Any( c => Get( c, "_beatLo" ) > street.Lo + 0.001f || Get( c, "_beatHi" ) < street.Hi - 0.001f ) ) fails.Add( "pair doesn't walk the whole hall" );

// Patrol: stand mid-road (clean) and watch them walk for a while. Wake everyone by standing near each in turn is too slow:
// they only think near a player, so watch the ones near us.
var mid = street.MidPoint;
me.LocalPosition = new Vector3( mid.x, mid.y, me.LocalPosition.z );
var start = cops.ToDictionary( c => c, c => new Vector2( c.LocalPosition.x, c.LocalPosition.y ) );
float maxPairGap = 0f; bool outOfBeat = false;
for ( int i = 0; i < 24; i++ )
{
	await GameTask.DelayRealtimeSeconds( 0.5f );
	if ( pair.Count == 2 && i > 8 ) maxPairGap = MathF.Max( maxPairGap, (pair[0].LocalPosition - pair[1].LocalPosition).WithZ( 0 ).Length );
	foreach ( var c in solo )
	{
		float a = street.AngleOf( new Vector2( c.LocalPosition.x, c.LocalPosition.y ) );
		if ( a < Get( c, "_beatLo" ) - 0.01f || a > Get( c, "_beatHi" ) + 0.01f ) outOfBeat = true;
	}
}
var moved = cops.Count( c => (new Vector2( c.LocalPosition.x, c.LocalPosition.y ) - start[c]).Length > 100f );
lines.Add( $"12 s clean: {moved}/{cops.Count} moved >100, pair gap after settling {maxPairGap:0}, any block officer off its beat {outOfBeat}, chasing {cops.Count( c => c.IsPoliceChasing )}" );
if ( moved == 0 ) fails.Add( "nobody patrols" );
if ( outOfBeat ) fails.Add( "block officer left its beat" );
if ( pair.Count == 2 && maxPairGap > 300f ) fails.Add( "pair split up" );
if ( cops.Any( c => c.IsPoliceChasing ) ) fails.Add( "chased a clean player" );

// Wanted: in sight of the pair's leader, on the road.
var lead = pair.FirstOrDefault( c => !(bool)typeof( SpaceBox.NpcCharacter ).GetField( "_follows", BF ).GetValue( c ) ) ?? cops[0];
var lp = new Vector2( lead.LocalPosition.x, lead.LocalPosition.y );
var spot = street.Point( street.AngleOf( lp ) + 500f / street.Center, street.Center );
me.LocalPosition = new Vector3( spot.x, spot.y, me.LocalPosition.z );
await GameTask.DelayRealtimeSeconds( 1f );
lines.Add( $"clean, {(spot - lp).Length:0} from {lead.GameObject.Name}: chasing {cops.Count( c => c.IsPoliceChasing )}" );
if ( cops.Any( c => c.IsPoliceChasing ) ) fails.Add( "chased a clean player up close" );
wanted.Stars = 1; wanted.WantedFor = 120f;
float hurt = 0f;
for ( int i = 0; i < 20; i++ )
{
	float before = me.Health;
	await GameTask.DelayRealtimeSeconds( 0.25f );
	hurt += before - me.Health;
	me.Health = me.MaxHealth;
}
lines.Add( $"wanted 5 s: chasing {cops.Count( c => c.IsPoliceChasing )} (pair {pair.Count( c => c.IsPoliceChasing )}), shots {cops.Sum( c => c.ShotsFired )}, player took {hurt:0}" );
if ( !lead.IsPoliceChasing ) fails.Add( "didn't chase a wanted player in sight" );
if ( pair.Count == 2 && !pair.All( c => c.IsPoliceChasing ) ) fails.Add( "partner not called in" );
if ( hurt <= 0f ) fails.Add( "never shot the player" );

// Wanted clears: they go back on patrol.
wanted.Clear();
for ( int i = 0; i < 30 && cops.Any( c => c.IsPoliceChasing ); i++ ) { await GameTask.DelayRealtimeSeconds( 0.5f ); me.Health = me.MaxHealth; }
lines.Add( $"after Wanted clears: chasing {cops.Count( c => c.IsPoliceChasing )}" );
if ( cops.Any( c => c.IsPoliceChasing ) ) fails.Add( "kept chasing after Wanted cleared" );

lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
