using System;

namespace SpaceBox;

/// <summary>
/// Keeps the sector populated with NPC ships doing jobs. Each <see cref="Entry"/> is a job's prefab and how
/// many of it should be alive; losses are replaced after <see cref="RefillDelay"/>. Destroyed NPC ships
/// don't respawn in place - the wreck is cleared and a fresh ship arrives from the edge of the sector
/// (police: near their station). A derelict (a boarded miner whose captain is dead) counts as alive until nobody has
/// been aboard or near it for <see cref="DerelictDespawnTime"/>; then it's removed and replaced the same way.
/// Put it on a sector's root (in the sector prefab): the sector's rim is centred on it, police come from that sector's
/// station, and when the sector unloads its ships go with it. Host only.
///
/// Haven: 2 police (<see cref="PatrolJob"/>), 2 explorers (<see cref="ExploreJob"/>) and 3 miners (<see cref="MineJob"/>,
/// prefabs/npcs/miner.prefab), the miners arriving from the sector edge. Other sectors have their own mix.
/// </summary>
[Title( "NPC Spawner" ), Category( "SpaceBox" ), Icon( "groups" )]
public class NpcSpawner : Component
{
	public enum SpawnArea
	{
		/// <summary>A random point on the rim of the sector.</summary>
		SectorEdge,
		/// <summary>On the patrol ring of a <see cref="PoliceStation"/>.</summary>
		Station,
	}

	public class Entry
	{
		/// <summary>Label for the inspector and logs, e.g. "Police".</summary>
		[Property] public string Name { get; set; } = "NPC";
		/// <summary>Ship prefab with an <see cref="AIPilot"/> and an <see cref="NpcJob"/>.</summary>
		[Property] public GameObject Prefab { get; set; }
		/// <summary>How many should be alive at once.</summary>
		[Property] public int Count { get; set; } = 1;
		[Property] public SpawnArea Area { get; set; } = SpawnArea.SectorEdge;

		public override string ToString() => $"{Name} x{Count}";
	}

	[Property] public List<Entry> Entries { get; set; } = new();

	/// <summary>Seconds between losing a ship and its replacement arriving.</summary>
	[Property] public float RefillDelay { get; set; } = 30f;

	/// <summary>Radius of the sector rim for edge spawns. 0 = the asteroid field's radius.</summary>
	[Property] public float SectorRadius { get; set; } = 0f;

	/// <summary>A derelict (boarded ship whose captain is dead) is removed once nobody has been aboard or near it
	/// (<see cref="Boardable.WatchDistance"/>) for this many seconds; a replacement arrives after <see cref="RefillDelay"/>.</summary>
	[Property] public float DerelictDespawnTime { get; set; } = 45f;

	/// <summary>Seconds a destroyed NPC's wreck stays (invisible) before it's removed.</summary>
	[Property] public float WreckLifetime { get; set; } = 3f;

	readonly Dictionary<Entry, List<Ship>> _alive = new();
	readonly Dictionary<Entry, List<TimeUntil>> _refills = new();
	readonly List<(Ship ship, TimeUntil removeAt)> _wrecks = new();

	/// <summary>Live (not destroyed) ships spawned for an entry.</summary>
	public IReadOnlyList<Ship> AliveFor( Entry e ) => _alive.TryGetValue( e, out var l ) ? l : Array.Empty<Ship>();

	/// <summary>Only the host runs the NPCs. The spawner is a scene object (not network-spawned), so IsProxy is false on
	/// every client too: without the host check each joining client spawned its own set of NPCs.</summary>
	bool IsSimulator => !IsProxy && ( !Networking.IsActive || Networking.IsHost );

	protected override void OnStart()
	{
		if ( !IsSimulator ) return;
		foreach ( var e in Entries )
			for ( int i = 0; i < e.Count; i++ ) Spawn( e );
	}

	/// <summary>The sector is unloading: its traffic goes with it (they're at the scene root, not under the sector).</summary>
	protected override void OnDestroy()
	{
		if ( !IsSimulator ) return;
		foreach ( var s in _alive.Values.SelectMany( l => l ).Concat( _wrecks.Select( w => w.ship ) ) )
			if ( s.IsValid() ) s.GameObject.Destroy();
		_alive.Clear(); _wrecks.Clear();
	}

	protected override void OnFixedUpdate()
	{
		if ( !IsSimulator ) return;

		foreach ( var e in Entries )
		{
			var alive = For( _alive, e );
			var refills = For( _refills, e );

			// Losses: a destroyed or deleted ship starts a refill timer.
			for ( int i = alive.Count - 1; i >= 0; i-- )
			{
				var s = alive[i];
				if ( s.IsValid() && !s.IsDead && s.GetComponent<Boardable>() is Boardable b && b.IsDerelict && b.SinceWatched > DerelictDespawnTime )
				{
					// Looted and left: clear it away quietly (nobody's looking) and send a new one later.
					alive.RemoveAt( i );
					s.GameObject.Destroy();
					refills.Add( RefillDelay );
					continue;
				}
				if ( s.IsValid() && !s.IsDead ) continue;
				alive.RemoveAt( i );
				if ( s.IsValid() ) _wrecks.Add( (s, WreckLifetime) );
				refills.Add( RefillDelay );
			}

			// The count went up (inspector/test): fill straight away. Down: let natural losses bring it down.
			while ( alive.Count + refills.Count < e.Count ) refills.Add( 0f );

			for ( int i = refills.Count - 1; i >= 0; i-- )
			{
				if ( refills[i] > 0f ) continue;
				refills.RemoveAt( i );
				if ( alive.Count < e.Count ) Spawn( e );
			}
		}

		for ( int i = _wrecks.Count - 1; i >= 0; i-- )
		{
			if ( _wrecks[i].removeAt > 0f ) continue;
			if ( _wrecks[i].ship.IsValid() ) _wrecks[i].ship.GameObject.Destroy();
			_wrecks.RemoveAt( i );
		}
	}

	static List<T> For<T>( Dictionary<Entry, List<T>> d, Entry e )
	{
		if ( !d.TryGetValue( e, out var l ) ) d[e] = l = new List<T>();
		return l;
	}

	/// <summary>Spawn one ship for an entry now. Returns it, or null if the prefab is missing.</summary>
	public Ship Spawn( Entry e )
	{
		if ( !e.Prefab.IsValid() ) { Log.Warning( $"NpcSpawner: {e.Name} has no prefab" ); return null; }

		var (pos, yaw) = PickSpawn( e );
		var go = e.Prefab.Clone( new Transform( pos, Rotation.FromYaw( yaw ) ) );
		go.Name = $"{e.Name} {For( _alive, e ).Count + 1}";

		var ship = go.GetComponent<Ship>();
		if ( !ship.IsValid() ) { Log.Warning( $"NpcSpawner: {e.Name} prefab has no Ship" ); go.Destroy(); return null; }
		ship.RespawnAfterDeath = false;
		if ( go.GetComponent<ShipLoadout>() is ShipLoadout loadout ) loadout.InfiniteFuel = true;

		go.Components.GetOrCreate<SectorVisibility>();   // only sent to players with its sector loaded
		if ( Networking.IsActive ) go.NetworkSpawn();
		For( _alive, e ).Add( ship );
		return ship;
	}

	(Vector3 pos, float yaw) PickSpawn( Entry e )
	{
		var r = Random.Shared;
		float angle = r.Float( 0f, 360f );

		var centre = WorldPosition.WithZ( 0 );
		if ( e.Area == SpawnArea.Station && PoliceStation.Nearest( Scene, centre ) is PoliceStation st && st.WorldPosition.WithZ( 0 ).Distance( centre ) < Radius() * 1.5f )
		{
			var p = st.WorldPosition.WithZ( 0 ) + Rotation.FromYaw( angle ).Forward * st.PatrolRadius;
			return (p, angle + 90f);   // already heading round the ring
		}

		float radius = Radius();
		// The rim can cross a big station: try other angles rather than spawn inside its hull.
		for ( int tries = 0; tries < 12 && InsideStation( centre + Rotation.FromYaw( angle ).Forward * radius ); tries++ )
			angle = r.Float( 0f, 360f );
		var edge = centre + Rotation.FromYaw( angle ).Forward * radius;
		return (edge, angle + 180f);   // facing into the sector
	}

	float Radius() => SectorRadius > 0f ? SectorRadius
		: AsteroidField.Nearest( Scene, WorldPosition ) is AsteroidField f ? f.Radius : 30000f;

	/// <summary>Within a station's footprint (static ship), plus a margin for the spawned ship itself?</summary>
	bool InsideStation( Vector3 p ) => Scene.GetAllComponents<Ship>()
		.Any( s => s.IsStatic && s.WorldPosition.WithZ( 0 ).Distance( p.WithZ( 0 ) ) < (s.FootprintRadius() ?? 0f) + 1500f );
}
