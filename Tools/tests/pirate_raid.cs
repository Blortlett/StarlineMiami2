// Pirate station raid (taxi). PLAY MODE (Station start, offline or as host). Run it once per phase: it looks at where the
// quest is and does the next step, returning what it saw. Phases:
//  1 accept at the board: a taxi parks on a free pad of the station, its pilot at the helm, marker on the taxi;
//  2 board it and tell the pilot to go (as the taxi.convo choice would): it undocks, jumps to Blight and backs into a bay;
//  3 (once AtTarget) step onto the pirate station and kill 12 pirates: Cleared, tracker says return to the taxi;
//  4 back aboard, tell the pilot to go home: paid on leaving; it flies home (Home), then leaves once you step off.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
System.Array.Copy( SpaceBox.QuestCatalog.Build(), SpaceBox.QuestCatalog.Listings, SpaceBox.QuestCatalog.Listings.Length );
var log = SpaceBox.QuestLog.For( pilot );
var raid = SpaceBox.QuestCatalog.Listings.First( q => q.Kind == SpaceBox.QuestKind.PirateRaid );
var taxi = log.Taxi;

object Status() => new
{
	Quest = log.Current?.Title, Step = log.Tracked?.Step, Objective = log.Tracked is { } t && t.Step < t.Objectives.Length ? t.Objectives[t.Step] : null,
	Marker = log.Tracked?.Target?.Invoke(), Arrived = log.Tracked?.Arrived?.Invoke( ch ),
	TaxiState = log.Taxi?.State, Where = log.Taxi?.Where, TaxiPos = log.Taxi?.WorldPosition, Jump = log.Taxi?.Ship.JumpPhase,
	Kills = log.RaidKills, Cleared = log.Taxi?.Cleared, OnShip = ch.Ship?.GameObject.Name, Credits = inv.Credits,
};

async System.Threading.Tasks.Task Choose( string node, int choice )
{
	var convo = ResourceLibrary.Get<SpaceBox.Conversation>( SpaceBox.RaidTaxi.ConversationPath );
	var c = convo.Start.Choices[choice];
	r[$"blocked {choice}"] = SpaceBox.Dialogue.ChoiceBlocked( c, ch, log.Taxi.Driver );
	SpaceBox.Dialogue.RunActions( c, ch, log.Taxi.Driver, inv );
	await GameTask.DelayRealtimeSeconds( 0.3f );
}

// Home with the job paid: step off and watch it go.
var home = scene.GetAllComponents<SpaceBox.RaidTaxi>().FirstOrDefault( t => t.State == SpaceBox.TaxiState.Home );
if ( log.Current is null && home is not null && ch.Ship == home.Ship )
{
	var d = SpaceBox.DockZone.Find( scene, home.WorldPosition );
	ch.MoveAboard( d.Station, d.Entry );
	await GameTask.DelayRealtimeSeconds( 6f );
	r["after stepping off"] = new { TaxiLeft = !home.IsValid(), OnShip = ch.Ship?.GameObject.Name };
	return r;
}

if ( log.Current is null )
{
	var board = scene.GetAllComponents<SpaceBox.QuestBoard>().FirstOrDefault();
	var station = board.Station;
	var interior = station.GetComponentInChildren<SpaceBox.ShipInterior>();
	if ( ch.Ship != station ) ch.MoveAboard( station );
	var bp = interior.ToShipLocal( board.GameObject ).Position;
	ch.LocalPosition = new Vector3( bp.x - 90, bp.y - 90, interior.FloorHeight );
	await GameTask.DelayRealtimeSeconds( 1f );
	r["accept"] = board.Accept( ch, raid );
	await GameTask.DelayRealtimeSeconds( 0.5f );
	taxi = log.Taxi;
	r["taxi"] = new { taxi?.GameObject.Name, Driver = taxi?.Driver?.GameObject.Name, DriverTalk = taxi?.Driver?.CanTalk, Convo = SpaceBox.Dialogue.PickConversation( taxi.Driver, ch, 1 )?.ResourcePath };
	r["status"] = Status();
	return r;
}

if ( taxi?.State == SpaceBox.TaxiState.Waiting )
{
	var airlock = taxi.Ship.GetComponentInChildren<SpaceBox.Airlock>();
	r["can board"] = airlock.CanEnterFromOutside( ch );
	ch.MoveAboard( taxi.Ship, airlock.GameObject );
	await GameTask.DelayRealtimeSeconds( 0.5f );
	r["aboard"] = Status();
	await Choose( "start", 0 );
	await GameTask.DelayRealtimeSeconds( 3f );
	r["going"] = Status();
	return r;
}

if ( taxi?.State == SpaceBox.TaxiState.AtTarget && !taxi.Cleared )
{
	var station = taxi.TargetStation;
	var dock = SpaceBox.DockZone.Find( scene, taxi.WorldPosition );
	r["docked"] = new { Dock = dock?.DisplayName, Station = station?.GameObject.Name, DockedAirlock = taxi.Ship.GetComponentInChildren<SpaceBox.Airlock>()?.DockedStation?.DisplayName };
	ch.MoveAboard( station, dock?.Entry );
	await GameTask.DelayRealtimeSeconds( 1f );
	var pirates = station.GetComponentsInChildren<SpaceBox.NpcCharacter>().Where( n => n.IsPirate && !n.IsDead ).ToList();
	r["pirates"] = pirates.Count;
	foreach ( var p in pirates.Take( 12 ) ) { p.ApplyDamage( 1000, ch.GameObject ); await GameTask.DelayRealtimeSeconds( 0.05f ); }
	await GameTask.DelayRealtimeSeconds( 0.5f );
	r["cleared"] = Status();
	return r;
}

if ( taxi?.State == SpaceBox.TaxiState.AtTarget && taxi.Cleared )
{
	int credits0 = inv.Credits;
	var dock = SpaceBox.DockZone.Find( scene, taxi.WorldPosition );
	var dockLock = dock?.GetComponentInChildren<SpaceBox.Airlock>();
	r["dock airlock offers"] = dockLock?.ShipInMyDock( ch )?.GameObject.Name;
	ch.MoveAboard( taxi.Ship, taxi.Ship.GetComponentInChildren<SpaceBox.Airlock>().GameObject );
	await GameTask.DelayRealtimeSeconds( 0.5f );
	r["back aboard"] = Status();
	await Choose( "start", 1 );
	r["paid"] = inv.Credits - credits0;
	r["leaving"] = Status();
	return r;
}

r["status"] = Status();
return r;
