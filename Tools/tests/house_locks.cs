// Slum homes and door locks (play mode, offline): you wake up in your own house's back room; your house is locked to
// everyone else and civilians' homes are locked to you (their doorways push you back, their door lights are red); your
// own door opens for you; your storage crate opens and takes items, other houses' crates don't; every lived-in house
// has a working computer.
var scene = Game.ActiveScene;
var pilot = scene.GetAllComponents<SpaceBox.PlayerPilot>().First( p => !p.IsProxy );
var me = SpaceBox.PlayerCharacter.Local;
var locks = SpaceBox.HouseLocks.Of( scene );
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
void Check( bool ok, string what ) { if ( !ok ) fails.Add( what ); }
async Task Settle( float s ) => await GameTask.DelayRealtimeSeconds( s );
Vector2 Flat( Vector3 v ) => new Vector2( v.x, v.y );

var home = pilot.HomeHouse;
lines.Add( $"home: {home?.DisplayName ?? "none"} (state {home?.State}, rooms {home?.Rooms.Count})" );
Check( home.IsValid() && home.Lockable, "no lived-in home given" );
if ( !home.IsValid() ) return string.Join( "\n", lines ) + "\nFAIL";
var interior = me.Interior;
int room = home.RoomAt( Flat( me.LocalPosition ) );
lines.Add( $"spawned in room {room} (back room {home.BackRoom})" );
Check( room == home.BackRoom, "didn't wake up in the back room" );

await Settle( 4f );     // the hall fills with civilians; the host's lock pass runs once a second
Check( locks.IsLocked( home ) && locks.IsOwnedBy( home, me ), "home not locked / not mine" );

// A civilian on the street can't get through my front door; I can.
int front = home.FrontDoor;
var door = home.DoorPoint( front );
var walker = scene.GetAllComponents<SpaceBox.NpcCharacter>().FirstOrDefault( n => n.Civ == SpaceBox.NpcCharacter.CivRole.Walker && !n.IsDead );
if ( walker.IsValid() )
{
	var pushed = interior.ResolveCircle( door, 16f, walker );
	lines.Add( $"walker in my doorway pushed {(pushed - door).Length:0}" );
	Check( (pushed - door).Length > 5f, "a stranger walks through my locked door" );
}
else lines.Add( "no walker to test with" );
var mine = interior.ResolveCircle( door, 16f, me );
Check( (mine - door).Length < 1f, "my own doorway blocks me" );

// A civilian's home is locked to me: pushed out of its doorway, its door stays shut and its light is red.
var theirs = SpaceBox.StationHouse.In( me.Ship ).FirstOrDefault( h => h != home && locks.IsLocked( h ) && !locks.IsOwned( h ) );
lines.Add( $"a civilian home: {theirs?.DisplayName ?? "none"}" );
Check( theirs.IsValid(), "no locked civilian home" );
if ( theirs.IsValid() )
{
	var d = theirs.DoorPoint( theirs.FrontDoor );
	var outside = theirs.OutsidePoint( 30f );
	me.LocalPosition = new Vector3( outside.x, outside.y, me.LocalPosition.z );
	var p = interior.ResolveCircle( d, 16f, me );
	lines.Add( $"me in their doorway pushed {(p - d).Length:0}" );
	Check( (p - d).Length > 5f, "walked through a civilian's locked door" );
	await Settle( 1.2f );
	var doors = scene.GetAllComponents<SpaceBox.Door>().Where( x => x.GameObject.Parent?.Name.EndsWith( "Content" ) == true && x.Outer && x.House == theirs.Number && x.Hall == theirs.Hall ).ToList();
	var their = doors.OrderBy( x => Flat( x.WorldPosition - me.WorldPosition ).Length ).FirstOrDefault();
	if ( their.IsValid() )
	{
		var ind = their.GameObject.Children.First( c => c.Name.EndsWith( "Indicator" ) );
		var strip = ind.GetComponentInChildren<ModelRenderer>( true );
		lines.Add( $"their door: open {their.Open:0.00} light {ind.Enabled} tint {strip.Tint}" );
		Check( their.Open < 0.01f, "a locked door opened for me" );
		Check( ind.Enabled && strip.Tint.r > 0.8f && strip.Tint.g < 0.5f, "locked door light not red" );
	}
	else fails.Add( "their door isn't loaded" );
}

// My own door opens for me.
var o = home.OutsidePoint( 30f );
me.LocalPosition = new Vector3( o.x, o.y, me.LocalPosition.z );
await Settle( 1.2f );
var myDoor = scene.GetAllComponents<SpaceBox.Door>().Where( x => x.GameObject.Parent?.Name.EndsWith( "Content" ) == true && x.Outer && x.House == home.Number && x.Hall == home.Hall )
	.OrderBy( x => Flat( x.WorldPosition - me.WorldPosition ).Length ).FirstOrDefault();
lines.Add( $"my door: open {myDoor?.Open:0.00}" );
Check( myDoor.IsValid() && myDoor.Open > 0.9f, "my door didn't open for me" );

// My crate: opens for me, takes an item; someone else's doesn't open.
var crates = SpaceBox.Interactable.All.OfType<SpaceBox.HouseCrate>().ToList();
var myCrate = crates.FirstOrDefault( c => c.HouseRef == home );
var otherCrate = crates.FirstOrDefault( c => c.HouseRef != home );
lines.Add( $"crates {crates.Count}, computers in houses {SpaceBox.Interactable.All.OfType<SpaceBox.StationComputer>().Count( c => c.GameObject.Name.EndsWith( "Computer" ) && c.GameObject.Name.Contains( " H" ) )}" );
Check( myCrate.IsValid(), "no crate in my house" );
if ( myCrate.IsValid() )
{
	me.LocalPosition = myCrate.LocalPosition.WithZ( me.LocalPosition.z ) + myCrate.WorldRotation.Forward * 50f;
	await Settle( 0.3f );
	Check( myCrate.CanOpen( me ), "can't open my own crate" );
	Check( otherCrate.IsValid() && otherCrate.CargoFor( me ) != pilot.HomeCrate, "someone else's crate opens my home crate" );
	Check( otherCrate.IsValid() && (otherCrate.IsStorage ? !otherCrate.CanOpen( me ) : otherCrate.IsLooting), "an owned crate opens for me / an unowned one isn't a lootbox" );
	myCrate.Interact( me );
	Check( me.OpenCargo == myCrate && myCrate.CargoFor( me ) == pilot.HomeCrate, "crate window didn't open on my home crate" );
	var inv = pilot.Inventory;
	int slot = Enumerable.Range( 0, inv.SlotCount ).FirstOrDefault( i => inv.Slots[i] is not null, -1 );
	if ( slot >= 0 )
	{
		var item = inv.Slots[slot].Item;
		inv.RequestCargoTransfer( pilot.HomeCrate.GameObject, true, slot, 0 );
		await Settle( 0.2f );
		lines.Add( $"moved {item.ResourceName} into the crate: {pilot.HomeCrate.Slots[0]?.Item?.ResourceName ?? "nothing"}" );
		Check( pilot.HomeCrate.Slots[0]?.Item == item, "item didn't go into my crate" );
	}
	else lines.Add( "nothing in my pockets to store" );
	me.CloseCargo();
}

// Every slum house with front doors (lived-in and looted; wrecks are blown open) is locked unless a raid is on - empty
// ones too, and they let nobody in. Every outside doorway of one that isn't mine pushes me back: no jammed doors, no
// holes from a neighbouring wreck.
var lived = SpaceBox.StationHouse.In( me.Ship ).Where( h => h.Lockable ).ToList();
int shut = 0, gaps = 0;
foreach ( var h in lived.Where( h => !h.Occupied && !locks.IsOwnedBy( h, me ) ) )
	for ( int i = 0; i < h.Doors.Count; i++ )
	{
		if ( !h.IsOutsideDoor( i ) ) continue;
		var dp = h.DoorPoint( i );
		if ( (interior.ResolveCircle( dp, 16f, me ) - dp).Length > 5f ) shut++;
		else { gaps++; fails.Add( $"{h.DisplayName} ({h.State}) doorway {i} lets me through" ); }
	}
lines.Add( $"lockable houses {lived.Count} (looted {lived.Count( h => h.State == "looted" )}), outside doorways shut to me {shut}, open {gaps}" );
var looted = SpaceBox.StationHouse.In( me.Ship ).Where( h => h.State == "looted" ).ToList();
var jammed = scene.GetAllComponents<SpaceBox.Door>().Where( d => d.Jammed > 0f && looted.Any( h => h.Number == d.House && h.Hall == d.Hall ) ).ToList();
Check( jammed.Count == 0, $"{jammed.Count} looted house doors jammed open" );
var unlocked = lived.Where( h => !h.Occupied && !locks.IsLocked( h ) ).ToList();
var empty = lived.FirstOrDefault( h => !h.Occupied && !locks.IsOwned( h ) && locks.InfoOf( h )?.Allow.Count == 0 );
lines.Add( $"lived houses {lived.Count}, unlocked without a raid {unlocked.Count}, an empty one: {empty?.DisplayName ?? "none"}" );
Check( unlocked.Count == 0, "a house with no raid is unlocked: " + string.Join( ", ", unlocked.Select( h => h.Number ) ) );
if ( empty.IsValid() )
{
	Check( !locks.Allows( empty, me ), "an empty house lets me in" );
	var d = empty.DoorPoint( empty.FrontDoor );
	var o2 = empty.OutsidePoint( 30f );
	me.LocalPosition = new Vector3( o2.x, o2.y, me.LocalPosition.z );
	var p2 = interior.ResolveCircle( d, 16f, me );
	Check( (p2 - d).Length > 5f, "walked through an empty house's locked door" );
}

lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
