using System;

namespace SpaceBox;

/// <summary>
/// Fills the stations' housing halls with background civilians (<see cref="NpcCharacter.MakeCivilian"/>):
///  - about <see cref="HomeChance"/> of the houses get someone at home, a few of those (<see cref="PairChance"/>) two;
///  - each hall's road gets <see cref="StreetPerHall"/> people spread evenly along it, some standing outside front doors
///    (<see cref="LoiterShare"/>), the rest walking up and down;
///  - in <see cref="HomelessHalls"/> (the slums), every wrecked house ("ruin") gets <see cref="HomelessMin"/>-<see cref="HomelessMax"/>
///    homeless people (<see cref="NpcCharacter.CivRole.Homeless"/>). Nobody else ever lives in a ruin, in any hall;
///  - in <see cref="GangHalls"/>, each cross alley gets its own gang of <see cref="CrewMin"/>-<see cref="CrewMax"/>
///    (<see cref="AlleyCrew"/>): one with a pistol, the rest with bats. The alleys are the gaps in the house rows;
///  - in <see cref="PoliceHalls"/>, police on foot (PoliceBrain.cs): one officer per block stretch of the road (hall end to
///    alley, alley to alley, alley to hall end) and a pair walking the whole hall;
///  - in <see cref="WarGangHalls"/> (the warzones), <see cref="WarSquads"/> armed squads of <see cref="WarSquadMin"/>-<see cref="WarSquadMax"/>
///    (<see cref="WarSquad"/>) roam the whole road and shoot players on sight. A squad comes back as a whole once all
///    of it is dead (after <see cref="RefillDelay"/>, out of sight);
///  - police reinforcements: while a player on foot in any hall is wanted at <see cref="ReinforceStars"/>+, an officer
///    already after them arrives in that hall every <see cref="ReinforceInterval"/>, out of view (they leave
///    <see cref="ReinforceDespawn"/> after the player is clean again).
/// The halls' roads aren't stored anywhere, so they're worked out from the houses' front doors (<see cref="StationHouse"/>
/// tags from Tools/setup_station.py). The dead are replaced after <see cref="RefillDelay"/>, out of sight of players.
/// A station with a <see cref="SectionStreamer"/> only has people in a hall while a player is near it
/// (<see cref="SectionStreamer.IsHallActive"/>): the hall fills when someone comes close and empties a while after the last
/// player leaves, so an empty station costs nothing. Civilians are ambient: nothing about them is kept.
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

	/// <summary>Street people in these halls are <see cref="StreetPerHall"/> times <see cref="BusyStreetScale"/> (the slums are crowded).</summary>
	[Property] public List<string> BusyHalls { get; set; } = new() { "Ring SE" };
	[Property] public float BusyStreetScale { get; set; } = 2f;

	int StreetCount( string hall ) => BusyHalls.Contains( hall ) ? (int)MathF.Round( StreetPerHall * BusyStreetScale ) : StreetPerHall;

	/// <summary>Halls whose wrecked houses are all squatted by the homeless. Only the slums: the warzone halls are mostly
	/// ruins, so doing it there would be far too many people.</summary>
	[Property] public List<string> HomelessHalls { get; set; } = new() { "Ring SE" };

	/// <summary>Homeless people per wrecked house: a random count from Min to Max.</summary>
	[Property] public int HomelessMin { get; set; } = 2;
	[Property] public int HomelessMax { get; set; } = 3;

	/// <summary>Halls whose cross alleys each have a gang hanging about (<see cref="AlleyCrew"/>).</summary>
	[Property] public List<string> GangHalls { get; set; } = new() { "Ring SE" };

	/// <summary>Gang members per alley: a random count from Min to Max. One has a pistol, the rest bats.</summary>
	[Property] public int CrewMin { get; set; } = 4;
	[Property] public int CrewMax { get; set; } = 5;

	/// <summary>Halls with police on foot: an officer per block stretch of road, and a pair walking the whole hall.</summary>
	[Property] public List<string> PoliceHalls { get; set; } = new() { "Ring SE" };

	/// <summary>Halls roamed by warzone gang squads (<see cref="WarSquad"/>), hostile to players on sight.</summary>
	[Property, Group( "Warzone Gangs" )] public List<string> WarGangHalls { get; set; } = new() { "Ring NE", "Ring SW" };
	[Property, Group( "Warzone Gangs" )] public int WarSquads { get; set; } = 4;
	/// <summary>Members per squad: a random count from Min to Max. The first carries a rifle; the rest a pistol, shotgun or bat.</summary>
	[Property, Group( "Warzone Gangs" )] public int WarSquadMin { get; set; } = 3;
	[Property, Group( "Warzone Gangs" )] public int WarSquadMax { get; set; } = 5;

	/// <summary>Of the street people, the share standing outside a house rather than walking.</summary>
	[Property, Range( 0f, 1f )] public float LoiterShare { get; set; } = 0.4f;

	/// <summary>Civilians further than this from every player don't think or move (performance).</summary>
	[Property] public float SleepDistance { get; set; } = 5000f;

	[Property] public float RefillDelay { get; set; } = 60f;

	/// <summary>A hall's people appear over a few frames, this many a frame (each costs ~0.5 ms), not in one hitch.</summary>
	[Property] public int SpawnsPerFrame { get; set; } = 4;

	/// <summary>An emptied hall's people are removed this many a frame (all ~100 at once was a long frame).</summary>
	[Property] public int DespawnsPerFrame { get; set; } = 6;

	readonly Queue<GameObject> _toDespawn = new();

	readonly Queue<(Slot Slot, float Angle)> _toSpawn = new();

	/// <summary>Replacements only appear at least this far from every player.</summary>
	[Property] public float RefillMinDistance { get; set; } = 2500f;

	// ── Police reinforcements: while a player on foot in a hall has ReinforceStars or more, an extra officer arrives in
	// that hall every ReinforceInterval, out of every player's view, already after them. They go ReinforceDespawn after the
	// player's wanted level clears (timer or death).

	[Property, Group( "Police Reinforcements" )] public int ReinforceStars { get; set; } = 2;
	[Property, Group( "Police Reinforcements" )] public float ReinforceInterval { get; set; } = 12f;
	[Property, Group( "Police Reinforcements" )] public float ReinforceDespawn { get; set; } = 60f;
	/// <summary>Most reinforcements alive at once per wanted player.</summary>
	[Property, Group( "Police Reinforcements" )] public int ReinforceMax { get; set; } = 8;
	/// <summary>Reinforcements appear at least this far from every player (out of view).</summary>
	[Property, Group( "Police Reinforcements" )] public float ReinforceMinDistance { get; set; } = 2200f;

	class Backup
	{
		public readonly List<NpcCharacter> Cops = new();
		public TimeSince SinceSpawn;
	}

	readonly Dictionary<PlayerPilot, Backup> _backup = new();
	TimeUntil _nextReinforce;

	/// <summary>Reinforcements alive for a player (for tests).</summary>
	public static IReadOnlyList<NpcCharacter> ReinforcementsFor( PlayerPilot p ) =>
		_active.IsValid() && p.IsValid() && _active._backup.TryGetValue( p, out var b ) ? b.Cops.Where( c => c.IsValid() ).ToList() : new List<NpcCharacter>();

	static CivilianSpawner _active;

	class Slot
	{
		public string Hall;
		public NpcCharacter.CivRole Role;
		public CivStreet Street;
		public StationHouse House;      // Home: its house. Loiter: the house it stands outside.
		public ShipInterior Interior;
		public NpcCharacter Npc;
		public TimeSince SinceGone;
		public bool Gone;
		public AlleyCrew Crew;           // alley gang member: its gang, spot and weapon
		public Vector2 Spot;
		public ItemDefinition Weapon;
		public string Dealer;            // alley gang member who runs the block's black market (BlackMarket kind), or null
		public bool Police;              // police officer: its beat (angles relative to the road's Mid) and, for the pair, the other's slot
		public float BeatLo, BeatHi;
		public Slot Pair;
		public WarSquad Squad;           // warzone gang member: its squad (Spot = where it appears, Weapon = what it carries)
	}

	readonly List<Slot> _slots = new();
	/// <summary>A station's halls, worked out once: its houses and road per hall.</summary>
	class HallInfo
	{
		public Ship Station;
		public ShipInterior Interior;
		public SectionStreamer Streamer;
		public string Name;
		public List<StationHouse> Houses;
		public CivStreet Street;
		public bool Populated;
	}

	readonly HashSet<Ship> _known = new();
	readonly List<HallInfo> _halls = new();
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
		if ( !Net.IsAuthority ) return;
		for ( int i = 0; i < DespawnsPerFrame && _toDespawn.Count > 0; i++ )
		{
			var go = _toDespawn.Dequeue();
			if ( go.IsValid() ) go.Destroy();
		}
		for ( int i = 0; i < SpawnsPerFrame && _toSpawn.Count > 0; i++ )
		{
			var (slot, angle) = _toSpawn.Dequeue();
			if ( _slots.Contains( slot ) && slot.Interior.IsValid() ) Spawn( slot, angle );
		}
		if ( _nextReinforce <= 0f ) { _nextReinforce = 0.5f; Reinforce(); }
		if ( _nextCheck > 0f ) return;
		_nextCheck = 2f;

		// New stations (the scene's one shows up on the first check).
		foreach ( var ship in Scene.GetAllComponents<StationHouse>().Select( h => h.Ship ).Where( s => s.IsValid() ).Distinct().ToList() )
			if ( _known.Add( ship ) ) FindHalls( ship );

		foreach ( var hall in _halls )
		{
			if ( !hall.Station.IsValid() || !hall.Interior.IsValid() ) continue;
			bool wanted = !hall.Streamer.IsValid() || hall.Streamer.IsHallActive( hall.Name );
			if ( wanted && !hall.Populated ) Populate( hall );
			else if ( !wanted && hall.Populated ) Empty( hall );
		}

		Refill();
	}

	void FindHalls( Ship station )
	{
		var interior = station.GetComponentInChildren<ShipInterior>();
		if ( !interior.IsValid() ) return;
		var streamer = interior.GetComponent<SectionStreamer>();
		foreach ( var group in StationHouse.In( station ).GroupBy( h => h.Hall ) )
		{
			if ( Halls.Count > 0 && !Halls.Contains( group.Key ) ) continue;
			var houses = group.Where( h => h.Rooms.Count > 0 ).ToList();
			var street = StreetFrom( group.Key, houses );
			if ( street is null ) { Log.Warning( $"CivilianSpawner: couldn't work out the road in {group.Key}" ); continue; }
			_halls.Add( new HallInfo { Station = station, Interior = interior, Streamer = streamer, Name = group.Key, Houses = houses, Street = street } );
		}
	}

	/// <summary>A hall nobody's near any more: its people go (they're ambient; a fresh lot arrive next time).</summary>
	void Empty( HallInfo hall )
	{
		hall.Populated = false;
		int n = 0;
		foreach ( var s in _slots.Where( s => s.Hall == hall.Name && s.Interior == hall.Interior ).ToList() )
		{
			if ( s.Npc.IsValid() ) { _toDespawn.Enqueue( s.Npc.GameObject ); n++; }   // a few a frame (OnUpdate)
			_slots.Remove( s );
		}
		Log.Info( $"CivilianSpawner: {hall.Name} emptied ({n} civilians)" );
	}

	// ───────────────────────────── Populating ─────────────────────────────

	void Populate( HallInfo hall )
	{
		hall.Populated = true;
		var houses = hall.Houses.Where( h => h.IsValid() ).ToList();
		var street = hall.Street;
		var interior = hall.Interior;
		int people = 0;

		// At home: exactly HomeChance of the houses (random which), and PairChance of those get two. Not where a gang is,
		// and never in a wrecked house (those are the homeless's, below).
		var locks = HouseLocks.Of( Scene );
		var livable = houses.Where( h => !IsRuin( h ) ).ToList();
		var homes = livable.Where( h => !h.Occupied && locks?.IsOwned( h ) != true ).OrderBy( _ => Random.Shared.Next() ).Take( (int)MathF.Round( livable.Count * HomeChance ) ).ToList();
		int pairs = (int)MathF.Round( homes.Count * PairChance );
		foreach ( var h in homes )
		{
			int n = pairs > 0 && h.Rooms.Count > 1 ? 2 : 1;
			if ( n == 2 ) pairs--;
			for ( int i = 0; i < n; i++ ) { Add( hall.Name, NpcCharacter.CivRole.Home, street, h, interior ); people++; }
		}

		// Squatters: every wrecked house in a homeless hall.
		if ( HomelessHalls.Contains( hall.Name ) )
			foreach ( var h in houses.Where( h => IsRuin( h ) && !h.Occupied && !h.Evicting && h.Rooms.Count > 0 ) )
			{
				int n = Random.Shared.Next( HomelessMin, Math.Max( HomelessMin, HomelessMax ) + 1 );
				for ( int i = 0; i < n; i++ ) { Add( hall.Name, NpcCharacter.CivRole.Homeless, street, h, interior ); people++; }
			}

		// Gangs: one per cross alley.
		if ( GangHalls.Contains( hall.Name ) )
		{
			var alleys = AlleysOf( houses, street );
			if ( alleys.Count == 0 ) Log.Warning( $"CivilianSpawner: no alleys found in {hall.Name}" );
			var dealers = DealerAlleys( alleys, street );
			for ( int k = 0; k < alleys.Count; k++ )
			{
				dealers.TryGetValue( k, out var dealerKind );
				var crew = new AlleyCrew { Name = $"{hall.Name} Alley {k + 1}", Center = alleys[k] };
				int n = Random.Shared.Next( CrewMin, Math.Max( CrewMin, CrewMax ) + 1 );
				for ( int i = 0; i < n; i++ )
				{
					// A loose ring round the middle of the alley, facing in.
					float a = (i + Random.Shared.Float( -0.2f, 0.2f )) * MathF.Tau / n;
					var spot = crew.Center + new Vector2( MathF.Cos( a ), MathF.Sin( a ) ) * Random.Shared.Float( 70f, 110f );
					var slot = new Slot { Hall = hall.Name, Role = NpcCharacter.CivRole.None, Street = street, Interior = interior, Crew = crew, Spot = spot, Weapon = i == 0 ? Items.RustyPistol : Items.BaseballBat, Dealer = i == 1 ? dealerKind : null };
					_slots.Add( slot );
					_toSpawn.Enqueue( (slot, float.NaN) );
					people++;
				}
			}
		}

		// Police: one officer per block stretch (between the alleys), and a pair along the whole hall.
		if ( PoliceHalls.Contains( hall.Name ) )
		{
			var cuts = new List<float>();
			foreach ( var a in AlleysOf( houses, street ).Select( street.AngleOf ).OrderBy( a => a ) )
				if ( cuts.Count == 0 || a - cuts[^1] > 0.01f ) cuts.Add( a );      // the rows' alleys line up across the road
			if ( cuts.Count == 0 ) cuts.AddRange( new[] { street.Lo + (street.Hi - street.Lo) / 3f, street.Lo + 2f * (street.Hi - street.Lo) / 3f } );
			var edges = new List<float> { street.Lo };
			edges.AddRange( cuts );
			edges.Add( street.Hi );
			for ( int i = 0; i + 1 < edges.Count; i++ ) { AddPolice( hall.Name, street, interior, edges[i], edges[i + 1], null ); people++; }
			var lead = AddPolice( hall.Name, street, interior, street.Lo, street.Hi, null );
			var second = AddPolice( hall.Name, street, interior, street.Lo, street.Hi, lead );
			lead.Pair = second;
			people += 2;
		}

		// Warzone gangs: squads spread evenly along the road, heading alternate ways.
		if ( WarGangHalls.Contains( hall.Name ) )
		{
			for ( int k = 0; k < WarSquads; k++ )
			{
				var squad = new WarSquad { Name = $"{hall.Name} Squad {k + 1}", Street = street, Dir = k % 2 == 0 ? 1 : -1 };
				float a = street.Lo + (street.Hi - street.Lo) * (k + 0.5f) / Math.Max( 1, WarSquads );
				people += AddSquad( hall.Name, street, interior, squad, street.Point( a, street.Center ) );
			}
		}

		// On the street: evenly spaced along it (with a little jitter), loiterers at the nearest house.
		int streetCount = StreetCount( hall.Name );
		int loiter = (int)MathF.Round( streetCount * LoiterShare );
		var fronts = houses.Where( h => FrontDoor( h ) is not null ).ToList();
		for ( int i = 0; i < streetCount; i++ )
		{
			// Loiterers spread evenly among the walkers: i is one when the running share ticks over.
			bool isLoiter = fronts.Count > 0 && (i + 1) * loiter / streetCount > i * loiter / streetCount;
			float t = (i + 0.5f) / streetCount;
			float a = street.Lo + (street.Hi - street.Lo) * t;
			if ( isLoiter )
			{
				var near = fronts.OrderBy( h => MathF.Abs( street.AngleOf( FrontDoor( h ).Value ) - a ) ).First();
				fronts.Remove( near );
				Add( hall.Name, NpcCharacter.CivRole.Loiter, street, near, interior );
			}
			else Add( hall.Name, NpcCharacter.CivRole.Walker, street, null, interior, a );
			people++;
		}
		Log.Info( $"CivilianSpawner: {people} civilians in {hall.Name} ({hall.Station.GameObject.Name})" );
	}

	/// <summary>
	/// Evict the Homeless (<see cref="QuestLog"/>): pick a random wrecked house in one of <paramref name="station"/>'s
	/// <see cref="HomelessHalls"/> and hand its squatters over to the quest. If the hall's populated, the ones living there
	/// now are released from the spawner (it won't refill or empty them away); otherwise a fresh lot are made. Either way they
	/// stay until killed (or the quest despawns them), and the house is marked <see cref="StationHouse.Evicting"/> so the
	/// spawner leaves it alone. Null if there's nowhere to evict. Host only.
	/// </summary>
	public static (StationHouse House, List<NpcCharacter> Squatters)? TakeSquatters( Ship station )
	{
		var me = _active;
		if ( !me.IsValid() || !station.IsValid() ) return null;
		var locks = HouseLocks.Of( me.Scene );
		var candidates = me._halls.Where( h => h.Station == station && h.Interior.IsValid() && me.HomelessHalls.Contains( h.Name ) )
			.SelectMany( h => h.Houses.Where( x => x.IsValid() && IsRuin( x ) && !x.Occupied && !x.Evicting && x.Rooms.Count > 0 && locks?.IsOwned( x ) != true ).Select( x => (Hall: h, House: x) ) )
			.ToList();
		if ( candidates.Count == 0 ) return null;
		var (hall, house) = candidates[Random.Shared.Next( candidates.Count )];
		house.Evicting = true;

		var squatters = new List<NpcCharacter>();
		foreach ( var s in me._slots.Where( s => s.Role == NpcCharacter.CivRole.Homeless && s.House == house ).ToList() )
		{
			if ( s.Npc.IsValid() && !s.Npc.IsDead ) squatters.Add( s.Npc );
			me._slots.Remove( s );     // queued ones never spawn now (OnUpdate checks _slots)
		}
		if ( squatters.Count == 0 )
		{
			int n = Random.Shared.Next( me.HomelessMin, Math.Max( me.HomelessMin, me.HomelessMax ) + 1 );
			for ( int i = 0; i < n; i++ )
			{
				var slot = new Slot { Hall = hall.Name, Role = NpcCharacter.CivRole.Homeless, Street = hall.Street, House = house, Interior = hall.Interior };
				me.Spawn( slot );      // never added to _slots: the quest owns it
				if ( slot.Npc.IsValid() ) squatters.Add( slot.Npc );
			}
		}
		return (house, squatters);
	}

	void Add( string hall, NpcCharacter.CivRole role, CivStreet street, StationHouse house, ShipInterior interior, float angle = float.NaN )
	{
		var slot = new Slot { Hall = hall, Role = role, Street = street, House = house, Interior = interior };
		_slots.Add( slot );
		_toSpawn.Enqueue( (slot, angle) );
	}

	/// <summary>Queue a squad's members round <paramref name="at"/>: a rifle first, then pistols, shotguns and bats.</summary>
	int AddSquad( string hall, CivStreet street, ShipInterior interior, WarSquad squad, Vector2 at )
	{
		int n = Random.Shared.Next( WarSquadMin, Math.Max( WarSquadMin, WarSquadMax ) + 1 );
		for ( int i = 0; i < n; i++ )
		{
			var slot = new Slot { Hall = hall, Role = NpcCharacter.CivRole.None, Street = street, Interior = interior, Squad = squad, Weapon = SquadWeapon( i ) };
			slot.Spot = SquadSpot( street, at, i );
			_slots.Add( slot );
			_toSpawn.Enqueue( (slot, float.NaN) );
		}
		return n;
	}

	static ItemDefinition SquadWeapon( int i )
	{
		if ( i == 0 ) return Items.RustyRifle;
		float r = Random.Shared.Float();
		return r < 0.45f ? Items.RustyPistol : r < 0.7f ? Items.RustyShotgun : Items.BaseballBat;
	}

	static Vector2 SquadSpot( CivStreet street, Vector2 at, int i ) =>
		street.Point( street.AngleOf( at ) - i * 80f / street.Center, Math.Clamp( at.Length + Random.Shared.Float( -120f, 120f ), street.RoadIn + 60f, street.RoadOut - 60f ) );

	Slot AddPolice( string hall, CivStreet street, ShipInterior interior, float lo, float hi, Slot pair )
	{
		var slot = new Slot { Hall = hall, Role = NpcCharacter.CivRole.None, Street = street, Interior = interior, Police = true, BeatLo = lo, BeatHi = hi, Pair = pair };
		_slots.Add( slot );
		_toSpawn.Enqueue( (slot, float.NaN) );
		return slot;
	}

	void Spawn( Slot s, float angle = float.NaN )
	{
		if ( s.Police )
		{
			// The pair's second joins its partner if that one's about; otherwise anywhere on the beat.
			var partner = s.Pair?.Npc is NpcCharacter n && n.IsValid() && !n.IsDead ? n : null;
			var at = partner is not null
				? new Vector2( partner.LocalPosition.x, partner.LocalPosition.y ) + new Vector2( Random.Shared.Float( -60f, 60f ), Random.Shared.Float( -60f, 60f ) )
				: s.Street.Point( float.IsNaN( angle ) ? Random.Shared.Float( s.BeatLo, s.BeatHi ) : angle, s.Street.Center + Random.Shared.Float( -150f, 150f ) );
			var cop = NpcCharacter.Spawn( s.Interior, new Vector3( at.x, at.y, 0 ) );
			cop.LocalRotation = Rotation.FromYaw( Random.Shared.Float( 0f, 360f ) );
			cop.MakePolice( s.Street, s.BeatLo, s.BeatHi, partner );
			s.Npc = cop;
			s.Gone = false;
			return;
		}
		if ( s.Squad is not null )
		{
			var wg = NpcCharacter.Spawn( s.Interior, new Vector3( s.Spot.x, s.Spot.y, 0 ) );
			wg.LocalRotation = Rotation.FromYaw( Random.Shared.Float( 0f, 360f ) );
			wg.MakeWarGang( s.Squad, s.Weapon );
			s.Npc = wg;
			s.Gone = false;
			return;
		}
		if ( s.Crew is not null )
		{
			s.Crew.Members.RemoveAll( m => !m.IsValid() || m.IsDead );
			var gm = NpcCharacter.Spawn( s.Interior, new Vector3( s.Spot.x, s.Spot.y, 0 ) );
			gm.MakeAlleyGang( s.Crew, s.Spot, s.Weapon, s.Street, s.Dealer );
			s.Npc = gm;
			s.Gone = false;
			return;
		}
		Vector2 p; float yaw;
		switch ( s.Role )
		{
			case NpcCharacter.CivRole.Home:
			case NpcCharacter.CivRole.Homeless:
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
				angle += Random.Shared.Float( -0.3f, 0.3f ) * (s.Street.Hi - s.Street.Lo) / Math.Max( 1, StreetCount( s.Hall ) );
				p = s.Street.Point( angle, s.Street.Center + Random.Shared.Float( -200f, 200f ) );
				yaw = Random.Shared.Float( 0f, 360f );
				break;
			}
		}

		var npc = NpcCharacter.Spawn( s.Interior, new Vector3( p.x, p.y, 0 ) );
		npc.LocalRotation = Rotation.FromYaw( yaw );
		npc.MakeCivilian( s.Role, s.Street, s.Role is NpcCharacter.CivRole.Home or NpcCharacter.CivRole.Homeless ? s.House : null );
		s.Npc = npc;
		s.Gone = false;
	}

	void Refill()
	{
		RefillSquads();
		foreach ( var s in _slots )
		{
			if ( s.Npc.IsValid() && !s.Npc.IsDead ) continue;
			if ( s.Npc is null ) continue;     // still queued to spawn
			if ( !s.Gone ) { s.Gone = true; s.SinceGone = 0f; continue; }
			if ( s.Squad is not null ) continue;   // squads come back whole (RefillSquads)
			if ( s.SinceGone < RefillDelay || !s.Interior.IsValid() ) continue;
			if ( s.Role == NpcCharacter.CivRole.Homeless && (!s.House.IsValid() || s.House.Occupied || s.House.Evicting) ) continue;   // a gang's in, or a bounty's on them
			if ( s.Role == NpcCharacter.CivRole.Home && (!s.House.IsValid() || s.House.Occupied || HouseLocks.Of( Scene )?.IsOwned( s.House ) == true) ) continue;   // a gang's in, or a player lives there now

			// Somewhere nobody's watching.
			var spot = s.Crew is not null ? s.Spot
				: s.Police ? s.Street.Point( Random.Shared.Float( s.BeatLo, s.BeatHi ), s.Street.Center )
				: s.Role == NpcCharacter.CivRole.Walker
				? s.Street.Point( Random.Shared.Float( s.Street.Lo, s.Street.Hi ), s.Street.Center )
				: s.House.Center2;
			var world = s.Interior.Ship.WorldTransform.PointToWorld( new Vector3( spot.x, spot.y, 0 ) );
			if ( AnyPlayerWithin( world, RefillMinDistance ) ) continue;
			Spawn( s, s.Role == NpcCharacter.CivRole.Walker || s.Police ? s.Street.AngleOf( spot ) : float.NaN );
		}
	}

	/// <summary>A squad that's all dead (for <see cref="RefillDelay"/>) comes back whole, at a spot on its road nobody can see.</summary>
	void RefillSquads()
	{
		foreach ( var group in _slots.Where( s => s.Squad is not null ).GroupBy( s => s.Squad ).ToList() )
		{
			var squad = group.Key;
			var slots = group.ToList();
			if ( slots.Any( s => s.Npc is null || (s.Npc.IsValid() && !s.Npc.IsDead) ) ) continue;   // queued, or someone's standing
			if ( slots.Any( s => !s.Gone || s.SinceGone < RefillDelay ) || !slots[0].Interior.IsValid() ) continue;
			var street = squad.Street;
			var ship = slots[0].Interior.Ship;
			Vector2? at = null;
			for ( int tries = 0; tries < 12 && at is null; tries++ )
			{
				var p = street.Point( Random.Shared.Float( street.Lo, street.Hi ), street.Center );
				if ( !AnyPlayerWithin( ship.WorldTransform.PointToWorld( new Vector3( p.x, p.y, 0 ) ), RefillMinDistance ) ) at = p;
			}
			if ( at is not Vector2 spot ) continue;
			squad.Members.Clear();
			squad.Target = null;
			squad.Dir = Random.Shared.Next( 2 ) == 0 ? -1 : 1;
			for ( int i = 0; i < slots.Count; i++ )
			{
				slots[i].Spot = SquadSpot( street, spot, i );
				Spawn( slots[i] );
			}
			Log.Info( $"CivilianSpawner: {squad.Name} back ({slots.Count})" );
		}
	}

	// ───────────────────────────── Police reinforcements ─────────────────────────────

	void Reinforce()
	{
		foreach ( var dead in _backup.Keys.Where( p => !p.IsValid() ).ToList() )
		{
			foreach ( var c in _backup[dead].Cops ) if ( c.IsValid() ) c.GameObject.Destroy();
			_backup.Remove( dead );
		}

		foreach ( var pilot in Scene.GetAllComponents<PlayerPilot>() )
		{
			var wanted = pilot.GetComponent<Wanted>();
			if ( wanted is null ) continue;
			_backup.TryGetValue( pilot, out var b );
			b?.Cops.RemoveAll( c => !c.IsValid() );

			if ( wanted.Stars < ReinforceStars )
			{
				// Clean for a minute: send them home.
				if ( b is not null && !wanted.IsWanted && wanted.SinceClean > ReinforceDespawn )
				{
					foreach ( var c in b.Cops ) c.GameObject.Destroy();
					_backup.Remove( pilot );
				}
				continue;
			}

			if ( b is null ) { b = new Backup { SinceSpawn = 0f }; _backup[pilot] = b; }
			var ch = pilot.Character;
			if ( b.SinceSpawn < ReinforceInterval || b.Cops.Count( c => !c.IsDead ) >= ReinforceMax ) continue;
			if ( !ch.IsValid() || ch.IsEva || !ch.IsOnFoot || ch.Health <= 0f ) continue;
			if ( HallOf( ch ) is not HallInfo hall ) continue;   // not in a station's housing hall
			if ( SpawnReinforcement( hall, ch ) is NpcCharacter cop ) { b.Cops.Add( cop ); b.SinceSpawn = 0f; }
		}
	}

	/// <summary>The housing hall (district) a player on foot is in: the hall of the house they're in, else the hall whose
	/// road they're on or beside (alleys reach back from it). Null elsewhere on the station, or off it.</summary>
	HallInfo HallOf( PlayerCharacter ch )
	{
		var p = new Vector2( ch.LocalPosition.x, ch.LocalPosition.y );
		var halls = _halls.Where( h => h.Interior.IsValid() && h.Interior.Ship == ch.Ship ).ToList();
		if ( halls.Count == 0 ) return null;
		if ( StationHouse.At( ch.Ship, p ) is StationHouse house ) return halls.FirstOrDefault( h => h.Name == house.Hall );
		return halls.Where( h => { float a = h.Street.AngleOf( p ); return a >= h.Street.Lo - 0.05f && a <= h.Street.Hi + 0.05f && MathF.Abs( p.Length - h.Street.Center ) < h.Street.HalfWidth + 1500f; } )
			.OrderBy( h => MathF.Abs( p.Length - h.Street.Center ) ).FirstOrDefault();
	}

	/// <summary>One officer on <paramref name="hall"/>'s road, as near <paramref name="target"/> along it as possible while
	/// out of every player's view, already after them. Null if there's no such spot right now.</summary>
	NpcCharacter SpawnReinforcement( HallInfo hall, PlayerCharacter target )
	{
		var street = hall.Street;
		var ship = hall.Interior.Ship;
		float targetAngle = street.AngleOf( new Vector2( target.LocalPosition.x, target.LocalPosition.y ) );
		Vector2? best = null; float bestGap = float.MaxValue;
		const int samples = 24;
		for ( int i = 0; i < samples; i++ )
		{
			float a = street.Lo + (street.Hi - street.Lo) * (i + 0.5f) / samples;
			var at = street.Point( a, street.Center + Random.Shared.Float( -100f, 100f ) );
			if ( AnyPlayerWithin( ship.WorldTransform.PointToWorld( new Vector3( at.x, at.y, 0 ) ), ReinforceMinDistance ) ) continue;
			float gap = MathF.Abs( a - targetAngle );
			if ( gap < bestGap ) { bestGap = gap; best = at; }
		}
		if ( best is not Vector2 spot ) return null;

		var cop = NpcCharacter.Spawn( hall.Interior, new Vector3( spot.x, spot.y, 0 ) );
		var toward = new Vector2( target.LocalPosition.x, target.LocalPosition.y ) - spot;
		cop.LocalRotation = Rotation.FromYaw( MathF.Atan2( toward.y, toward.x ).RadianToDegree() );
		cop.MakePolice( street, street.Lo, street.Hi );
		cop.GameObject.Name = "Police Officer (Backup)";
		cop.PoliceReinforce( target );
		Log.Info( $"CivilianSpawner: police backup in {hall.Name} for {target.GameObject.Name}" );
		return cop;
	}

	/// <summary>
	/// The middle of each cross alley in a hall (ship-local): the gaps in each row of houses along the road. Houses in a
	/// block share party walls, so the only real gaps between neighbours are the alleys (setup_station.py: ALLEY wide).
	/// </summary>
	public static List<Vector2> AlleysOf( List<StationHouse> houses, CivStreet street )
	{
		var mid = street.Mid.RadianToDegree();
		float Rel( float deg ) { float a = (deg - mid) % 360f; if ( a > 180f ) a -= 360f; if ( a < -180f ) a += 360f; return a; }
		var result = new List<Vector2>();
		var spans = houses.Where( h => h.RoomBoxes.Count > 0 )
			.Select( h => (A0: h.RoomBoxes.Min( b => Rel( b.x ) ), A1: h.RoomBoxes.Max( b => Rel( b.y ) ), R0: h.RoomBoxes.Min( b => b.z ), R1: h.RoomBoxes.Max( b => b.w )) )
			.ToList();
		foreach ( var row in spans.GroupBy( sp => (sp.R0 + sp.R1) * 0.5f < street.Center ) )
		{
			var ordered = row.OrderBy( sp => sp.A0 ).ToList();
			float r = (row.Min( sp => sp.R0 ) + row.Max( sp => sp.R1 )) * 0.5f;
			float minGap = 300f / r * 180f / MathF.PI;      // well over a party wall's thickness, under an alley's width
			float reach = ordered[0].A1;
			for ( int i = 1; i < ordered.Count; i++ )
			{
				if ( ordered[i].A0 - reach > minGap )
				{
					float a = ((reach + ordered[i].A0) * 0.5f + mid).DegreeToRadian();
					result.Add( new Vector2( MathF.Cos( a ), MathF.Sin( a ) ) * r );
				}
				reach = MathF.Max( reach, ordered[i].A1 );
			}
		}
		return result;
	}

	/// <summary>
	/// Which alleys (indices into <paramref name="alleys"/>) get a black market dealer: one per alley block - the two alleys
	/// facing each other across the road - picking one of the pair at random. Blocks in order along the road alternate
	/// weapons/armor and drugs/tools (weapons first).
	/// </summary>
	static Dictionary<int, string> DealerAlleys( List<Vector2> alleys, CivStreet street )
	{
		var result = new Dictionary<int, string>();
		var order = Enumerable.Range( 0, alleys.Count ).OrderBy( i => street.AngleOf( alleys[i] ) ).ToList();
		float join = (street.Hi - street.Lo) * 0.08f;     // across-the-road partners line up; blocks are much further apart
		var blocks = new List<List<int>>();
		foreach ( var i in order )
		{
			if ( blocks.Count > 0 && street.AngleOf( alleys[i] ) - street.AngleOf( alleys[blocks[^1][^1]] ) <= join ) blocks[^1].Add( i );
			else blocks.Add( new List<int> { i } );
		}
		for ( int b = 0; b < blocks.Count; b++ )
			result[blocks[b][Random.Shared.Next( blocks[b].Count )]] = b % 2 == 0 ? BlackMarket.Weapons : BlackMarket.Drugs;
		return result;
	}

	/// <summary>A wrecked house (setup_station.py's "ruin" state, slums and warzone): nobody ordinary lives there.</summary>
	public static bool IsRuin( StationHouse h ) => h.State == "ruin";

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
