using System;

namespace SpaceBox;

/// <summary>
/// Fills the pirate station's patrol zones (<see cref="PatrolZone"/>, under the station's "Patrol Zones" object) once,
/// on the host, when the station is built:
/// <list type="bullet">
/// <item>Housing: every house gets 1-2 pirates OR 1-2 scientists walking its rooms; the houses are split evenly between
/// the two (shuffled; with an odd count the last one is a coin toss).</item>
/// <item>Workshops: pirates only, <see cref="WorkshopPerRoom"/> per room. Ruins: <see cref="RuinsPirates"/> pirates spread far apart,
/// each keeping to its own patch.</item>
/// <item>Lab: <see cref="LabPerRoom"/> people per lab room, <see cref="LabScientistShare"/> of them scientists (working
/// at the benches, wandering room to room), the rest pirates patrolling.</item>
/// </list>
/// Pirates: tier 1, rusty pistols and rifles (PirateBrain.cs). Scientists: unarmed, flee from gunfire and deaths
/// (ScientistBrain.cs). Nobody is refilled when killed (yet).
/// </summary>
[Title( "Pirate Station Spawner" ), Category( "SpaceBox" ), Icon( "groups" )]
public class PirateStationSpawner : Component
{
	/// <summary>People in the lab per lab room (rounded).</summary>
	[Property] public float LabPerRoom { get; set; } = 1.2f;

	/// <summary>Share of the lab's people who are scientists (the rest are pirates).</summary>
	[Property, Range( 0f, 1f )] public float LabScientistShare { get; set; } = 0.75f;

	/// <summary>Pirates in the workshops per workshop room (rounded; pirates only).</summary>
	[Property] public float WorkshopPerRoom { get; set; } = 0.6f;

	/// <summary>Pirates spread out over the ruined area, each keeping to its own patch.</summary>
	[Property] public int RuinsPirates { get; set; } = 5;

	/// <summary>Share of pirates carrying a rifle (the rest a pistol). All rusty.</summary>
	[Property, Range( 0f, 1f )] public float RifleShare { get; set; } = 0.35f;

	/// <summary>Seed for who lives where (0 = different every time).</summary>
	[Property] public int Seed { get; set; }

	bool _done;
	TimeSince _sinceStart;

	/// <summary>Everyone it spawned (for tests).</summary>
	public List<NpcCharacter> Spawned { get; } = new();

	protected override void OnStart() => _sinceStart = 0f;

	protected override void OnUpdate()
	{
		if ( _done || !Net.IsAuthority ) return;
		var ship = GetComponentInParent<Ship>();
		var interior = ship?.GetComponentInChildren<ShipInterior>();
		if ( !interior.IsValid() || interior.Walls.Count == 0 || _sinceStart < 0.5f ) return;   // walls not built yet
		_done = true;
		Populate( interior );
	}

	void Populate( ShipInterior interior )
	{
		var rng = Seed != 0 ? new Random( Seed ) : new Random();
		var zones = GetComponentsInChildren<PatrolZone>( true ).Where( z => z.RoomCount > 0 ).ToList();

		// Houses: half to pirates, half to scientists.
		var houses = zones.Where( z => z.Kind == "house" ).OrderBy( _ => rng.Next() ).ToList();
		int pirateHouses = houses.Count / 2 + (houses.Count % 2 == 1 && rng.Next( 2 ) == 0 ? 1 : 0);
		for ( int i = 0; i < houses.Count; i++ )
		{
			bool pirates = i < pirateHouses;
			int n = rng.Next( 1, 3 );
			var rooms = Enumerable.Range( 0, houses[i].RoomCount ).OrderBy( _ => rng.Next() ).ToList();
			for ( int k = 0; k < n; k++ ) Add( interior, houses[i], rooms[k % rooms.Count], pirates, rng );
		}

		// The lab: mostly scientists, spread over the rooms.
		foreach ( var lab in zones.Where( z => z.IsLab ) )
		{
			int people = Math.Max( 1, (int)MathF.Round( lab.RoomCount * LabPerRoom ) );
			int scientists = (int)MathF.Round( people * LabScientistShare );
			var rooms = Enumerable.Range( 0, lab.RoomCount ).OrderBy( _ => rng.Next() ).ToList();
			for ( int k = 0; k < people; k++ ) Add( interior, lab, rooms[k % rooms.Count], k >= scientists, rng );
		}

		// Workshops: pirates only, in different rooms.
		foreach ( var ws in zones.Where( z => z.Kind == "workshop" ) )
		{
			int people = Math.Max( 1, (int)MathF.Round( ws.RoomCount * WorkshopPerRoom ) );
			var rooms = Enumerable.Range( 0, ws.RoomCount ).OrderBy( _ => rng.Next() ).ToList();
			for ( int k = 0; k < people; k++ ) Add( interior, ws, rooms[k % rooms.Count], true, rng );
		}

		// The ruins: a few pirates far apart (each new one at the spot furthest from those already placed).
		foreach ( var open in zones.Where( z => z.IsOpen ) )
		{
			var spots = open.Spots( 0 ).Select( s => s.At ).ToList();
			var posts = new List<Vector2> { spots[rng.Next( spots.Count )] };
			while ( posts.Count < Math.Min( RuinsPirates, spots.Count ) )
				posts.Add( spots.OrderByDescending( s => posts.Min( q => (q - s).LengthSquared ) ).First() );
			foreach ( var post in posts )
			{
				var npc = NpcCharacter.Spawn( interior, new Vector3( post.x, post.y, 0 ) );
				npc.MakePirate( open, Gun( rng ), post );
				Spawned.Add( npc );
			}
		}

		int p = Spawned.Count( s => s.IsPirate ), sc = Spawned.Count( s => s.IsScientist );
		Log.Info( $"Pirate station: {p} pirates, {sc} scientists in {zones.Count} zones" );
	}

	void Add( ShipInterior interior, PatrolZone zone, int room, bool pirate, Random rng )
	{
		var spot = zone.RandomSpot( room, rng ).At;
		var npc = NpcCharacter.Spawn( interior, new Vector3( spot.x, spot.y, 0 ) );
		if ( pirate ) npc.MakePirate( zone, Gun( rng ) );
		else npc.MakeScientist( zone );
		Spawned.Add( npc );
	}

	/// <summary>Is it done populating (the station's walls are built and everyone is in)?</summary>
	public bool Populated => _done;

	/// <summary>Living pirates it spawned.</summary>
	public int LivingPirates => Spawned.Count( n => n.IsValid() && !n.IsDead && n.IsPirate );

	/// <summary>Host: top the station up to at least <paramref name="min"/> living pirates (a raid needs something to
	/// shoot): new ones go to random rooms of the houses and workshops. Returns how many it added.</summary>
	public int EnsurePirates( int min )
	{
		if ( !_done || !Net.IsAuthority ) return 0;
		var interior = GetComponentInParent<Ship>()?.GetComponentInChildren<ShipInterior>();
		var zones = GetComponentsInChildren<PatrolZone>( true ).Where( z => z.RoomCount > 0 && (z.Kind == "house" || z.Kind == "workshop") ).ToList();
		if ( !interior.IsValid() || zones.Count == 0 ) return 0;
		Spawned.RemoveAll( n => !n.IsValid() );
		var rng = new Random();
		int added = 0;
		while ( LivingPirates < min )
		{
			var zone = zones[rng.Next( zones.Count )];
			Add( interior, zone, rng.Next( zone.RoomCount ), true, rng );
			added++;
		}
		if ( added > 0 ) Log.Info( $"Pirate station: {added} pirates moved in ({LivingPirates} now)" );
		return added;
	}

	ItemDefinition Gun( Random rng ) => rng.Float( 0f, 1f ) < RifleShare ? Items.RustyRifle : Items.RustyPistol;
}
