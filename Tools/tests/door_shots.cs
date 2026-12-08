// Closed house doors stop shots and sight lines. PLAY MODE (Station start, offline), a few seconds after play_start.
// Expect, for a lived house's front door with nobody near it:
//  - plain ClipSegment (walking walls) goes through the doorway: no hit before the door;
//  - ClipShot stops at the door (fraction ~0.45-0.5);
//  - with the player standing in the doorway (on the inside, so the lock lets them out) the door is open and ClipShot
//    passes it like ClipSegment;
//  - an inside door (between rooms) also blocks when nobody is near.
var scene = Game.ActiveScene;
var me = SpaceBox.PlayerCharacter.Local;
if ( me is null ) return "Need play mode";
var interior = me.Interior;
var r = new System.Collections.Generic.Dictionary<string, object>();
var savedPos = me.LocalPosition;

var houses = SpaceBox.StationHouse.In( interior.Ship ).Where( h => h.Lockable && h.FrontDoor >= 0 ).ToList();
r["lockable houses"] = houses.Count;
var home = houses.FirstOrDefault( h => SpaceBox.CharacterBase.All.All( c => c == me || (new Vector2( c.LocalPosition.x, c.LocalPosition.y ) - h.DoorPoint( h.FrontDoor )).Length > 300f ) );
if ( home is null ) return r;
r["house"] = home.DisplayName;

(Vector2 a, Vector2 b, Vector2 inward) Across( int door )
{
	var d = home.DoorPoint( door );
	float ang = home.DoorAlong[door].DegreeToRadian();
	var inward = new Vector2( -MathF.Sin( ang ), MathF.Cos( ang ) );
	if ( Vector2.Dot( inward, home.Center2 - d ) < 0f ) inward = -inward;
	return (d - inward * 100f, d + inward * 100f, inward);
}

// Move the player well away first.
me.LocalPosition = new Vector3( savedPos.x + 5000f, savedPos.y, savedPos.z );
var (fa, fb, fin) = Across( home.FrontDoor );
var walk = interior.ClipSegment( fa, fb );
var shot = interior.ClipShot( fa, fb );
r["front: walk clip"] = $"{walk.Hit} {walk.Fraction:0.00}";
r["front: shot clip (nobody near)"] = $"{shot.Hit} {shot.Fraction:0.00}";

// Player inside, in the doorway: open.
var spot = home.DoorPoint( home.FrontDoor ) + fin * 40f;
me.LocalPosition = new Vector3( spot.x, spot.y, savedPos.z );
var open = interior.ClipShot( fa, fb );
r["front: shot clip (player at door)"] = $"{open.Hit} {open.Fraction:0.00}";

// An inside door.
me.LocalPosition = new Vector3( savedPos.x + 5000f, savedPos.y, savedPos.z );
int inner = Enumerable.Range( 0, home.Doors.Count ).FirstOrDefault( i => !home.IsOutsideDoor( i ), -1 );
if ( inner >= 0 )
{
	var (ia, ib, _) = Across( inner );
	r["inner: walk clip"] = interior.ClipSegment( ia, ib ).Hit;
	var s = interior.ClipShot( ia, ib );
	r["inner: shot clip"] = $"{s.Hit} {s.Fraction:0.00}";
}

me.LocalPosition = savedPos;
return r;
