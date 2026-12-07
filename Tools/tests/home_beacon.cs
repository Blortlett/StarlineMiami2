// Home pointer + door ring (HomeBeacon). PLAY MODE (Station start, offline), a few seconds after play_start.
// Expect:
//  - inside your home: no pointer, ring hidden;
//  - stepped out: still hidden for the first 3 s, then the pointer (PlayerHud.HomeMarker) and the ring show;
//  - the ring sits just outside the street door; walking up to it hides both.
// Leaves you standing near your door (for a camera_screenshot) with the ring showing.
var scene = Game.ActiveScene;
var me = SpaceBox.PlayerCharacter.Local;
if ( me is null ) return "Need play mode";
var home = SpaceBox.PlayerPilot.Local?.HomeHouse;
if ( home is null ) return "No home house";
var r = new System.Collections.Generic.Dictionary<string, object>();
async Task Settle( float s ) => await GameTask.DelayRealtimeSeconds( s );
var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
var hud = scene.GetAllComponents<SpaceBox.PlayerHud>().First();
bool Pointer() => hud.GetType().GetField( "HomeMarker", flags ).GetValue( hud ) is not null;
var beacon = scene.GetAllComponents<SpaceBox.HomeBeacon>().FirstOrDefault();
bool Ring() => beacon is not null && (bool)typeof( SpaceBox.HomeBeacon ).GetField( "_shown", flags ).GetValue( beacon );
void Go( Vector2 p ) => me.LocalPosition = new Vector3( p.x, p.y, me.LocalPosition.z );

r["home"] = home.DisplayName;
r["street door"] = $"{home.StreetDoor} ({home.DoorName( home.StreetDoor )})";
r["beacon exists"] = beacon is not null;

Go( home.RoomPoint( home.BackRoom ) );
await Settle( 0.5f );
r["inside: pointer / ring"] = $"{Pointer()} / {Ring()}";

var spot = home.OutsidePoint( home.StreetDoor, SpaceBox.HomeBeacon.DoorOffset );
var outward = (spot - home.DoorPoint( home.StreetDoor )).Normal;
Go( spot + outward * 500f );
await Settle( 1f );
r["out 1s: pointer / ring"] = $"{Pointer()} / {Ring()}";
await Settle( 2.6f );
r["out 3.6s: pointer / ring"] = $"{Pointer()} / {Ring()}";
r["ring pos (local)"] = beacon is null ? "-" : $"{spot} vs beacon {beacon.WorldPosition}";

Go( spot + outward * 40f );
await Settle( 0.3f );
r["at the door: pointer / ring"] = $"{Pointer()} / {Ring()}";

Go( spot + outward * 260f );
await Settle( 0.6f );
return r;
