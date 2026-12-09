// Last Wren chain (wren_05_ship): buy a ship, board it, jump to another planet, then the developer's thanks email.
// PLAY MODE (offline, Station start), a few seconds after play_start. Takes ~70 s (the chain's own delays).
// Expect:
//  - StartChain("wren_05_ship") sends "Real work" after ~30 s; a ship bought BEFORE reading it doesn't count;
//  - after reading, buying at the shipyard (real ShipyardTrader.Buy) finishes step 1 -> "Keys";
//  - boarding the bought ship (ShipOrder delivery) finishes step 2 -> "Get out of here";
//  - a real jump drive trip Haven -> Ridgeway aboard that ship finishes step 3 and pays 1,000 CR;
//  - "You made it" then "Thanks for playing!" from dev@spacebox.game arrive; reading it finishes the chain.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var mail = SpaceBox.MailServer.Of( scene );
var lines = new System.Collections.Generic.List<string>();
bool ok = true;
void Check( bool cond, string what ) { if ( !cond ) ok = false; lines.Add( (cond ? "ok " : "FAIL ") + what ); }
async Task Settle( float s ) => await GameTask.DelayRealtimeSeconds( s );
var box = mail.InboxOf( pilot );
async Task<SpaceBox.Mail> WaitFor( string subject, float max )
{
	var t = RealTime.Now;
	while ( RealTime.Now - t < max )
	{
		if ( box.Inbox.FirstOrDefault( m => m.Subject == subject ) is var m && m is not null ) return m;
		await Settle( 0.25f );
	}
	return null;
}
string Step() => string.Join( " | ", SpaceBox.MailClient.Quests.Where( q => q.Title == "Leaving Home" ).Select( q => $"step {q.Step}: {string.Join( ";", q.Objectives )}" ) );

// Shipyard setup (as in shipyard.cs).
var yard = scene.GetAllComponents<SpaceBox.ShipyardTrader>().First();
var station = yard.Station;
var interior = station.GetComponentInChildren<SpaceBox.ShipInterior>();
if ( ch.Ship != station ) ch.MoveAboard( station );
var yp = interior.ToShipLocal( yard.GameObject ).Position;
ch.LocalPosition = new Vector3( yp.x - 90, yp.y - 90, interior.FloorHeight );
await Settle( 0.3f );
inv.AddCredits( 20000 - inv.Credits );
var stock = SpaceBox.ShipyardTrader.Stock( pilot ).ToList();

Check( mail.StartChain( pilot, "wren_05_ship" ), "chain started" );
var m1 = await WaitFor( "Real work", 40 );
Check( m1 is not null, "'Real work' arrived" );
if ( m1 is null ) return "FAIL " + string.Join( " | ", lines );

// Buy before reading: ignored.
yard.Buy( ch, stock.First( l => l.Ship.DisplayName == "Interceptor" ) );
await Settle( 1f );
var early = scene.GetAllComponents<SpaceBox.ShipOrder>().FirstOrDefault( o => o.Pending );
Check( early is not null, "early order placed" );
Check( box.Inbox.All( m => m.Subject != "Keys" ), "unread step not done by early buy" );
// Board it to clear the order, then go back to the yard (a pending order blocks buying).
ch.MoveAboard( early.Ship, early.Ship.GetComponentInChildren<SpaceBox.Airlock>()?.GameObject );
await Settle( 0.6f );
ch.MoveAboard( station );
ch.LocalPosition = new Vector3( yp.x - 90, yp.y - 90, interior.FloorHeight );
await Settle( 0.3f );

m1.Read = true;
await Settle( 1f );
Check( Step().Contains( "Buy a ship" ), $"objective: {Step()}" );
yard.Buy( ch, stock.First( l => l.Ship.DisplayName == "Fighter" ) );
await Settle( 0.5f );
var order = scene.GetAllComponents<SpaceBox.ShipOrder>().FirstOrDefault( o => o.Pending );
Check( order is not null, $"bought {order?.Ship.DisplayName}" );
var m2 = await WaitFor( "Keys", 10 );
Check( m2 is not null, "'Keys' arrived after buying" );
if ( m2 is null ) return "FAIL " + string.Join( " | ", lines );
m2.Read = true;
await Settle( 1f );
Check( Step().Contains( "Board" ), $"objective: {Step()}" );

var ship = order.Ship;
ch.MoveAboard( ship, ship.GetComponentInChildren<SpaceBox.Airlock>()?.GameObject );
await Settle( 0.8f );
Check( order.Delivered && pilot.HomeShip == ship, "boarded, home ship" );
var m3 = await WaitFor( "Get out of here", 10 );
Check( m3 is not null, "'Get out of here' arrived after boarding" );
if ( m3 is null ) return "FAIL " + string.Join( " | ", lines );
m3.Read = true;
await Settle( 1f );
Check( Step().Contains( "Jump" ), $"objective: {Step()}" );

// Jump (as in jump_drive.cs): out to Haven's edge, then Ridgeway.
var ridgeway = SpaceBox.SectorStreamer.Sectors.First( s => s.DisplayName == "Ridgeway" );
ship.WorldPosition = new Vector3( -20000, -30000, ship.WorldPosition.z );
ship.WorldRotation = Rotation.Identity;
ship.SetMotion( Vector3.Zero, 0 );
ch.MoveAboard( ship );
await Settle( 0.3f );
ch.PlaceAt( ship.GetComponentInChildren<SpaceBox.Helm>().StandPoint );
ship.GetComponent<SpaceBox.ShipLoadout>().FuelCount = 50;
int credits = inv.Credits;
Check( ship.StartJump( ridgeway ) is null, "jump started" );
var t0 = RealTime.Now;
while ( ship.IsJumping && RealTime.Now - t0 < 40 ) await Settle( 0.2f );
Check( !ship.IsJumping && ridgeway.Contains( ship.WorldPosition ), "arrived in Ridgeway" );
await Settle( 1.5f );
Check( inv.Credits - credits == 1000, $"paid {inv.Credits - credits}" );

var m4 = await WaitFor( "You made it", 15 );
Check( m4 is not null, "'You made it' arrived" );
var m5 = await WaitFor( "Thanks for playing!", 25 );
Check( m5 is not null && m5.From == "dev@spacebox.game", $"thanks email from {m5?.From}" );
if ( m5 is null ) return "FAIL " + string.Join( " | ", lines );
Check( !mail.HasFinished( pilot, "wren_05_ship" ), "not finished before reading" );
m4.Read = true;
m5.Read = true;
await Settle( 2f );
Check( mail.HasFinished( pilot, "wren_05_ship" ), "chain finished after reading" );
Check( !SpaceBox.MailClient.Quests.Any( q => q.Title == "Leaving Home" ), $"quest gone: {Step()}" );
return (ok ? "PASS " : "FAIL ") + string.Join( " | ", lines );
