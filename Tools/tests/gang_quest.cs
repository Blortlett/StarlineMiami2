// Quest board + Take Out Local Gang. PLAY MODE (Station start), a few seconds after play_start. Returns a result object.
// Expect:
//  - the station has 76 StationHouses and a QuestBoard (mission broker);
//  - opening the board sets OpenQuestBoard; placeholders can't be accepted;
//  - accepting the gang quest spawns 3-4 hostile NPCs in one house (exactly one Rifle), Remaining == Total;
//  - after a few seconds some have moved (patrolling) and all are still inside their house;
//  - standing in the house, the player gets shot (health drops) and shooting gang members is no crime;
//  - killing them all pays exactly the payout, clears the quest and drops guns + rounds as pickups.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();

var board = scene.GetAllComponents<SpaceBox.QuestBoard>().FirstOrDefault();
var station = board?.Station;
r["houses"] = SpaceBox.StationHouse.In( station ).Count();
r["board"] = board.IsValid();
if ( board is null ) return r;
var interior = station.GetComponentInChildren<SpaceBox.ShipInterior>();
if ( ch.Ship != station ) ch.MoveAboard( station );

// Walk up to the broker and press E (Interact).
var bp = interior.ToShipLocal( board.GameObject ).Position;
ch.LocalPosition = new Vector3( bp.x - 90, bp.y - 90, interior.FloorHeight );
await Task.Delay( 200 );
board.Interact( ch );
r["open"] = ch.OpenQuestBoard == board;

var log = SpaceBox.QuestLog.For( pilot );
r["placeholder accept"] = board.Accept( ch, SpaceBox.QuestCatalog.Listings.First( q => !q.Available ) );
int credits0 = inv.Credits;
var gangQuest = SpaceBox.QuestCatalog.Listings.First( q => q.Kind == SpaceBox.QuestKind.LocalGang );
r["accept"] = board.Accept( ch, gangQuest );
r["second accept"] = board.Accept( ch, gangQuest );
var house = log.House;
r["house"] = house?.DisplayName;
r["gang"] = new { log.Total, log.Remaining, Rifles = log.Gang.Count( n => n.Weapon == SpaceBox.Items.RustyRifle ), AllHostile = log.Gang.All( n => n.IsHostile ) };
await Task.Delay( 2500 );   // wait for the screenshot of the board
var start = log.Gang.Select( n => n.LocalPosition ).ToList();
ch.OpenQuestBoard = null;

await Task.Delay( 5000 );
r["patrol"] = new
{
	Moved = log.Gang.Select( ( n, i ) => (n.LocalPosition - start[i]).WithZ( 0 ).Length ).Count( d => d > 40f ),
	InHouse = log.Gang.Count( n => house.Contains( new Vector2( n.LocalPosition.x, n.LocalPosition.y ) ) ),
	States = log.Gang.Select( n => n.Gang.ToString() ).ToArray(),
};

// Walk in the front door: stand in the house's first room with god-ish health and see if they shoot.
ch.MaxHealth = 100000; ch.Health = 100000;
var rp = house.RoomPoint( 0 );
ch.LocalPosition = new Vector3( rp.x, rp.y, interior.FloorHeight );
await Task.Delay( 6000 );
r["fight"] = new { PlayerHurt = 100000 - ch.Health, States = log.Gang.Select( n => n.Gang.ToString() ).ToArray(), Shots = log.Gang.Sum( n => n.ShotsFired ) };

// Kill them all (as the player, so the crime rule runs).
var wanted = pilot.GetComponent<SpaceBox.Wanted>();
int crimes0 = wanted?.Crimes ?? 0;
foreach ( var n in log.Gang.ToList() ) n.ApplyDamage( 1000, ch.GameObject );
await Task.Delay( 500 );
r["done"] = new
{
	Paid = inv.Credits - credits0,
	Active = log.Current?.Title,
	log.Completed,
	Crimes = (wanted?.Crimes ?? 0) - crimes0,
	Pickups = station.GetComponentsInChildren<SpaceBox.Pickup>().Count( p => p.WorldPosition.Distance( station.WorldTransform.PointToWorld( house.Center ) ) < 900 ),
	HouseFree = !house.Occupied,
};
ch.MaxHealth = 100; ch.Health = 100;
return r;
