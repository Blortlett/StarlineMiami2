// Walk (with real movement input, not teleports) at a civilian's locked house: you must stay out on the street; at your
// own house you must get in. Run in play mode (offline or as host).
var scene = Game.ActiveScene;
var me = SpaceBox.PlayerCharacter.Local;
var pilot = SpaceBox.PlayerPilot.Local;
var locks = SpaceBox.HouseLocks.Of( scene );
var station = me.Ship;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
await GameTask.DelayRealtimeSeconds( 3f );     // locks refresh once a second

async Task<int> WalkInto( SpaceBox.StationHouse h )
{
	var start = h.OutsidePoint( 140f );
	me.LocalPosition = new Vector3( start.x, start.y, me.LocalPosition.z );
	await GameTask.DelayRealtimeSeconds( 0.5f );
	var door = h.DoorPoint( h.FrontDoor );
	var room = h.RoomPoint( h.RoomAt( door + (door - start).Normal * 60f ) is int r && r >= 0 ? r : 0 );
	int unlockedTicks = 0;
	for ( float t = 0; t < 4f; t += 0.05f )
	{
		var p = new Vector2( me.LocalPosition.x, me.LocalPosition.y );
		if ( !locks.IsLocked( h ) || locks.Allows( h, me ) ) unlockedTicks++;
		var goal = (p - door).Length > 25f && h.RoomAt( p ) < 0 ? door : room;
		var dir = station.WorldTransform.NormalToWorld( new Vector3( goal - p, 0 ) ).WithZ( 0 ).Normal;
		var cam = scene.Camera;
		me.ScriptedMove = new Vector2( Vector3.Dot( dir, cam.WorldRotation.Right.WithZ( 0 ).Normal ), Vector3.Dot( dir, cam.WorldRotation.Up.WithZ( 0 ).Normal ) );
		await GameTask.DelayRealtimeSeconds( 0.05f );
	}
	me.ScriptedMove = null;
	var end = new Vector2( me.LocalPosition.x, me.LocalPosition.y );
	lines.Add( $"  {h.DisplayName}: door {door} end {end}, {(end - door).Length:0} from the door, inside {SpaceBox.HouseLocks.IsInside( h, end )}, open to me for {unlockedTicks} of 80 ticks" );
	return SpaceBox.HouseLocks.IsInside( h, end ) ? h.RoomAt( end ) : -1;
}

var theirs = SpaceBox.StationHouse.In( station ).Where( h => locks.IsLocked( h ) && !locks.Allows( h, me ) )
	.OrderBy( h => (h.Center2 - new Vector2( me.LocalPosition.x, me.LocalPosition.y )).Length ).FirstOrDefault();
if ( theirs.IsValid() )
{
	int got = await WalkInto( theirs );
	lines.Add( $"walked at {theirs.DisplayName} (locked to me): ended in room {got}" );
	if ( got >= 0 ) fails.Add( "got into a locked house" );
}
else fails.Add( "no locked house to try" );

var home = pilot.HomeHouse;
if ( home.IsValid() )
{
	int got = await WalkInto( home );
	lines.Add( $"walked at my {home.DisplayName}: ended in room {got}" );
	if ( got < 0 ) fails.Add( "couldn't get into my own house" );
}
lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
