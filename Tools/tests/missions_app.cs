// Missions program on the station computer. PLAY MODE (Station start), a few seconds after play_start. Returns a result object.
// Expect:
//  - station and ship computers list the missions app; a ship computer's MissionStation is the station whose dock the
//    ship is parked in (null in open space); it opens one window, and "missions" in a terminal opens it too;
//  - Accept through the computer starts Take Out Local Gang on this station (QuestLog.RequestAccept with the computer);
//  - the window is left open for a screenshot.
var scene = Game.ActiveScene;
var ch = SpaceBox.PlayerPilot.Local?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();

var pc = scene.GetAllComponents<SpaceBox.StationComputer>().FirstOrDefault();
r["computer"] = pc.IsValid();
if ( pc is null ) return r;
r["has missions"] = pc.Has( SpaceBox.ComputerApps.Missions );
var shipPcs = scene.GetAllComponents<SpaceBox.ShipComputer>().ToList();
r["ship computers have it"] = shipPcs.Count > 0 && shipPcs.All( s => s.Has( SpaceBox.ComputerApps.Missions ) );
r["ship computer stations"] = string.Join( ", ", shipPcs.Select( s => $"{s.Ship?.DisplayName}: {(s.MissionStation?.DisplayName ?? "not docked")}" ) );

var station = pc.Station;
var interior = station.GetComponentInChildren<SpaceBox.ShipInterior>();
if ( ch.Ship != station ) ch.MoveAboard( station );
var cp = interior.ToShipLocal( pc.GameObject ).Position;
ch.LocalPosition = new Vector3( cp.x + 70, cp.y, interior.FloorHeight );
await Task.Delay( 300 );
if ( ch.OpenComputer != pc ) pc.Interact( ch );
await Task.Delay( 100 );

var d = pc.Desktop;
if ( !d.Authed ) { d.Login( "guest" ); for ( int i = 0; i < 40 && !d.Authed; i++ ) await Task.Delay( 25 ); }
foreach ( var w in d.Windows.ToList() ) d.Close( w );
var term = d.Open( "terminal" ).Terminal;
d.Run( term, "missions" );
for ( int i = 0; i < 40 && term.Waiting; i++ ) await Task.Delay( 25 );
r["launched from terminal"] = d.Windows.Count( w => w.App == SpaceBox.ComputerApps.Missions ) == 1;
d.Open( "missions" );
r["single window"] = d.Windows.Count( w => w.App == SpaceBox.ComputerApps.Missions ) == 1;

var log = SpaceBox.QuestLog.For( SpaceBox.PlayerPilot.Local );
if ( log.Current is not null ) { log.RequestAbandon(); await Task.Delay( 300 ); }
var gang = SpaceBox.QuestCatalog.Listings.First( q => q.Kind == SpaceBox.QuestKind.LocalGang );
log.RequestAccept( pc.GameObject, System.Array.IndexOf( SpaceBox.QuestCatalog.Listings, gang ) );
await Task.Delay( 500 );
r["accepted"] = log.Current == gang;
r["house"] = log.House?.DisplayName;
log.RequestAbandon();
await Task.Delay( 300 );
r["abandoned"] = log.Current is null;

foreach ( var w in d.Windows.Where( w => w.App != SpaceBox.ComputerApps.Missions ).ToList() ) d.Close( w );
return r;
