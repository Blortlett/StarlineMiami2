// Home Security program on a house computer. PLAY MODE (Station start, offline), a few seconds after play_start.
// Expect:
//  - your home's computer finds its house and lists Home Security; the plain hub computer doesn't;
//  - the house has a room box per room (setup_station.py RoomBoxes);
//  - unlocking the front door lets a stranger through that doorway (the gate is gone) while the house stays locked;
//    locking it again shuts it;
//  - the window is left open on the plan with the front door selected, for a screenshot.
var scene = Game.ActiveScene;
var pilot = scene.GetAllComponents<SpaceBox.PlayerPilot>().FirstOrDefault( p => !p.IsProxy );
var me = SpaceBox.PlayerCharacter.Local;
if ( me is null || pilot is null ) return "Need play mode";
var locks = SpaceBox.HouseLocks.Of( scene );
var r = new System.Collections.Generic.Dictionary<string, object>();
async Task Settle( float s ) => await GameTask.DelayRealtimeSeconds( s );

var home = pilot.HomeHouse;
r["home"] = home?.DisplayName;
if ( !home.IsValid() ) return r;
r["room boxes"] = $"{home.RoomBoxes.Count}/{home.Rooms.Count}";
r["roles"] = string.Join( ", ", Enumerable.Range( 0, home.Rooms.Count ).Select( home.RoomName ) );

var computers = scene.GetAllComponents<SpaceBox.StationComputer>().ToList();
var pc = computers.FirstOrDefault( c => c.House == home );
r["home computer"] = pc?.GameObject.Name;
r["home computer has homesec"] = pc?.Has( SpaceBox.ComputerApps.HomeSecurity );
r["computers with homesec"] = $"{computers.Count( c => c.Has( SpaceBox.ComputerApps.HomeSecurity ) )}/{computers.Count}";
r["houseless computers"] = string.Join( ", ", computers.Where( c => !c.House.IsValid() ).Select( c => c.GameObject.Name ) );
if ( pc is null ) return r;

await Settle( 2.5f );
int front = home.FrontDoor;
r["doors"] = string.Join( ", ", Enumerable.Range( 0, home.Doors.Count ).Select( i => $"{i}:{home.DoorName( i )}{(home.IsOutsideDoor( i ) ? "*" : "")}" ) );
r["front locked at start"] = locks.IsDoorLocked( home, front );

// Stand at the computer and use it.
var interior = me.Interior;
var cp = interior.ToShipLocal( pc.GameObject ).Position;
var roomMid = home.RoomPoint( home.RoomAt( new Vector2( cp.x, cp.y ) ) );
var stand = new Vector2( cp.x, cp.y ) + (roomMid - new Vector2( cp.x, cp.y )).Normal * 60f;      // in front of the desk
me.LocalPosition = new Vector3( stand.x, stand.y, interior.FloorHeight );
await Settle( 0.3f );
if ( me.OpenComputer != pc ) pc.Interact( me );
r["distance to computer"] = (me.WorldPosition - pc.WorldPosition).WithZ( 0 ).Length;

var inv = SpaceBox.PlayerInventory.Local;
var walker = scene.GetAllComponents<SpaceBox.NpcCharacter>().FirstOrDefault( n => n.Civ == SpaceBox.NpcCharacter.CivRole.Walker && !n.IsDead );
var door = home.DoorPoint( front );
float Push() => walker.IsValid() ? (interior.ResolveCircle( door, 16f, walker ) - door).Length : -1f;
r["stranger pushed (locked)"] = Push();

inv.RequestDoorLock( pc.GameObject, front, false );
await Settle( 0.3f );
r["front locked after unlock"] = locks.IsDoorLocked( home, front );
r["house still locked"] = locks.IsLocked( home );
r["stranger pushed (unlocked)"] = Push();
var other = Enumerable.Range( 0, home.Doors.Count ).FirstOrDefault( i => i != front && home.IsOutsideDoor( i ), -1 );
r["other outside door still locked"] = other < 0 ? "no other" : locks.IsDoorLocked( home, other );

inv.RequestDoorLock( pc.GameObject, front, true );
await Settle( 0.3f );
r["front locked after relock"] = locks.IsDoorLocked( home, front );
r["stranger pushed (relocked)"] = Push();

// Leave the window open for a screenshot.
var d = pc.Desktop;
d.EnsureAccounts();
for ( int i = 0; i < 80 && !d.Authed; i++ ) await Settle( 0.05f );
r["auto logged in"] = d.Authed;
foreach ( var w in d.Windows.ToList() ) d.Close( w );
d.Open( "homesec" );
r["windows"] = string.Join( ", ", d.Windows.Select( w => w.App.Id ) );
return r;
