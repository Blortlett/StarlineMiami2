// Bounty board + Evict the Homeless. PLAY MODE (Station start, offline or as host). Returns a result object.
// Expect:
//  - accepted at the board (far from the slums, hall empty): 2-3 fresh homeless in one Ring SE ruin, all targets, house Evicting;
//  - going to the slums (hall fills): the spawner puts nobody else in that house, the targets are still there;
//  - killing them all as the player: paid exactly the payout, no crime, quest cleared, house no longer Evicting;
//  - accepted again with the hall full: the house's existing squatters are adopted (no new ones), abandoning despawns them.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();

var board = scene.GetAllComponents<SpaceBox.QuestBoard>().FirstOrDefault();
if ( board is null ) return "No board";
var station = board.Station;
var interior = station.GetComponentInChildren<SpaceBox.ShipInterior>();
if ( ch.Ship != station ) ch.MoveAboard( station );
var bp = interior.ToShipLocal( board.GameObject ).Position;
ch.LocalPosition = new Vector3( bp.x - 90, bp.y - 90, interior.FloorHeight );
await GameTask.DelayRealtimeSeconds( 3f );

System.Array.Copy( SpaceBox.QuestCatalog.Build(), SpaceBox.QuestCatalog.Listings, SpaceBox.QuestCatalog.Listings.Length );   // hotload keeps the old static
var log = SpaceBox.QuestLog.For( pilot );
if ( log.Current is not null ) log.Abandon();
var spawner = scene.GetAllComponents<SpaceBox.CivilianSpawner>().First();
var evict = SpaceBox.QuestCatalog.Listings.First( q => q.Kind == SpaceBox.QuestKind.EvictHomeless );
int credits0 = inv.Credits;
r["accept"] = board.Accept( ch, evict );
await GameTask.DelayRealtimeSeconds( 0.5f );
var house = log.House;
var targets = log.Gang.ToList();
r["picked"] = new
{
	House = house?.DisplayName, house?.State, house?.Evicting, log.Total, log.Remaining,
	AllHomeless = targets.All( n => n.IsHomeless && n.HomeHouse == house ),
	Tracked = log.Tracked?.Title, Giver = log.Tracked?.Giver, Markers = log.Tracked?.Targets?.Invoke().Count(),
};

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await GameTask.DelayRealtimeSeconds( 8f );
r["hall full"] = new
{
	SpawnerInHouse = spawner.Civilians.Count( c => c.HomeHouse == house ),
	TargetsAlive = targets.Count( n => n.IsValid() && !n.IsDead ),
	SpawnerHomeless = spawner.Civilians.Count( c => c.IsHomeless && c.Ship == station ),
};

var wanted = pilot.GetComponent<SpaceBox.Wanted>();
int crimes0 = wanted?.Crimes ?? 0;
foreach ( var n in targets ) if ( n.IsValid() ) n.ApplyDamage( 1000, ch.GameObject );
await GameTask.DelayRealtimeSeconds( 0.5f );
r["done"] = new { Paid = inv.Credits - credits0, Active = log.Current?.Title, Crimes = (wanted?.Crimes ?? 0) - crimes0, Evicting = house?.Evicting };

// Again, with the hall populated: adopt the existing squatters, then abandon.
var before = spawner.Civilians.Where( c => c.IsHomeless && c.Ship == station ).ToList();
r["accept 2"] = log.Accept( evict, station );
var t2 = log.Gang.ToList();
r["adopted"] = new
{
	Count = t2.Count, FromSpawner = t2.Count( before.Contains ),
	StillSpawners = spawner.Civilians.Count( c => t2.Contains( c ) ),
};
log.Abandon();
await GameTask.DelayRealtimeSeconds( 0.3f );
r["abandoned"] = new { Left = t2.Count( n => n.IsValid() ), Active = log.Current?.Title, Evicting = t2.FirstOrDefault()?.HomeHouse?.Evicting };
return r;
