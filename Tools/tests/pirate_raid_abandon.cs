// Pirate raid: abandoning. PLAY MODE (Station start, offline or as host). Expect:
//  - abandoned with nobody aboard: the taxi goes at once;
//  - abandoned with you aboard (still docked at home): it stays (Home) until you step off, then leaves within ~5 s.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
System.Array.Copy( SpaceBox.QuestCatalog.Build(), SpaceBox.QuestCatalog.Listings, SpaceBox.QuestCatalog.Listings.Length );
var log = SpaceBox.QuestLog.For( pilot );
if ( log.Current is not null ) log.Abandon();
var raid = SpaceBox.QuestCatalog.Listings.First( q => q.Kind == SpaceBox.QuestKind.PirateRaid );
var board = scene.GetAllComponents<SpaceBox.QuestBoard>().First();
var station = board.Station;
if ( ch.Ship != station ) ch.MoveAboard( station );
await GameTask.DelayRealtimeSeconds( 0.5f );

r["accept 1"] = log.Accept( raid, station );
var t1 = log.Taxi;
log.Abandon();
await GameTask.DelayRealtimeSeconds( 0.3f );
r["empty abandon: gone"] = !t1.IsValid();

r["accept 2"] = log.Accept( raid, station );
var t2 = log.Taxi;
ch.MoveAboard( t2.Ship, t2.Ship.GetComponentInChildren<SpaceBox.Airlock>().GameObject );
await GameTask.DelayRealtimeSeconds( 0.5f );
log.Abandon();
await GameTask.DelayRealtimeSeconds( 6f );
r["aboard abandon"] = new { Valid = t2.IsValid(), State = t2.IsValid() ? t2.State.ToString() : null };
var d = SpaceBox.DockZone.Find( scene, t2.WorldPosition );
ch.MoveAboard( d.Station, d.Entry );
await GameTask.DelayRealtimeSeconds( 6f );
r["stepped off: gone"] = !t2.IsValid();
return r;
