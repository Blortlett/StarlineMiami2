using System;

namespace SpaceBox;

/// <summary>
/// One house in a station's housing ring, written by Tools/setup_station.py: its room centres and doorways, all in
/// ship-local space (the station's Interior has an identity transform). Each doorway joins two rooms
/// (<see cref="DoorRooms"/>, two per door; -1 = outside, the road or an alley). Quests put gangs in these, and the gang
/// walks the house by going room centre → doorway → room centre (<see cref="Route"/>).
/// </summary>
[Title( "Station House" ), Category( "SpaceBox/Quests" ), Icon( "house" )]
public class StationHouse : Component
{
	/// <summary>The ring hall it's in, e.g. "Ring NE".</summary>
	[Property] public string Hall { get; set; }

	/// <summary>House number within its hall.</summary>
	[Property] public int Number { get; set; }

	/// <summary>Middle of the house (ship-local).</summary>
	[Property] public Vector3 Center { get; set; }

	/// <summary>Centre of each room (ship-local).</summary>
	[Property] public List<Vector3> Rooms { get; set; } = new();

	/// <summary>Middle of each doorway (ship-local).</summary>
	[Property] public List<Vector3> Doors { get; set; } = new();

	/// <summary>The two rooms each door joins: door i joins DoorRooms[2i] and DoorRooms[2i+1]. -1 = outside.</summary>
	[Property] public List<int> DoorRooms { get; set; } = new();

	/// <summary>Direction of the wall each doorway is in (ship-local yaw, degrees), parallel to <see cref="Doors"/>.</summary>
	[Property] public List<float> DoorAlong { get; set; } = new();

	/// <summary>Slum houses: "lived", "looted" or "ruin" (empty elsewhere). Lived-in and looted houses lock (<see cref="HouseLocks"/>); wrecks have no doors.</summary>
	[Property] public string State { get; set; }

	/// <summary>Each room's exact span, parallel to <see cref="Rooms"/>: x/y = start/end angle round the station (degrees),
	/// z/w = inner/outer radius. Rooms are slices of the housing ring; the home security program draws its floor plan
	/// from these (<see cref="HomeSecurityApp"/>).</summary>
	[Property] public List<Vector4> RoomBoxes { get; set; } = new();

	/// <summary>What each room is ("den", "sbed", "hall"...; "" if the layout didn't decide), parallel to <see cref="Rooms"/>.</summary>
	[Property] public List<string> RoomRoles { get; set; } = new();

	public const int Outside = -1;

	/// <summary>Is doorway <paramref name="door"/> in a wall that runs round the ring (the road side, or between rooms one
	/// behind the other), rather than a wall across it (an alley end)?</summary>
	public bool IsArcDoor( int door )
	{
		if ( door < 0 || door >= Doors.Count || door >= DoorAlong.Count ) return true;
		float angle = MathF.Atan2( Doors[door].y, Doors[door].x ).RadianToDegree();
		float diff = MathF.Abs( ((DoorAlong[door] - angle) % 180f + 180f) % 180f - 90f );
		return diff < 45f;      // along the arc = at right angles to the spoke
	}

	/// <summary>A doorway's name for people: "Street door", "Alley door", or "Den / Bedroom".</summary>
	public string DoorName( int door )
	{
		if ( IsOutsideDoor( door ) ) return IsArcDoor( door ) ? "Street door" : "Alley door";
		if ( DoorRooms.Count <= 2 * door + 1 ) return "Door";
		return $"{RoomName( DoorRooms[2 * door] )} / {RoomName( DoorRooms[2 * door + 1] )}";
	}

	/// <summary>A room's name for people ("Bedroom"), from its role, else "Room 2".</summary>
	public string RoomName( int room )
	{
		var role = room >= 0 && room < RoomRoles.Count ? RoomRoles[room] ?? "" : "";
		return role switch
		{
			"den" or "living" => "Living room",
			"sbed" or "bedroom" => "Bedroom",
			"sbath" or "bathroom" => "Bathroom",
			"skitchen" or "kitchen" => "Kitchen",
			"hall" => "Hallway",
			"studio" => "Studio",
			"office" => "Office",
			"" => $"Room {room + 1}",
			_ => char.ToUpper( role[0] ) + role[1..],
		};
	}

	/// <summary>The outside doorway nearest a ship-local point, or -1.</summary>
	public int NearestOutsideDoor( Vector2 p )
	{
		int best = -1; float bestSq = float.MaxValue;
		for ( int i = 0; i < Doors.Count; i++ )
		{
			if ( !IsOutsideDoor( i ) ) continue;
			float sq = (DoorPoint( i ) - p).LengthSquared;
			if ( sq < bestSq ) { bestSq = sq; best = i; }
		}
		return best;
	}

	/// <summary>Can this house lock its outside doors (a lived-in or looted slum house: every one with real front doors)?</summary>
	public bool Lockable => State is "lived" or "looted";

	/// <summary>A lived-in slum house: the kind a player can be given as a home (with a bed, computer and storage crate).</summary>
	public bool IsLived => State == "lived";

	/// <summary>Is doorway <paramref name="door"/> one onto the street or an alley?</summary>
	public bool IsOutsideDoor( int door ) =>
		DoorRooms.Count > 2 * door + 1 && (DoorRooms[2 * door] == Outside || DoorRooms[2 * door + 1] == Outside);

	/// <summary>The first doorway onto the outside, or -1.</summary>
	public int FrontDoor
	{
		get
		{
			for ( int i = 0; i < Doors.Count; i++ ) if ( IsOutsideDoor( i ) ) return i;
			return -1;
		}
	}

	/// <summary>The room furthest from the front door (where a player whose home this is wakes up).</summary>
	public int BackRoom
	{
		get
		{
			int front = FrontDoor;
			if ( front < 0 || Rooms.Count == 0 ) return Rooms.Count - 1;
			var f = DoorPoint( front );
			int best = 0;
			for ( int i = 1; i < Rooms.Count; i++ )
				if ( (RoomPoint( i ) - f).LengthSquared > (RoomPoint( best ) - f).LengthSquared ) best = i;
			return best;
		}
	}

	/// <summary>The door you'd call the front door: the first street door (on the road side), else any outside door, else -1.
	/// The home pointer (<see cref="HomeBeacon"/>) leads here.</summary>
	public int StreetDoor
	{
		get
		{
			for ( int i = 0; i < Doors.Count; i++ ) if ( IsOutsideDoor( i ) && IsArcDoor( i ) ) return i;
			return FrontDoor;
		}
	}

	/// <summary>Just outside the front door, on the street side (ship-local), e.g. where someone is put out.</summary>
	public Vector2 OutsidePoint( float distance = 70f ) => OutsidePoint( FrontDoor, distance );

	/// <summary>Just outside doorway <paramref name="front"/>, on the outside (ship-local).</summary>
	public Vector2 OutsidePoint( int front, float distance )
	{
		if ( front < 0 ) return Center2;
		var d = DoorPoint( front );
		var away = d - Center2;
		if ( front < DoorAlong.Count )
		{
			float a = DoorAlong[front].DegreeToRadian();
			var n = new Vector2( -MathF.Sin( a ), MathF.Cos( a ) );     // across the wall
			if ( Vector2.Dot( n, away ) < 0f ) n = -n;
			return d + n * distance;
		}
		return d + (away.LengthSquared > 1f ? away.Normal : Vector2.Zero) * distance;
	}

	public string DisplayName => $"{Hall} · House {Number}";

	public Ship Ship => GetComponentInParent<Ship>();

	/// <summary>Taken by an active quest (no two gangs in one house).</summary>
	public bool Occupied { get; set; }

	/// <summary>An Evict the Homeless bounty is on its squatters: the dead aren't replaced (<see cref="CivilianSpawner"/>).</summary>
	public bool Evicting { get; set; }

	public Vector2 Center2 => new( Center.x, Center.y );
	public Vector2 RoomPoint( int room ) => room >= 0 && room < Rooms.Count ? new Vector2( Rooms[room].x, Rooms[room].y ) : Center2;
	public Vector2 DoorPoint( int door ) => new( Doors[door].x, Doors[door].y );

	/// <summary>The room a ship-local point is in, or <see cref="Outside"/>. Rooms are cells of the house, so the nearest
	/// centre is the room - as long as the point is within the house at all (tested against the room spread).</summary>
	public int RoomAt( Vector2 p )
	{
		if ( Rooms.Count == 0 ) return Outside;
		int best = Outside; float bestD = float.MaxValue;
		for ( int i = 0; i < Rooms.Count; i++ )
		{
			float d = (RoomPoint( i ) - p).LengthSquared;
			if ( d < bestD ) { bestD = d; best = i; }
		}
		return Contains( p ) ? best : Outside;
	}

	/// <summary>Roughly inside the house: within the box spanned by the doorways and room centres (they reach its walls).</summary>
	public bool Contains( Vector2 p, float pad = 0f )
	{
		float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
		void Add( Vector3 v ) { minX = MathF.Min( minX, v.x ); minY = MathF.Min( minY, v.y ); maxX = MathF.Max( maxX, v.x ); maxY = MathF.Max( maxY, v.y ); }
		for ( int i = 0; i < Doors.Count; i++ )
			if ( DoorRooms.Count > 2 * i + 1 && DoorRooms[2 * i] != Outside && DoorRooms[2 * i + 1] != Outside ) Add( Doors[i] );
		foreach ( var r in Rooms ) Add( r );
		// Room centres sit half a room in from the outer walls; pad by a bit less than the smallest room's half side.
		float grow = 150f + pad;
		return p.x >= minX - grow && p.x <= maxX + grow && p.y >= minY - grow && p.y <= maxY + grow;
	}

	/// <summary>
	/// Waypoints from room <paramref name="from"/> to room <paramref name="to"/> (either may be <see cref="Outside"/>):
	/// the doorways to pass through, then the target room's centre (or, going outside, a point just out of the front door).
	/// Breadth-first over the door graph; null if there's no way (shouldn't happen: every house is connected).
	/// </summary>
	public List<Vector2> Route( int from, int to )
	{
		var path = new List<Vector2>();
		if ( from == to ) { if ( to != Outside ) path.Add( RoomPoint( to ) ); return path; }

		// Nodes: rooms 0..n-1, and n = outside.
		int n = Rooms.Count;
		int Node( int room ) => room == Outside ? n : room;
		var prevDoor = new int[n + 1];
		var prevNode = new int[n + 1];
		Array.Fill( prevDoor, -2 );
		var queue = new Queue<int>();
		queue.Enqueue( Node( from ) );
		prevDoor[Node( from )] = -1;
		while ( queue.Count > 0 )
		{
			int at = queue.Dequeue();
			if ( at == Node( to ) ) break;
			for ( int d = 0; d < Doors.Count && 2 * d + 1 < DoorRooms.Count; d++ )
			{
				int a = Node( DoorRooms[2 * d] ), b = Node( DoorRooms[2 * d + 1] );
				int next = a == at ? b : b == at ? a : -1;
				if ( next < 0 || prevDoor[next] != -2 ) continue;
				prevDoor[next] = d; prevNode[next] = at;
				queue.Enqueue( next );
			}
		}
		if ( prevDoor[Node( to )] == -2 ) return null;

		var doors = new List<int>();
		for ( int at = Node( to ); prevDoor[at] >= 0; at = prevNode[at] ) doors.Add( prevDoor[at] );
		doors.Reverse();
		foreach ( var d in doors ) path.Add( DoorPoint( d ) );
		if ( to != Outside ) path.Add( RoomPoint( to ) );
		else if ( doors.Count > 0 )
		{
			// A step out past the doorway, away from the room we came through.
			var door = DoorPoint( doors[^1] );
			var away = (door - Center2).Normal;
			path.Add( door + away * 120f );
		}
		return path;
	}

	/// <summary>Every house in a station (or any ship).</summary>
	public static IEnumerable<StationHouse> In( Ship ship ) => ship.IsValid() ? ship.GetComponentsInChildren<StationHouse>( true ) : Enumerable.Empty<StationHouse>();

	/// <summary>Is the ship-local point inside one of this house's rooms (<see cref="RoomBoxes"/>; the rough
	/// <see cref="Contains"/> box for a house without them)?</summary>
	public bool InRooms( Vector2 p )
	{
		if ( RoomBoxes.Count == 0 ) return Contains( p );
		float r = p.Length;
		float a = MathF.Atan2( p.y, p.x ).RadianToDegree();
		foreach ( var b in RoomBoxes )
		{
			if ( r < b.z || r > b.w ) continue;
			float from = Wrap( a - b.x ), span = Wrap( b.y - b.x );
			if ( from <= span ) return true;
		}
		return false;
		static float Wrap( float deg ) { deg %= 360f; return deg < 0f ? deg + 360f : deg; }
	}

	static readonly Dictionary<Ship, (List<StationHouse> Houses, RealTimeSince Age)> _byShip = new();

	/// <summary>The house a ship-local point in <paramref name="ship"/> is inside, or null (on the street, in an alley,
	/// or not a station). Police can't see or track players in a house (PoliceBrain.cs).</summary>
	public static StationHouse At( Ship ship, Vector2 p )
	{
		if ( !ship.IsValid() ) return null;
		if ( !_byShip.TryGetValue( ship, out var e ) || e.Age > 30f )
		{
			foreach ( var dead in _byShip.Keys.Where( s => !s.IsValid() ).ToList() ) _byShip.Remove( dead );
			e = (In( ship ).ToList(), 0f);
			_byShip[ship] = e;
		}
		foreach ( var h in e.Houses )
			if ( h.IsValid() && h.InRooms( p ) ) return h;
		return null;
	}

	/// <summary>Is <paramref name="c"/> on foot inside a house (hidden from the police)?</summary>
	public static bool IsIndoors( CharacterBase c ) =>
		c.IsValid() && !c.IsEva && c.Ship.IsValid() && At( c.Ship, new Vector2( c.LocalPosition.x, c.LocalPosition.y ) ) is not null;
}
