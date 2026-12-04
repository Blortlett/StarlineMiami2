// Shipyard + personal quest log. PLAY MODE (Station start), a few seconds after play_start. Returns a result object.
// Expect:
//  - the station has a ShipyardTrader (ship dealer); opening it sets OpenShipyard; all 6 ships are for sale;
//  - with no ship: buying the Interceptor costs its full price, parks it on a free pad of a station dock (not on top of
//    another ship) with a ShipOrder, and adds a tracked "Board Your New Interceptor" quest whose target is the ship;
//  - that dock's airlock offers the bought ship; boarding it hands it over (claimed, home ship) and the quest ends;
//  - owning it, buying the Fighter costs price minus half the Interceptor's price; boarding the Fighter removes the
//    Interceptor (traded in) and makes the Fighter home.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();

var yard = scene.GetAllComponents<SpaceBox.ShipyardTrader>().FirstOrDefault();
r["yard"] = yard.IsValid();
if ( yard is null ) return r;
var station = yard.Station;
var interior = station.GetComponentInChildren<SpaceBox.ShipInterior>();
if ( ch.Ship != station ) ch.MoveAboard( station );
var yp = interior.ToShipLocal( yard.GameObject ).Position;
ch.LocalPosition = new Vector3( yp.x - 90, yp.y - 90, interior.FloorHeight );
await Task.Delay( 200 );
yard.Interact( ch );
r["open"] = ch.OpenShipyard == yard;
var stock = SpaceBox.ShipyardTrader.Stock( pilot ).ToList();
r["stock"] = stock.Select( l => $"{l.Ship.DisplayName} {l.Price} hp{l.Hardpoints}" ).ToArray();

inv.AddCredits( 20000 - inv.Credits );
var log = SpaceBox.QuestLog.For( pilot );

async Task<object> BuyAndBoard( string name )
{
	var l = stock.First( x => x.Ship.DisplayName == name );
	int before = inv.Credits;
	var owned = SpaceBox.ShipyardTrader.OwnedShip( pilot );
	string why = yard.WhyNot( pilot, l );
	yard.Buy( ch, l );
	await Task.Delay( 300 );
	var order = scene.GetAllComponents<SpaceBox.ShipOrder>().FirstOrDefault( o => o.Pending );
	if ( order is null ) return new { why, failed = "no order" };
	var ship = order.Ship;
	var dock = scene.GetAllComponents<SpaceBox.DockZone>().First( d => d.Contains( ship.WorldPosition ) );
	var others = scene.GetAllComponents<SpaceBox.Ship>().Where( s => s != ship && !s.IsStatic && !s.IsDead ).Min( s => SpaceBox.Net.Distance2D( s.WorldPosition, ship.WorldPosition ) );
	var quest = log.Tracked;
	bool tracked = quest is not null && quest.Key.StartsWith( "ship:" );
	var target = quest?.Target?.Invoke();
	var airlock = dock.GetComponentInChildren<SpaceBox.Airlock>();
	var prompt = airlock.GetPrompt( ch );
	var offered = airlock.ShipInMyDock( ch ) == ship;
	await Task.Delay( 1500 );   // screenshot window
	ch.MoveAboard( ship, ship.GetComponentInChildren<SpaceBox.Airlock>()?.GameObject );
	await Task.Delay( 500 );
	return new
	{
		why, Paid = before - inv.Credits, Price = l.Price, TradeIn = owned?.DisplayName, Dock = order.Where,
		NearestOtherShip = (int)others, Quest = quest?.Title, Tracked = tracked,
		TargetIsShip = target is Vector3 t && SpaceBox.Net.Distance2D( t, ship.WorldPosition ) < 1, prompt, offered,
		Delivered = order.Delivered, Claimed = ship.IsClaimed, Home = pilot.HomeShip == ship,
		OldGone = owned is null ? (bool?)null : !owned.IsValid() || owned.GameObject.IsDestroyed,
		QuestsLeft = log.ActiveQuests.Count,
	};
}

r["buy interceptor"] = await BuyAndBoard( "Interceptor" );
ch.MoveAboard( station );
ch.LocalPosition = new Vector3( yp.x - 90, yp.y - 90, interior.FloorHeight );
await Task.Delay( 300 );
r["buy fighter"] = await BuyAndBoard( "Fighter" );
await Task.Delay( 300 );
r["old gone later"] = scene.GetAllComponents<SpaceBox.Ship>().Count( s => s.DisplayName == "Interceptor" && s.IsClaimed );
return r;
