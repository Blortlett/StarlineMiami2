using System;

namespace SpaceBox;

/// <summary>
/// A walkable patch of the pirate station that NPCs live in: one house in a housing hallway, or the whole lab maze.
/// Written by Tools/setup_pirate_station.py. Each room is a slice of the ring (<see cref="RoomBoxes"/>); each doorway
/// joins two rooms (<see cref="DoorRooms"/>, -1 = outside the zone). All ship-local (the station's Interior has an
/// identity transform). <see cref="PirateStationSpawner"/> fills zones with pirates and scientists, who walk them
/// spot → doorway → spot (<see cref="Route"/>), with no pathfinding beyond this door graph.
///
/// Deliberately not a <see cref="StationHouse"/>: those bring civilians, police, quests and house locks with them.
/// </summary>
[Title( "Patrol Zone" ), Category( "SpaceBox" ), Icon( "route" )]
public class PatrolZone : Component
{
	/// <summary>"house", "lab", "workshop", or "open" (the ruins: one big room with no doorways, where everyone keeps to
	/// their own patch).</summary>
	[Property] public string Kind { get; set; }

	/// <summary>Each room's span: x/y = start/end angle round the station (degrees), z/w = inner/outer radius. A later room
	/// wins over an earlier one it lies inside (a back room walled off in a corner of a bigger room).</summary>
	[Property] public List<Vector4> RoomBoxes { get; set; } = new();

	/// <summary>Middle of each doorway (ship-local).</summary>
	[Property] public List<Vector3> Doors { get; set; } = new();

	/// <summary>The two rooms each door joins: door i joins DoorRooms[2i] and DoorRooms[2i+1]. -1 = outside the zone.</summary>
	[Property] public List<int> DoorRooms { get; set; } = new();

	public const int Outside = -1;

	public bool IsLab => Kind == "lab";
	public bool IsOpen => Kind == "open";

	public Ship Ship => GetComponentInParent<Ship>();

	public int RoomCount => RoomBoxes.Count;

	public Vector2 DoorPoint( int door ) => new( Doors[door].x, Doors[door].y );

	/// <summary>The room a ship-local point is in, or <see cref="Outside"/>.</summary>
	public int RoomAt( Vector2 p )
	{
		float r = p.Length;
		float a = MathF.Atan2( p.y, p.x ).RadianToDegree();
		for ( int i = RoomBoxes.Count - 1; i >= 0; i-- )
		{
			var b = RoomBoxes[i];
			if ( r < b.z || r > b.w ) continue;
			if ( Wrap( a - b.x ) <= Wrap( b.y - b.x ) ) return i;
		}
		return Outside;
	}

	/// <summary>The room a point is in, or else the room whose middle is nearest (someone standing in a doorway).</summary>
	public int NearestRoom( Vector2 p )
	{
		int at = RoomAt( p );
		if ( at != Outside || RoomBoxes.Count == 0 ) return at;
		int best = 0;
		for ( int i = 1; i < RoomBoxes.Count; i++ )
			if ( (RoomMiddle( i ) - p).LengthSquared < (RoomMiddle( best ) - p).LengthSquared ) best = i;
		return best;
	}

	/// <summary>A room's middle (its box's centre; may be under furniture - walk to <see cref="Spot"/>s instead).</summary>
	public Vector2 RoomMiddle( int room )
	{
		var b = RoomBoxes[room];
		float a = ((b.x + Wrap( b.y - b.x ) * 0.5f)).DegreeToRadian();
		float r = (b.z + b.w) * 0.5f;
		return new Vector2( MathF.Cos( a ), MathF.Sin( a ) ) * r;
	}

	/// <summary>Doorways of a room (indices into <see cref="Doors"/>), outside ones included.</summary>
	public IEnumerable<int> DoorsOf( int room )
	{
		for ( int d = 0; d < Doors.Count && 2 * d + 1 < DoorRooms.Count; d++ )
			if ( DoorRooms[2 * d] == room || DoorRooms[2 * d + 1] == room ) yield return d;
	}

	/// <summary>Rooms next door to <paramref name="room"/> (through a doorway, not outside).</summary>
	public IEnumerable<int> Neighbours( int room ) => DoorsOf( room )
		.Select( d => DoorRooms[2 * d] == room ? DoorRooms[2 * d + 1] : DoorRooms[2 * d] )
		.Where( r => r != Outside ).Distinct();

	// ───────────────────────────── Spots ─────────────────────────────

	/// <summary>A place to stand in a room: clear of walls and furniture, and in a straight line from at least one doorway
	/// of the room (<see cref="Route"/> goes round furniture via another spot where it must). <see cref="Facing"/> points at the nearest
	/// furniture or wall within reach (a "work" spot), else is null.</summary>
	public readonly record struct Spot( Vector2 At, Vector2? Facing );

	readonly Dictionary<int, List<Spot>> _spots = new();
	ShipInterior _interior;

	/// <summary>The room's standing spots (worked out on first use; needs the interior's walls built). Never empty:
	/// a room with no clear spot gets its middle.</summary>
	public List<Spot> Spots( int room )
	{
		if ( _spots.TryGetValue( room, out var list ) ) return list;
		_interior ??= Ship?.GetComponentInChildren<ShipInterior>();
		list = FindSpots( room );
		_spots[room] = list;
		return list;
	}

	public Spot RandomSpot( int room, Random rng )
	{
		var s = Spots( room );
		return s[rng.Next( s.Count )];
	}

	/// <summary>Work spots only (facing furniture), or any spot if the room has none.</summary>
	public Spot RandomWorkSpot( int room, Random rng )
	{
		var s = Spots( room );
		var work = s.Where( x => x.Facing is not null ).ToList();
		return work.Count > 0 ? work[rng.Next( work.Count )] : s[rng.Next( s.Count )];
	}

	const float Clearance = 24f;     // NPC radius 16 + a bit

	List<Spot> FindSpots( int room )
	{
		var result = new List<Spot>();
		var interior = _interior;
		if ( !interior.IsValid() ) { result.Add( new Spot( RoomMiddle( room ), null ) ); return result; }

		var b = RoomBoxes[room];
		var doors = DoorsOf( room ).Select( d => Inside( d, room ) ).ToList();
		var rng = new Random( room * 7919 + (int)(b.x * 10f) );
		float span = Wrap( b.y - b.x );
		float area = span.DegreeToRadian() * (b.z + b.w) * 0.5f * (b.w - b.z);
		int want = Math.Clamp( (int)(area / 60000f), 10, 90 );       // big open ground gets many more
		for ( int tries = 0; tries < want * 16 && result.Count < want; tries++ )
		{
			float a = (b.x + span * rng.Float( 0.08f, 0.92f )).DegreeToRadian();
			float r = b.z + 40f + (b.w - b.z - 80f) * rng.Float( 0f, 1f );
			var p = new Vector2( MathF.Cos( a ), MathF.Sin( a ) ) * r;
			if ( RoomAt( p ) != room ) continue;
			if ( (interior.ResolveCircle( p, Clearance ) - p).LengthSquared > 0.25f ) continue;   // in or touching something
			if ( result.Any( s => (s.At - p).LengthSquared < 90f * 90f ) ) continue;            // spread them out
			if ( doors.Count > 0 && !doors.Any( d => ClearPath( interior, d, p ) ) ) continue;
			result.Add( new Spot( p, Facing( interior, p ) ) );
		}
		if ( result.Count == 0 ) result.Add( new Spot( RoomMiddle( room ), null ) );
		return result;
	}

	/// <summary>A point just inside <paramref name="room"/> from doorway <paramref name="door"/> (where you are once through).</summary>
	public Vector2 Inside( int door, int room )
	{
		var d = DoorPoint( door );
		var toRoom = RoomMiddle( room ) - d;
		return toRoom.LengthSquared > 1f ? d + toRoom.Normal * 30f : d;
	}

	/// <summary>Can someone walk straight from a to b without bumping into anything?</summary>
	public bool CanWalk( Vector2 a, Vector2 b )
	{
		_interior ??= Ship?.GetComponentInChildren<ShipInterior>();
		return !_interior.IsValid() || ClearPath( _interior, a, b );
	}

	/// <summary>A body-wide straight walk from a to b hits nothing (centre line and both shoulders).</summary>
	static bool ClearPath( ShipInterior interior, Vector2 a, Vector2 b )
	{
		var d = b - a;
		if ( d.LengthSquared < 1f ) return true;
		var side = new Vector2( -d.y, d.x ).Normal * 16f;
		return !interior.ClipSegment( a, b ).Hit && !interior.ClipSegment( a + side, b + side ).Hit && !interior.ClipSegment( a - side, b - side ).Hit;
	}

	/// <summary>Direction of the nearest thing within arm's reach of a spot (8 probes), or null.</summary>
	static Vector2? Facing( ShipInterior interior, Vector2 p )
	{
		Vector2? best = null; float bestF = 1f;
		for ( int i = 0; i < 8; i++ )
		{
			float a = i * MathF.PI / 4f;
			var dir = new Vector2( MathF.Cos( a ), MathF.Sin( a ) );
			var hit = interior.ClipSegment( p, p + dir * 70f );
			if ( hit.Hit && hit.Fraction < bestF ) { bestF = hit.Fraction; best = dir; }
		}
		return best;
	}

	// ───────────────────────────── Routes ─────────────────────────────

	/// <summary>
	/// Waypoints from <paramref name="start"/> (in room <paramref name="from"/>) to <paramref name="goal"/> in room
	/// <paramref name="to"/>: for every doorway on the way, a point just before it, the doorway, a point just after; then
	/// the goal. Where furniture stands in the way of a straight walk across a room, a spot that sees both ends goes in
	/// between. Breadth-first over the door graph (never through <see cref="Outside"/>); null if there's no way.
	/// </summary>
	public List<Vector2> Route( int from, int to, Vector2 start, Vector2 goal )
	{
		var path = new List<Vector2>();
		if ( from == Outside || to == Outside ) return null;
		var pos = start;
		int room = from;
		void Leg( Vector2 next )
		{
			path.AddRange( Via( room, pos, next ) );
			path.Add( next );
			pos = next;
		}
		if ( from != to )
		{
			int n = RoomBoxes.Count;
			var prevDoor = new int[n];
			var prevRoom = new int[n];
			Array.Fill( prevDoor, -2 );
			prevDoor[from] = -1;
			var queue = new Queue<int>();
			queue.Enqueue( from );
			while ( queue.Count > 0 )
			{
				int at = queue.Dequeue();
				if ( at == to ) break;
				for ( int d = 0; d < Doors.Count && 2 * d + 1 < DoorRooms.Count; d++ )
				{
					int a = DoorRooms[2 * d], b = DoorRooms[2 * d + 1];
					int next = a == at ? b : b == at ? a : Outside;
					if ( next == Outside || next >= n || prevDoor[next] != -2 ) continue;
					prevDoor[next] = d; prevRoom[next] = at;
					queue.Enqueue( next );
				}
			}
			if ( prevDoor[to] == -2 ) return null;

			var hops = new List<(int door, int fromRoom, int toRoom)>();
			for ( int at = to; prevDoor[at] >= 0; at = prevRoom[at] ) hops.Add( (prevDoor[at], prevRoom[at], at) );
			hops.Reverse();
			foreach ( var (door, a, b) in hops )
			{
				Leg( Inside( door, a ) );
				path.Add( DoorPoint( door ) );
				path.Add( Inside( door, b ) );
				pos = Inside( door, b );
				room = b;
			}
		}
		Leg( goal );
		return path;
	}

	static readonly List<Vector2> NoVia = new();

	/// <summary>When the straight walk from <paramref name="a"/> to <paramref name="b"/> across <paramref name="room"/> is
	/// blocked: one spot of the room that sees both, else (rooms with doorways) two spots in a row (round a storage rack).
	/// Empty if the walk is clear, or nothing better was found.</summary>
	List<Vector2> Via( int room, Vector2 a, Vector2 b )
	{
		var interior = _interior ??= Ship?.GetComponentInChildren<ShipInterior>();
		if ( !interior.IsValid() || ClearPath( interior, a, b ) ) return NoVia;
		var spots = Spots( room ).Select( s => s.At ).OrderBy( s => (s - a).Length + (s - b).Length ).ToList();
		foreach ( var s in spots )
			if ( ClearPath( interior, a, s ) && ClearPath( interior, s, b ) ) return new List<Vector2> { s };
		if ( IsOpen ) return NoVia;
		var fromA = spots.Where( s => ClearPath( interior, a, s ) ).ToList();
		var toB = spots.Where( s => ClearPath( interior, s, b ) ).ToList();
		(Vector2, Vector2)? best = null; float bestLen = float.MaxValue;
		foreach ( var s1 in fromA )
			foreach ( var s2 in toB )
			{
				float len = (s1 - a).Length + (s2 - s1).Length + (b - s2).Length;
				if ( len < bestLen && ClearPath( interior, s1, s2 ) ) { bestLen = len; best = (s1, s2); }
			}
		return best is (Vector2 p, Vector2 q) ? new List<Vector2> { p, q } : NoVia;
	}

	/// <summary>The room of the zone furthest (in doorways, then distance) from a ship-local point: where to run to.</summary>
	public int FurthestRoomFrom( Vector2 threat )
	{
		int best = 0; float bestD = -1f;
		for ( int i = 0; i < RoomBoxes.Count; i++ )
		{
			float d = (RoomMiddle( i ) - threat).LengthSquared;
			if ( d > bestD ) { bestD = d; best = i; }
		}
		return best;
	}

	/// <summary>Every zone in a station.</summary>
	public static IEnumerable<PatrolZone> In( Ship ship ) => ship.IsValid() ? ship.GetComponentsInChildren<PatrolZone>( true ) : Enumerable.Empty<PatrolZone>();

	static float Wrap( float deg ) { deg %= 360f; return deg < 0f ? deg + 360f : deg; }
}
