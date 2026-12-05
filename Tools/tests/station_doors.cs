// Slum doors (play mode, offline): the Ring SE houses' outside doors stream in with their sections, stay shut with
// nobody near, open for the local player (light green) and shut again after; NPCs open them too.
var scene = Game.ActiveScene;
var pilot = scene.GetAllComponents<SpaceBox.PlayerPilot>().First( p => !p.IsProxy );
var me = SpaceBox.PlayerCharacter.Local;
var station = scene.GetAllComponents<SpaceBox.Ship>().First( s => s.IsStatic );
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
void Check( bool ok, string what ) { if ( !ok ) fails.Add( what ); }
async Task Settle( float s ) => await GameTask.DelayRealtimeSeconds( s );

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await Settle( 6f );
var doors = scene.GetAllComponents<SpaceBox.Door>().ToList();
lines.Add( $"doors loaded: {doors.Count}, jammed {doors.Count( d => d.Jammed > 0 )}, open {doors.Count( d => d.Open > 0.5f )}" );
Check( doors.Count > 0, "no doors loaded in the slums" );

// A working door on the road; stand on the road side of it.
float RoadR( Vector3 p ) { var l = station.WorldTransform.PointToLocal( p ); return new Vector2( l.x, l.y ).Length; }
// (one whose house isn't locked to us: civilians' homes are, see house_locks.cs)
var locks = SpaceBox.HouseLocks.Of( scene );
bool LockedToMe( SpaceBox.Door d ) { var h = SpaceBox.StationHouse.In( station ).FirstOrDefault( x => x.Hall == d.Hall && x.Number == d.House ); return d.Outer && h.IsValid() && locks.IsLocked( h ) && !locks.Allows( h, me ); }
var door = doors.Where( d => d.Jammed == 0 && !d.Want && !LockedToMe( d ) ).OrderBy( d => (d.WorldPosition - me.WorldPosition).Length )
	.First( d => RoadR( d.WorldPosition ) > 14800 && RoadR( d.WorldPosition ) < 15600 );
var fwd = door.WorldRotation.Forward.WithZ( 0 ).Normal;
var side = RoadR( door.WorldPosition + fwd * 100 ) > 14850 && RoadR( door.WorldPosition + fwd * 100 ) < 15550 ? fwd : -fwd;
var floorZ = door.WorldPosition.z;
var ind = door.GameObject.Children.First( c => c.Name.EndsWith( "Indicator" ) );

me.WorldPosition = (door.WorldPosition + side * 330).WithZ( floorZ );
await Settle( 1.5f );
lines.Add( $"330 away: open {door.Open:0.00} light {ind.Enabled}" );
Check( door.Open < 0.01f || door.Want, "door open with the player 330 away" );

me.WorldPosition = (door.WorldPosition + side * 190).WithZ( floorZ );
await Settle( 1f );
lines.Add( $"190 away: open {door.Open:0.00} light {ind.Enabled}" );
Check( ind.Enabled, "light off with the player 190 from the door" );

me.WorldPosition = (door.WorldPosition + side * 30).WithZ( floorZ );
await Settle( 1.2f );
var strip = ind.GetComponentInChildren<ModelRenderer>( true );
lines.Add( $"30 away: open {door.Open:0.00} light {ind.Enabled} tint {strip.Tint}" );
Check( door.Open > 0.99f, "door didn't open for the player" );
Check( ind.Enabled && strip.Tint.g > 0.8f && strip.Tint.r < 0.5f, "light not green" );
var shot = door.GameObject.Name;

me.WorldPosition = (door.WorldPosition + side * 500).WithZ( floorZ );
await Settle( 1.5f );
lines.Add( $"500 away: open {door.Open:0.00} light {ind.Enabled}" );
Check( door.Open < 0.01f || door.Want, "door didn't close after the player left" );
Check( !ind.Enabled, "light still on after the player left" );

// NPCs: watch for a while and count doors opened with no player near them.
int npcOpened = 0;
var seen = new System.Collections.Generic.HashSet<SpaceBox.Door>();
for ( int i = 0; i < 20; i++ )
{
	await Settle( 0.5f );
	foreach ( var d in scene.GetAllComponents<SpaceBox.Door>() )
		if ( d.Jammed == 0 && d.Want && (d.WorldPosition - me.WorldPosition).Length > 300 && seen.Add( d ) ) npcOpened++;
}
lines.Add( $"doors opened by NPCs in 10 s: {npcOpened}" );

lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
