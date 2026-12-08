using System;

namespace SpaceBox;

/// <summary>
/// Who may go through the outside doors of the slum houses (<see cref="StationHouse.Lockable"/>: the lived-in and looted
/// ones - every house with real front doors; wrecks are blown open).
///
/// The host decides. Every lockable house is locked unless a gang raid is on in it (<see cref="StationHouse.Occupied"/>),
/// empty ones too: their whitelist is then empty, so nobody gets in. The whitelist is the house's owner - a player it was
/// given to (<see cref="Allocate"/>, the player's spawn until they have a ship) - and its civilians at home; more entries
/// (friends) can be added later. The host works this out about once a second and sends each house's state to every machine when
/// it changes (and all of it to a player who joins), so every machine can:
/// <list type="bullet">
/// <item>block walking: each locked house's outside doorways are a wall for anyone not on its whitelist
/// (<see cref="PushOutOfGates"/>, used by <see cref="ShipInterior.ResolveCircle(Vector2, float, CharacterBase)"/>);
/// someone already inside can always walk out;</item>
/// <item>show it: a locked door doesn't open for them and its light is red (<see cref="DoorSystem"/>).</item>
/// </list>
/// Players move on their own machine, so the host also checks they never step into a locked house from outside
/// (<see cref="LockedHouseAt"/>, from <see cref="PlayerCharacter"/>'s motion check). Doors between rooms never lock.
/// </summary>
public sealed class HouseLocks : GameObjectSystem
{
	public sealed class Info
	{
		/// <summary>Owner's player key ("" = nobody's).</summary>
		public string Owner = "";
		public bool Locked;
		/// <summary>Whitelist: "p:&lt;player key&gt;" and "n:&lt;NPC object id&gt;".</summary>
		public HashSet<string> Allow = new();
		/// <summary>Outside doorways the owner has unlocked (home security program); the rest lock with the house.</summary>
		public HashSet<int> Open = new();
		public string Signature = "";
	}

	/// <summary>A locked-door wall: one outside doorway of a lockable house.</summary>
	readonly record struct Gate( StationHouse House, int Door, ShipInterior.WallRect Rect );

	/// <summary>A lockable house's bounding box (ship-local), for quick "is this point in it" tests.</summary>
	readonly record struct Box( StationHouse House, Vector2 Min, Vector2 Max );

	readonly Dictionary<Guid, Info> _info = new();
	readonly Dictionary<ShipInterior, (List<Gate> Gates, List<Box> Boxes, List<Gate> Doorways)> _byInterior = new();
	float _poll;

	public const float PollInterval = 1f;
	const float GateHalfWidth = 74f;     // the doorway is 140 wide; a little over so nobody squeezes past an edge
	const float GateHalfDepth = 12f;     // the wall is 24 thick

	public HouseLocks( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 20, Tick, "HouseLocks" );
	}

	public static HouseLocks Of( Scene scene ) => scene?.GetSystem<HouseLocks>();

	// ───────────────────────────── Who's who ─────────────────────────────

	/// <summary>
	/// A player's key: the id of their player object (<see cref="PlayerPilot"/>'s). Every machine sees the same id, and the
	/// host keeps the object for a player who leaves and hands it back when they rejoin, so it lasts across reconnects.
	/// (Not <see cref="SpaceGameManager.PlayerKey"/>: only the host works that out, and tests swap it.)
	/// </summary>
	public static string PlayerKey( PlayerPilot pilot ) => pilot.IsValid() ? pilot.GameObject.Id.ToString() : "";

	/// <summary>The player object a character belongs to (a proxy character doesn't know it: found by owner).</summary>
	static PlayerPilot PilotOf( PlayerCharacter p )
	{
		if ( p.Player.IsValid() ) return p.Player;
		if ( _pilots.TryGetValue( p, out var known ) && known.IsValid() && known.Network.OwnerId == p.Network.OwnerId ) return known;
		var found = p.Scene.GetAllComponents<PlayerPilot>().FirstOrDefault( x => x.Network.OwnerId == p.Network.OwnerId );
		if ( found.IsValid() ) _pilots[p] = found;
		return found;
	}
	static readonly Dictionary<PlayerCharacter, PlayerPilot> _pilots = new();

	/// <summary>A character's whitelist entry.</summary>
	public static string KeyOf( CharacterBase c ) => c switch
	{
		PlayerCharacter p => PilotOf( p ) is PlayerPilot pilot ? "p:" + PlayerKey( pilot ) : null,
		NpcCharacter n => "n:" + n.GameObject.Id,
		_ => null,
	};

	/// <summary>How many houses this machine knows are locked (diagnostics).</summary>
	public int LockedCount => _info.Values.Count( i => i.Locked );

	/// <summary>Goes up whenever any house's state changes on this machine (UI redraws on it).</summary>
	public int Version { get; private set; }

	public Info InfoOf( StationHouse h ) => h.IsValid() && _info.TryGetValue( h.GameObject.Id, out var i ) ? i : null;
	public bool IsLocked( StationHouse h ) => InfoOf( h )?.Locked == true;
	public string OwnerOf( StationHouse h ) => InfoOf( h )?.Owner ?? "";
	public bool IsOwned( StationHouse h ) => !string.IsNullOrEmpty( OwnerOf( h ) );
	public bool IsOwnedBy( StationHouse h, PlayerCharacter p ) => p.IsValid() && IsOwned( h ) && OwnerOf( h ) == PlayerKey( PilotOf( p ) );

	/// <summary>Is outside doorway <paramref name="door"/> of <paramref name="h"/> locked (the house locks and the owner
	/// hasn't unlocked that door)?</summary>
	public bool IsDoorLocked( StationHouse h, int door ) => InfoOf( h ) is Info info && info.Locked && !info.Open.Contains( door );

	/// <summary>May <paramref name="c"/> get into <paramref name="h"/> at all right now (it isn't locked, they're on its
	/// whitelist, or one of its outside doors is unlocked)?</summary>
	public bool Allows( StationHouse h, CharacterBase c )
	{
		var info = InfoOf( h );
		if ( info is null || !info.Locked || info.Open.Count > 0 ) return true;
		return Whitelisted( info, c );
	}

	/// <summary>May <paramref name="c"/> go through outside doorway <paramref name="door"/> of <paramref name="h"/>?</summary>
	public bool AllowsThrough( StationHouse h, int door, CharacterBase c )
	{
		var info = InfoOf( h );
		if ( info is null || !info.Locked || info.Open.Contains( door ) ) return true;
		return Whitelisted( info, c );
	}

	static bool Whitelisted( Info info, CharacterBase c ) => KeyOf( c ) is string key && info.Allow.Contains( key );

	/// <summary>Host: lock or unlock one outside doorway of a house (its owner, from the home security program).</summary>
	public void SetDoorLock( StationHouse h, int door, bool locked )
	{
		if ( !Net.IsAuthority || !h.IsValid() || !h.IsOutsideDoor( door ) ) return;
		var info = Get( h );
		if ( locked ) info.Open.Remove( door ); else info.Open.Add( door );
		Refresh( h, Residents() );
	}

	/// <summary>Is <paramref name="c"/> inside <paramref name="h"/> (in one of its rooms, past the doorway)?</summary>
	public static bool IsInside( StationHouse h, CharacterBase c ) =>
		c.IsValid() && h.IsValid() && IsInside( h, new Vector2( c.LocalPosition.x, c.LocalPosition.y ) );

	/// <summary>Is the ship-local point <paramref name="p"/> inside <paramref name="h"/>? In one of its rooms, and past the
	/// inner face of every outside doorway it's near: <see cref="StationHouse.RoomAt"/> alone pads the house generously,
	/// so standing in (or just outside) the front doorway would count as inside.</summary>
	public static bool IsInside( StationHouse h, Vector2 p )
	{
		if ( !h.IsValid() || h.RoomAt( p ) == StationHouse.Outside ) return false;
		var centre = h.Center2;
		for ( int i = 0; i < h.Doors.Count && i < h.DoorAlong.Count; i++ )
		{
			if ( !h.IsOutsideDoor( i ) ) continue;
			var d = h.DoorPoint( i );
			if ( (p - d).LengthSquared > InsideCheck * InsideCheck ) continue;
			float a = h.DoorAlong[i].DegreeToRadian();
			var inward = new Vector2( -MathF.Sin( a ), MathF.Cos( a ) );
			if ( Vector2.Dot( inward, centre - d ) < 0f ) inward = -inward;
			if ( Vector2.Dot( p - d, inward ) < GateHalfDepth + 4f ) return false;     // in the doorway or on the street side
		}
		return true;
	}
	const float InsideCheck = 220f;

	// ───────────────────────────── Host: owners and the whitelist ─────────────────────────────

	/// <summary>Host: give the player with key <paramref name="playerKey"/> (<see cref="PlayerKey"/>) a lived-in house on <paramref name="station"/>
	/// (their own again if they have one). Prefers houses with nobody home and three rooms. Null if none is free.</summary>
	public StationHouse Allocate( Ship station, string playerKey )
	{
		var houses = StationHouse.In( station ).Where( h => h.IsLived && h.Rooms.Count > 0 ).ToList();
		var mine = houses.FirstOrDefault( h => OwnerOf( h ) == playerKey );
		if ( mine.IsValid() ) return mine;

		var homes = Residents();
		var free = houses.Where( h => !IsOwned( h ) && !h.Occupied ).ToList();
		if ( free.Count == 0 ) return null;
		var pick = free.OrderBy( h => homes.ContainsKey( h ) ? 1 : 0 ).ThenBy( h => h.Rooms.Count >= 3 ? 0 : 1 )
			.ThenBy( _ => Random.Shared.Next() ).First();
		Get( pick ).Owner = playerKey;
		Refresh( pick, homes );
		// Its big crate stops being a lootbox and becomes the new owner's (empty) storage crate: whatever loot was in it goes.
		foreach ( var crate in Scene.GetAllComponents<HouseCrate>().Where( c => c.HouseRef == pick ) ) crate.HostWipe();
		Log.Info( $"Houses: {pick.DisplayName} is {playerKey}'s home" );
		return pick;
	}

	/// <summary>The house a player owns on any station (host or the player's own machine), or null.</summary>
	public StationHouse HouseOf( string playerKey ) =>
		string.IsNullOrEmpty( playerKey ) ? null : Scene.GetAllComponents<StationHouse>().FirstOrDefault( h => OwnerOf( h ) == playerKey );

	Info Get( StationHouse h )
	{
		if ( !_info.TryGetValue( h.GameObject.Id, out var i ) ) _info[h.GameObject.Id] = i = new Info();
		return i;
	}

	/// <summary>Civilians at home, by house (host: civilians only live there).</summary>
	Dictionary<StationHouse, List<NpcCharacter>> Residents()
	{
		var homes = new Dictionary<StationHouse, List<NpcCharacter>>();
		foreach ( var c in CharacterBase.All )
		{
			if ( c is not NpcCharacter n || !n.IsValid() || n.IsDead || n.Civ != NpcCharacter.CivRole.Home || !n.HomeHouse.IsValid() ) continue;
			if ( !homes.TryGetValue( n.HomeHouse, out var list ) ) homes[n.HomeHouse] = list = new();
			list.Add( n );
		}
		return homes;
	}

	void Tick()
	{
		if ( !Net.IsAuthority ) return;
		_poll -= Time.Delta;
		if ( _poll > 0f ) return;
		_poll = PollInterval;
		var homes = Residents();
		foreach ( var h in Scene.GetAllComponents<StationHouse>() )
			if ( h.Lockable ) Refresh( h, homes );
	}

	/// <summary>Host: work out a house's lock and whitelist; tell everyone if it changed.</summary>
	void Refresh( StationHouse h, Dictionary<StationHouse, List<NpcCharacter>> homes )
	{
		var info = Get( h );
		var allow = new HashSet<string>();
		if ( !string.IsNullOrEmpty( info.Owner ) ) allow.Add( "p:" + info.Owner );
		if ( homes.TryGetValue( h, out var people ) )
			foreach ( var n in people ) allow.Add( "n:" + n.GameObject.Id );
		bool locked = h.Lockable && !h.Occupied;     // empty houses lock too (nobody on the whitelist)
		var joined = string.Join( ";", allow.OrderBy( x => x ) );
		var open = OpenText( info );
		var sig = $"{info.Owner}|{locked}|{joined}|{open}";
		if ( sig == info.Signature ) return;
		info.Signature = sig;
		Version++;
		info.Locked = locked;
		info.Allow = allow;
		if ( Networking.IsActive ) HouseState( h.GameObject.Id, info.Owner, locked, joined, open );
	}

	/// <summary>Host: every house's state to a player who just joined.</summary>
	public void SendAllTo( Connection connection )
	{
		if ( !Networking.IsActive || connection is null ) return;
		using ( Rpc.FilterInclude( connection ) )
			foreach ( var (id, info) in _info )
				HouseState( id, info.Owner, info.Locked, string.Join( ";", info.Allow.OrderBy( x => x ) ), OpenText( info ) );
	}

	static string OpenText( Info info ) => string.Join( ";", info.Open.OrderBy( x => x ) );

	[Rpc.Broadcast]
	static void HouseState( Guid house, string owner, bool locked, string allow, string open )
	{
		if ( Net.IsAuthority ) return;
		var sys = Of( Game.ActiveScene );
		if ( sys is null ) return;
		if ( !sys._info.TryGetValue( house, out var info ) ) sys._info[house] = info = new Info();
		info.Owner = owner ?? "";
		info.Locked = locked;
		info.Allow = new HashSet<string>( (allow ?? "").Split( ';', StringSplitOptions.RemoveEmptyEntries ) );
		info.Open = new HashSet<int>( (open ?? "").Split( ';', StringSplitOptions.RemoveEmptyEntries ).Select( int.Parse ) );
		info.Signature = $"{info.Owner}|{locked}|{allow}|{open}";
		sys.Version++;
	}

	// ───────────────────────────── Walls in locked doorways ─────────────────────────────

	(List<Gate> Gates, List<Box> Boxes, List<Gate> Doorways) Layout( ShipInterior interior )
	{
		if ( _byInterior.TryGetValue( interior, out var cached ) && cached.Boxes.All( b => b.House.IsValid() ) ) return cached;
		var gates = new List<Gate>();
		var boxes = new List<Box>();
		var doorways = new List<Gate>();
		foreach ( var h in StationHouse.In( interior.Ship ) )
		{
			if ( !h.Lockable || h.Rooms.Count == 0 ) continue;
			var min = new Vector2( float.MaxValue ); var max = new Vector2( float.MinValue );
			foreach ( var r in h.Rooms ) { min = Vector2.Min( min, new Vector2( r.x, r.y ) ); max = Vector2.Max( max, new Vector2( r.x, r.y ) ); }
			for ( int i = 0; i < h.Doors.Count; i++ )
			{
				var d = h.DoorPoint( i );
				min = Vector2.Min( min, d ); max = Vector2.Max( max, d );
				if ( i >= h.DoorAlong.Count ) continue;
				float a = h.DoorAlong[i].DegreeToRadian();
				var along = new Vector2( MathF.Cos( a ), MathF.Sin( a ) );
				var across = new Vector2( -along.y, along.x );
				var gate = new Gate( h, i, new ShipInterior.WallRect( d, across, along, GateHalfDepth, GateHalfWidth ) );
				doorways.Add( gate );
				if ( h.IsOutsideDoor( i ) ) gates.Add( gate );
			}
			boxes.Add( new Box( h, min - 150f, max + 150f ) );
		}
		var layout = (gates, boxes, doorways);
		_byInterior[interior] = layout;
		return layout;
	}

	/// <summary>Push a circle (ship-local) out of the doorways of locked houses <paramref name="who"/> may not enter.
	/// Someone inside a house can always leave it. True if it moved.</summary>
	public bool PushOutOfGates( ShipInterior interior, CharacterBase who, ref Vector2 p, float radius )
	{
		if ( _info.Count == 0 ) return false;
		var (gates, _, _) = Layout( interior );
		bool moved = false;
		float reach = GateHalfWidth + radius + 10f;
		foreach ( var g in gates )
		{
			if ( (g.Rect.Center - p).LengthSquared > reach * reach ) continue;
			if ( AllowsThrough( g.House, g.Door, who ) || IsInside( g.House, who ) ) continue;
			moved |= ShipInterior.PushOut( ref p, g.Rect, radius );
		}
		return moved;
	}

	/// <summary>
	/// Shots and sight lines: clip a segment (ship-local XY) against the closed doors of the lockable houses (the slum
	/// houses with real doors, inside and outside ones). Door models are local visuals that may not be loaded on this machine
	/// (a dedicated host, or a section off this camera), so the door's state is worked out from the same rule
	/// <see cref="DoorSystem"/> uses: a doorway is open while a character it opens for stands within
	/// <see cref="DoorSystem.StayOpen"/>, otherwise shut. Lowers <paramref name="best"/> (0..1) to where it stops; true if it did.
	/// </summary>
	public bool ClipClosedDoors( ShipInterior interior, Vector2 from, Vector2 to, ref float best )
	{
		var doorways = Layout( interior ).Doorways;
		if ( doorways.Count == 0 ) return false;
		var d = to - from;
		var min = Vector2.Min( from, to ) - GateHalfWidth; var max = Vector2.Max( from, to ) + GateHalfWidth;
		bool hit = false;
		foreach ( var g in doorways )
		{
			var c = g.Rect.Center;
			if ( c.x < min.x || c.y < min.y || c.x > max.x || c.y > max.y ) continue;
			float t = best;
			if ( !ShipInterior.ClipRect( from, d, g.Rect, ref t ) || t >= best ) continue;
			if ( IsDoorOpen( interior, g ) ) continue;
			best = t; hit = true;
		}
		return hit;
	}

	/// <summary>Is doorway <paramref name="g"/> standing open: someone it opens for is close by (see <see cref="DoorSystem"/>)?</summary>
	bool IsDoorOpen( ShipInterior interior, in Gate g )
	{
		float r = DoorSystem.StayOpen;
		float z = g.House.Doors[g.Door].z;
		foreach ( var c in CharacterBase.All )
		{
			if ( !c.IsValid() || c.Health <= 0f || c.IsEva || c.Interior != interior ) continue;
			var p = c.LocalPosition;
			if ( MathF.Abs( p.z - z ) > 150f || (new Vector2( p.x, p.y ) - g.Rect.Center).LengthSquared > r * r ) continue;
			if ( g.House.IsOutsideDoor( g.Door ) && IsDoorLocked( g.House, g.Door )
				&& !AllowsThrough( g.House, g.Door, c ) && !IsInside( g.House, c ) ) continue;     // locked to them: stays shut
			return true;
		}
		return false;
	}

	/// <summary>The lockable house a ship-local point is in, or null.</summary>
	public StationHouse HouseAt( ShipInterior interior, Vector2 p )
	{
		foreach ( var b in Layout( interior ).Boxes )
			if ( p.x >= b.Min.x && p.y >= b.Min.y && p.x <= b.Max.x && p.y <= b.Max.y && IsInside( b.House, p ) )
				return b.House;
		return null;
	}

	/// <summary>The locked house a ship-local point is in, if <paramref name="who"/> isn't allowed in it; else null.</summary>
	public StationHouse LockedHouseAt( ShipInterior interior, Vector2 p, CharacterBase who )
	{
		var h = HouseAt( interior, p );
		return h.IsValid() && !Allows( h, who ) ? h : null;
	}
}
