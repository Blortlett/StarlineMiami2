using System;

namespace SpaceBox;

/// <summary>
/// Fills the stations' housing halls with background civilians (<see cref="NpcCharacter.MakeCivilian"/>):
///  - about <see cref="HomeChance"/> of the houses get someone at home, a few of those (<see cref="PairChance"/>) two;
///  - each hall's road gets <see cref="StreetPerHall"/> people spread evenly along it, some standing outside front doors
///    (<see cref="LoiterShare"/>), the rest walking up and down.
/// The halls' roads aren't stored anywhere, so they're worked out from the houses' front doors (<see cref="StationHouse"/>
/// tags from Tools/setup_station.py). The dead are replaced after <see cref="RefillDelay"/>, out of sight of players.
/// Put it on the Game Manager. Host only.
/// </summary>
[Title( "Civilian Spawner" ), Category( "SpaceBox" ), Icon( "groups" )]
public class CivilianSpawner : Component
{
	/// <summary>Only these halls (e.g. "Ring NW"); empty = every hall of every station.</summary>
	[Property] public List<string> Halls { get; set; } = new();

	/// <summary>Share of each hall's houses with someone home.</summary>
	[Property, Range( 0f, 1f )] public float HomeChance { get; set; } = 0.5f;

	/// <summary>Of the occupied houses, the share with two people (the rest have one).</summary>
	[Property, Range( 0f, 1f )] public float PairChance { get; set; } = 0.15f;

	[Property] public int StreetPerHall { get; set; } = 12;

	/// <summary>Of the street people, the share standing outside a house rather than walking.</summary>
	[Property, Range( 0f, 1f )] public float LoiterShare { get; set; } = 0.4f;

	/// <summary>Civilians further than this from every player don't think or move (performance).</summary>
	[Property] public float SleepDistance { get; set; } = 5000f;

	[Property] public float RefillDelay { get; set; } = 60f;

	/// <summary>Replacements only appear at least this far from every player.</summary>
	[Property] public float RefillMinDistance { get; set; } = 2500f;

	static CivilianSpawner _active;

	class Slot
	{
		public NpcCharacter.CivRole Role;
		public CivStreet Street;
		public StationHouse House;      // Home: its house. Loiter: the house it stands outside.
		public ShipInterior Interior;
		public NpcCharacter Npc;
		public TimeSince SinceGone;
		public bool Gone;
	}

	readonly List<Slot> _slots = new();
	readonly HashSet<Ship> _populated = new();
	TimeUntil _nextCheck;

	public IReadOnlyList<NpcCharacter> Civilians => _slots.Select( s => s.Npc ).Where( n => n.IsValid() ).ToList();

	protected override void OnEnabled() => _active = this;
	protected override void OnDisabled() { if ( _active == this ) _active = null; }

	/// <summary>Is any player on foot within <see cref="SleepDistance"/> of a world point (in that station)?</summary>
	public static bool PlayerNear( Ship ship, Vector3 worldPos )
	{
		float range = _active.IsValid() ? _active.SleepDistance : 5000f;
		float rangeSq = range * range;
		foreach ( var c in CharacterBase.All )
			if ( c is PlayerCharacter p && p.IsValid() && p.Ship == ship && (p.WorldPosition - worldPos).WithZ( 0 ).LengthSquared < rangeSq )
				return true;
		return false;
	}

	static bool AnyPlayerWithin( Vector3 worldPos, float range )
	{
		foreach ( var c in CharacterBase.All )
			if ( c is PlayerCharacter p && p.IsValid() && (p.WorldPosition - worldPos).WithZ( 0 ).LengthSquared < range * range )
				return true;
		return false;
	}

	protected override void OnUpdate()
	{
		if ( !Net.IsAuthority || _nextCheck > 0f ) return;
		_nextCheck = 2f;

		// New stations (the scene's one shows up on the first check).
		foreach ( var ship in Scene.GetAllComponents<StationHouse>().Select( h => h.Ship ).Where( s => s.IsValid() ).Distinct().ToList() )
			if ( _populated.Add( ship ) ) Populate( ship );

		Refill();
	}

	// ───────────────────────────── Populating ─────────────────────────────

	void Populate( Ship station )
	{
		var interior = station.GetComponentInChildren<ShipInterior>();
		if ( !interior.IsValid() ) return;

		int people = 0;
		foreach ( var group in StationHouse.In( station ).GroupBy( h => h.Hall ) )
		{
			if ( Halls.Count > 0 && !Halls.Contains( group.Key ) ) continue;
			var houses = group.Where( h => h.Rooms.Count > 0 ).ToList();
			var street = StreetFrom( group.Key, houses );
			if ( street is null ) { Log.Warning( $"CivilianSpawner: couldn't work out the road in {group.Key}" ); continue; }

			// At home: exactly HomeChance of the houses (random which), and PairChance of those get two.
			var homes = houses.OrderBy( _ => Random.Shared.Next() ).Take( (int)MathF.Round( houses.Count * HomeChance ) ).ToList();
			int pairs = (int)MathF.Round( homes.Count * PairChance );
			foreach ( var h in homes )
			{
				int n = pairs > 0 && h.Rooms.Count > 1 ? 2 : 1;
				if ( n == 2 ) pairs--;
				for ( int i = 0; i < n; i++ ) { Add( NpcCharacter.CivRole.Home, street, h, interior ); people++; }
			}

			// On the street: evenly spaced along it (with a little jitter), loiterers at the nearest house.
			int loiter = (int)MathF.Round( StreetPerHall * LoiterShare );
			var fronts = houses.Where( h => FrontDoor( h ) is not null ).ToList();
			for ( int i = 0; i < StreetPerHall; i++ )
			{
				// Loiterers spread evenly among the walkers: i is one when the running share ticks over.
				bool isLoiter = fronts.Count > 0 && (i + 1) * loiter / StreetPerHall > i * loiter / StreetPerHall;
				float t = (i + 0.5f) / StreetPerHall;
				float a = street.Lo + (street.Hi - street.Lo) * t;
				if ( isLoiter )
				{
					var near = fronts.OrderBy( h => MathF.Abs( street.AngleOf( FrontDoor( h ).Value ) - a ) ).First();
					fronts.Remove( near );
					Add( NpcCharacter.CivRole.Loiter, street, near, interior );
				}
				else Add( NpcCharacter.CivRole.Walker, street, null, interior, a );
				people++;
			}
		}
		Log.Info( $"CivilianSpawner: {people} civilians in {station.GameObject.Name}" );
	}

	void Add( NpcCharacter.CivRole role, CivStreet street, StationHouse house, ShipInterior interior, float angle = float.NaN )
	{
		var slot = new Slot { Role = role, Street = street, House = house, Interior = interior };
		_slots.Add( slot );
		Spawn( slot, angle );
	}

	void Spawn( Slot s, float angle = float.NaN )
	{
		Vector2 p; float yaw;
		switch ( s.Role )
		{
			case NpcCharacter.CivRole.Home:
				p = s.House.RoomPoint( Random.Shared.Next( s.House.Rooms.Count ) ) + new Vector2( Random.Shared.Float( -60f, 60f ), Random.Shared.Float( -60f, 60f ) );
				yaw = Random.Shared.Float( 0f, 360f );
				break;
			case NpcCharacter.CivRole.Loiter:
			{
				var door = FrontDoor( s.House ).Value;
				var toRoad = (s.Street.Point( s.Street.AngleOf( door ), s.Street.Center ) - door).Normal;
				var side = new Vector2( -toRoad.y, toRoad.x ) * Random.Shared.Float( -60f, 60f );
				p = door + toRoad * Random.Shared.Float( 70f, 120f ) + side;
				yaw = MathF.Atan2( toRoad.y, toRoad.x ).RadianToDegree() + Random.Shared.Float( -50f, 50f );
				break;
			}
			default:
			{
				if ( float.IsNaN( angle ) ) angle = Random.Shared.Float( s.Street.Lo, s.Street.Hi );
				angle += Random.Shared.Float( -0.3f, 0.3f ) * (s.Street.Hi - s.Street.Lo) / Math.Max( 1, StreetPerHall );
				p = s.Street.Point( angle, s.Street.Center + Random.Shared.Float( -200f, 200f ) );
				yaw = Random.Shared.Float( 0f, 360f );
				break;
			}
		}

		var npc = NpcCharacter.Spawn( s.Interior, new Vector3( p.x, p.y, 0 ) );
		npc.LocalRotation = Rotation.FromYaw( yaw );
		npc.MakeCivilian( s.Role, s.Street, s.Role == NpcCharacter.CivRole.Home ? s.House : null );
		s.Npc = npc;
		s.Gone = false;
	}

	void Refill()
	{
		foreach ( var s in _slots )
		{
			if ( s.Npc.IsValid() && !s.Npc.IsDead ) continue;
			if ( !s.Gone ) { s.Gone = true; s.SinceGone = 0f; continue; }
			if ( s.SinceGone < RefillDelay || !s.Interior.IsValid() ) continue;
			if ( s.Role == NpcCharacter.CivRole.Home && (!s.House.IsValid() || s.House.Occupied) ) continue;   // a gang's in

			// Somewhere nobody's watching.
			var spot = s.Role == NpcCharacter.CivRole.Walker
				? s.Street.Point( Random.Shared.Float( s.Street.Lo, s.Street.Hi ), s.Street.Center )
				: s.House.Center2;
			var world = s.Interior.Ship.WorldTransform.PointToWorld( new Vector3( spot.x, spot.y, 0 ) );
			if ( AnyPlayerWithin( world, RefillMinDistance ) ) continue;
			Spawn( s, s.Role == NpcCharacter.CivRole.Walker ? s.Street.AngleOf( spot ) : float.NaN );
		}
	}

	// ───────────────────────────── The road ─────────────────────────────

	/// <summary>A house's first door onto the outside that sits on the road (not an alley), or null.</summary>
	Vector2? FrontDoor( StationHouse h )
	{
		if ( !_frontDoors.TryGetValue( h, out var d ) ) return null;
		return d;
	}

	readonly Dictionary<StationHouse, Vector2> _frontDoors = new();

	/// <summary>The hall's road (<see cref="CivStreet.FromHouses"/>), and each house's first door onto it.</summary>
	CivStreet StreetFrom( string hall, List<StationHouse> houses )
	{
		var street = CivStreet.FromHouses( hall, houses );
		if ( street is null ) return null;
		foreach ( var h in houses )
			foreach ( var door in CivStreet.OutsideDoors( h ) )
				if ( street.IsFront( door ) ) { _frontDoors.TryAdd( h, door ); break; }
		return street;
	}
}
