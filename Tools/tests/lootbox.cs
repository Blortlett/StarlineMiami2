// Slum lootboxes (play mode, offline): every slum house has one in its front room; the first open fills it from its loot
// table (2-3 stacks + a tier 1 armor piece; see Tools/tests/loot_tables.cs for the odds); a second open doesn't roll again; taking cash adds credits (never a slot), taking
// other stacks move to your pockets, and you can put things back in. Storage crates sit in the house's back room.
var scene = Game.ActiveScene;
var pilot = scene.GetAllComponents<SpaceBox.PlayerPilot>().First( p => !p.IsProxy );
var me = SpaceBox.PlayerCharacter.Local;
var inv = pilot.Inventory;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
void Check( bool ok, string what ) { if ( !ok ) fails.Add( what ); }
async Task Settle( float s ) => await GameTask.DelayRealtimeSeconds( s );
Vector2 Flat( Vector3 v ) => new Vector2( v.x, v.y );
// The room whose centre is nearest (StationHouse.RoomAt also needs the point inside its rough box, which misses props
// against the outer walls).
int Nearest( SpaceBox.StationHouse h, Vector3 p ) => Enumerable.Range( 0, h.Rooms.Count ).OrderBy( i => (h.RoomPoint( i ) - Flat( p )).Length ).First();
// In room i: its centre is the nearest, give or take a little (a prop against a party wall is nearly as close to the next room).
bool InRoom( SpaceBox.StationHouse h, Vector3 p, int i ) => (h.RoomPoint( i ) - Flat( p )).Length <= (h.RoomPoint( Nearest( h, p ) ) - Flat( p )).Length + 25f;
int FrontRoom( SpaceBox.StationHouse h ) => Enumerable.Range( 0, h.Rooms.Count ).OrderBy( i => (h.RoomPoint( i ) - h.DoorPoint( h.FrontDoor )).Length ).First();

var boxes = SpaceBox.Interactable.All.OfType<SpaceBox.Lootbox>().Where( b => b is not SpaceBox.HouseCrate ).ToList();
var houses = SpaceBox.StationHouse.In( me.Ship ).Where( h => h.Hall == "Ring SE" ).ToList();
lines.Add( $"lootboxes {boxes.Count}, slum houses {houses.Count}" );
Check( boxes.Count == houses.Count && boxes.Count > 0, "not one lootbox per slum house" );
int inFront = houses.Count( h => boxes.Any( b => b.GameObject.Name == $"{h.Hall} H{h.Number} Lootbox" && InRoom( h, b.LocalPosition, FrontRoom( h ) ) ) );
lines.Add( $"lootboxes in their house's front room: {inFront}" );
Check( inFront == houses.Count, "a lootbox isn't in its house's front room" );

var crates = SpaceBox.Interactable.All.OfType<SpaceBox.HouseCrate>().ToList();
int inBack = crates.Count( c => c.HouseRef.IsValid() && Nearest( c.HouseRef, c.LocalPosition ) == c.HouseRef.BackRoom );
lines.Add( $"storage crates {crates.Count}, in the back room {inBack}" );
Check( crates.Count > 0 && inBack == crates.Count, "a storage crate isn't in the back room" );

// A loot table asset made while the editor is running isn't loaded until it restarts: read it from its file then.
var table = boxes.First().Table;
lines.Add( $"loot table {table?.ResourcePath}: {table?.Entries.Count} entries" );
if ( table is not null && table.Entries.Count == 0 )
{
	table.LoadFromJson( System.IO.File.ReadAllText( Project.Current.GetAssetsPath() + "/" + table.ResourcePath ) );
	lines.Add( $"  (not loaded yet - restart the editor; read from file: {table.Entries.Count} entries)" );
}

// Open one: it fills.
var box = boxes.Where( b => b.Contents is null ).OrderBy( b => Flat( b.WorldPosition - me.WorldPosition ).Length ).First();
me.LocalPosition = box.LocalPosition.WithZ( me.LocalPosition.z ) + box.WorldRotation.Forward * 45f;
await Settle( 0.3f );
Check( box.Contents is null, "box already had contents before anyone opened it" );
Check( box.CanOpen( me ), "can't open the lootbox" );
box.Interact( me );
await Settle( 0.3f );
var cargo = box.CargoFor( me );
Check( me.OpenCargo == box && cargo.IsValid(), "lootbox window didn't open on its contents" );
if ( cargo.IsValid() )
{
	int cash = cargo.Count( SpaceBox.Items.Cash ), rounds = cargo.Count( SpaceBox.Items.SmallRounds );
	lines.Add( $"rolled: " + string.Join( ", ", cargo.Slots.Where( s => s is not null ).Select( s => $"{s.Item.ResourceName} x{s.Count}" ) ) );
	Check( cash == 0 || cash >= 10 && cash <= 20, "cash not $10-20" );
	Check( cargo.Slots.Count( s => s?.Item?.Kind == SpaceBox.ItemKind.Armor ) == 1, "no armor piece" );

	// Close and reopen: same contents, no second roll.
	me.CloseCargo();
	box.Interact( me );
	await Settle( 0.2f );
	Check( box.CargoFor( me ) == cargo && cargo.Count( SpaceBox.Items.Cash ) == cash, "reopening rolled again" );

	// Take the cash: straight into credits.
	int credits = inv.Credits, cashSlot = Enumerable.Range( 0, cargo.SlotCount ).FirstOrDefault( i => cargo.Slots[i]?.Item?.IsCash == true, -1 );
	lines.Add( $"cash slot {cashSlot}" );
	if ( cashSlot >= 0 ) inv.RequestCargoTransfer( cargo.GameObject, false, cashSlot, SpaceBox.PlayerInventory.HotbarSize );
	await Settle( 0.2f );
	lines.Add( $"credits {credits} -> {inv.Credits}, cash in pockets {inv.Count( SpaceBox.Items.Cash )}" );
	Check( inv.Credits == credits + cash && inv.Count( SpaceBox.Items.Cash ) == 0 && cargo.Count( SpaceBox.Items.Cash ) == 0, "cash didn't go into credits" );

	// Take All: everything comes out; then put one stack back in.
	var first = cargo.Slots.First( s => s is not null ).Item;
	int had = inv.Count( first ), want = cargo.Count( first );
	inv.RequestTakeAll( cargo.GameObject );
	await Settle( 0.2f );
	Check( inv.Count( first ) == had + want && cargo.IsEmpty, "Take All didn't empty the box" );
	int slot = Enumerable.Range( 0, inv.SlotCount ).FirstOrDefault( i => inv.Slots[i]?.Item == first, -1 );
	lines.Add( $"{first.ResourceName} slot {slot}" );
	inv.RequestCargoTransfer( cargo.GameObject, true, slot, 0 );
	await Settle( 0.2f );
	lines.Add( $"put back: {cargo.Slots[0]?.Item?.ResourceName} x{cargo.Slots[0]?.Count}" );
	Check( cargo.Slots[0]?.Item == first, "couldn't put a stack into the box" );
	me.CloseCargo();

	// Too far away: the host refuses moves.
	me.LocalPosition += box.WorldRotation.Forward * 600f;
	await Settle( 0.2f );
	int before = cargo.TotalCount;
	inv.RequestTakeAll( cargo.GameObject );
	await Settle( 0.2f );
	Check( cargo.TotalCount == before, "took from a lootbox from across the room" );
}

// The big house crates: a lootbox until the house gets an owner, then the owner's empty storage crate, loot wiped.
var locks = SpaceBox.HouseLocks.Of( scene );
var homeCrate = crates.FirstOrDefault( c => c.HouseRef == pilot.HomeHouse );
Check( homeCrate.IsValid() && homeCrate.IsStorage && !homeCrate.IsLooting && homeCrate.CargoFor( me ) == pilot.HomeCrate, "my own house crate isn't my storage crate" );
Check( homeCrate?.Contents is null, "my own house crate was rolled as loot" );
var big = crates.FirstOrDefault( c => !locks.IsOwned( c.HouseRef ) && !c.HouseRef.Occupied && c.Contents is null );
lines.Add( $"unowned house crate: {big?.GameObject.Name ?? "none"}" );
Check( big.IsValid(), "no unowned house crate to test" );
if ( big.IsValid() )
{
	me.LocalPosition = big.LocalPosition.WithZ( me.LocalPosition.z ) + big.WorldRotation.Forward * 50f;
	await Settle( 0.3f );
	Check( big.IsLooting && big.CanOpen( me ), "unowned house crate isn't a lootbox I can open" );
	big.Interact( me );
	await Settle( 0.3f );
	var loot = big.CargoFor( me );
	lines.Add( $"house crate loot ({big.Table?.ResourcePath}): " + string.Join( ", ", loot?.Slots.Where( s => s is not null ).Select( s => $"{s.Item.ResourceName} x{s.Count}" ) ?? [] ) );
	Check( loot.IsValid() && loot.TotalCount > 0 && loot != pilot.HomeCrate, "unowned house crate didn't roll loot" );
	var lootObject = loot?.GameObject;

	// A new player joins and is given this house (Allocate picks at random among the free ones: keep asking).
	string key = null;
	for ( int i = 0; i < 80 && !locks.IsOwned( big.HouseRef ); i++ ) locks.Allocate( me.Ship, key = $"test-player-{i}" );
	await Settle( 0.3f );
	lines.Add( $"house {big.HouseRef.DisplayName} owner {locks.OwnerOf( big.HouseRef )}" );
	Check( locks.IsOwned( big.HouseRef ), "couldn't give the house to a new player" );
	Check( big.IsStorage && !big.IsLooting, "house crate still a lootbox after the house got an owner" );
	Check( big.Contents is null && !lootObject.IsValid(), "loot not wiped when the house got an owner" );
	Check( me.OpenCargo != big, "loot window stayed open after the house got an owner" );
	Check( !big.CanOpen( me ), "I can open the new owner's storage crate" );
	inv.RequestOpenLootbox( big.GameObject );
	await Settle( 0.2f );
	Check( big.Contents is null, "an owned house crate rolled loot again" );
}

lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
