// Alley gangs in the Ring SE slums: each of the 4 cross alleys has its own gang of 4-5 (one pistol, the rest bats),
// standing in the alley (not inside a house). They don't attack on sight; hurting one sets off its whole gang at once
// and no other gang (not even the one across the road); past the leash / with the player gone they walk back to their
// spots and calm down. Run in PLAY MODE (offline or as host).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null ) return "Need play mode";

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await GameTask.DelayRealtimeSeconds( 8f );
var station = me.Ship;
var spawner = scene.GetAllComponents<SpaceBox.CivilianSpawner>().First();
var members = spawner.Civilians.Where( c => c.IsCrew && !c.IsDead ).ToList();
var crews = members.GroupBy( c => c.Crew ).Select( g => g.Key ).ToList();
var houses = SpaceBox.StationHouse.In( station ).Where( h => h.Hall == "Ring SE" ).ToList();
// Inside a house's actual rooms (RoomBoxes: angle span in degrees, radius span), not HouseLocks' padded box.
bool InHouse( Vector2 p ) => houses.Any( h => h.RoomBoxes.Any( bx =>
{
	float ang = MathF.Atan2( p.y, p.x ).RadianToDegree(), r = p.Length;
	float lo = bx.x, hi = bx.y;
	while ( ang < lo - 180f ) ang += 360f; while ( ang > lo + 180f ) ang -= 360f;
	return ang >= lo && ang <= hi && r >= bx.z && r <= bx.w;
} ) );
lines.Add( $"{crews.Count} gangs: " + string.Join( "; ", crews.Select( c => $"{c.Name} @{c.Center.x:0},{c.Center.y:0} x{c.Members.Count} ({c.Members.Count( m => m.Weapon == SpaceBox.Items.RustyPistol )} pistol, {c.Members.Count( m => m.Weapon == SpaceBox.Items.BaseballBat )} bat)" ) ) );
if ( crews.Count != 4 ) fails.Add( $"{crews.Count} gangs, want 4" );
foreach ( var c in crews )
{
	if ( c.Members.Count < 4 || c.Members.Count > 5 ) fails.Add( $"{c.Name} has {c.Members.Count}" );
	if ( c.Members.Count( m => m.Weapon == SpaceBox.Items.RustyPistol ) != 1 ) fails.Add( $"{c.Name} pistols != 1" );
	if ( c.Members.Count( m => m.Weapon == SpaceBox.Items.BaseballBat ) != c.Members.Count - 1 ) fails.Add( $"{c.Name} bats wrong" );
	if ( InHouse( c.Center ) ) fails.Add( $"{c.Name} centre is inside a house" );
	foreach ( var m in c.Members )
		if ( InHouse( new Vector2( m.LocalPosition.x, m.LocalPosition.y ) ) ) fails.Add( $"{c.Name} member inside a house" );
}
if ( crews.Count < 2 ) { lines.Add( "FAIL: " + string.Join( "; ", fails ) ); return string.Join( "\n", lines ); }

// Not on sight: stand right next to a gang for a while.
var a = crews[0];
var b = crews.Skip( 1 ).OrderBy( c => (c.Center - a.Center).Length ).First();
lines.Add( $"testing {a.Name}; nearest other gang {b.Name} is {(b.Center - a.Center).Length:0} away" );
var road = a.Members[0].Street;
var near = road.Point( road.AngleOf( a.Center ), road.Center );     // the road at the alley's mouth
me.LocalPosition = new Vector3( near.x, near.y, me.LocalPosition.z );
await GameTask.DelayRealtimeSeconds( 1f );
var close = a.Center + (near - a.Center).Normal * 200f;
me.LocalPosition = new Vector3( close.x, close.y, me.LocalPosition.z );
float hp0 = me.Health;
await GameTask.DelayRealtimeSeconds( 3f );
lines.Add( $"stood next to them 3 s: hurt {hp0 - me.Health:0}, fighting {a.Members.Count( m => m.IsCrewFighting )}" );
if ( me.Health < hp0 || crews.Any( c => c.Members.Any( m => m.IsCrewFighting ) ) ) fails.Add( "attacked on sight" );

// Hurt one: the whole gang turns, nobody else.
a.Members.Last().ApplyDamage( 5f, me.GameObject );
await GameTask.DelayRealtimeSeconds( 0.2f );
lines.Add( $"hit one: {a.Name} fighting {a.Members.Count( m => m.IsCrewFighting )}/{a.Members.Count}, others fighting {crews.Where( c => c != a ).Sum( c => c.Members.Count( m => m.IsCrewFighting ) )}" );
if ( !a.Members.All( m => m.IsCrewFighting ) ) fails.Add( "not the whole gang turned" );
if ( crews.Where( c => c != a ).Any( c => c.Members.Any( m => m.IsCrewFighting ) ) ) fails.Add( "another gang joined in" );
float hurt = 0f;
int shots0 = a.Members.Sum( m => m.ShotsFired );
for ( int i = 0; i < 16; i++ )
{
	float before = me.Health;
	await GameTask.DelayRealtimeSeconds( 0.25f );
	hurt += before - me.Health;
	me.Health = me.MaxHealth;
}
lines.Add( $"4 s of it: player took {hurt:0}, gang attacks {a.Members.Sum( m => m.ShotsFired ) - shots0} (pistol {a.Members.First( m => m.Weapon == SpaceBox.Items.RustyPistol ).ShotsFired})" );
if ( hurt <= 0f ) fails.Add( "gang never hurt the player" );
if ( crews.Where( c => c != a ).Any( c => c.Members.Any( m => m.IsCrewFighting ) ) ) fails.Add( "another gang joined in later" );

// Get away: they give up and go back to their spots.
var far = road.Point( road.AngleOf( a.Center ) + 3000f / road.Center, road.Center );
me.LocalPosition = new Vector3( far.x, far.y, me.LocalPosition.z );
for ( int i = 0; i < 60 && a.Members.Any( m => m.IsValid() && (m.IsCrewFighting || (new Vector2( m.LocalPosition.x, m.LocalPosition.y ) - a.Center).Length > 250f) ); i++ )
{
	await GameTask.DelayRealtimeSeconds( 0.5f );
	me.Health = me.MaxHealth;
}
var spread = a.Members.Where( m => m.IsValid() ).Max( m => (new Vector2( m.LocalPosition.x, m.LocalPosition.y ) - a.Center).Length );
lines.Add( $"after running off: fighting {a.Members.Count( m => m.IsCrewFighting )}, furthest from the alley {spread:0}" );
if ( a.Members.Any( m => m.IsCrewFighting ) ) fails.Add( "still fighting" );
if ( spread > 250f ) fails.Add( "not back in the alley" );

lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
