using System;

namespace SpaceBox;

/// <summary>
/// Loads sectors (<see cref="SectorDefinition"/>) in and out around the players. Put it on the Game Manager.
///
/// The host (or an offline game) keeps a sector loaded while any player is in it; a client keeps the one its camera is
/// in. Both also keep <see cref="Destination"/> (a jump's target) loaded. A sector nobody wants any more unloads after
/// <see cref="UnloadDelay"/>. Every machine builds a sector itself from its prefab, with the same object ids
/// (<see cref="SiteSpawn.Instantiate"/>); a client that receives one in the host's snapshot (joining mid-game) adopts it.
///
/// Networked objects standing in a sector (players, NPCs, ships, pickups) aren't part of it. Before it unloads they're
/// moved out: on the host, ships and players are kept (at the scene root) and NPCs and pickups are removed with it; on
/// a client every networked object is kept (it's the host's to remove) and <see cref="NetParent"/> puts it back when
/// the sector loads again. Asteroid fields remember mined rocks while unloaded (<see cref="AsteroidField"/>).
/// </summary>
[Title( "Sector Streamer" ), Category( "SpaceBox/World" ), Icon( "public" )]
public sealed class SectorStreamer : Component, Component.ExecuteInEditor
{
	/// <summary>A loaded sector stays wanted until you're this many times its radius away.</summary>
	[Property] public float UnloadMargin { get; set; } = 1.25f;

	/// <summary>Seconds a sector stays loaded after nobody wants it.</summary>
	[Property] public float UnloadDelay { get; set; } = 10f;

	/// <summary>Show every sector in the editor (not saved: edit a sector in its prefab).</summary>
	[Property] public bool PreviewInEditor { get; set; } = true;

	/// <summary>Also keep this sector loaded here (a jump's destination). Null = none.</summary>
	public SectorDefinition Destination { get; set; }

	sealed class Loaded
	{
		public SectorDefinition Def;
		public GameObject Root;
		public RealTimeSince SinceWanted;
	}

	readonly Dictionary<SectorDefinition, Loaded> _loaded = new();
	readonly List<Vector3> _points = new();

	/// <summary>Every sector, closest to the star first.</summary>
	public static IReadOnlyList<SectorDefinition> Sectors =>
		ResourceLibrary.GetAll<SectorDefinition>().Where( s => s.Prefab is not null ).OrderBy( s => s.Order ).ToList();

	/// <summary>The sector new players start in.</summary>
	public static SectorDefinition Starter => Sectors.FirstOrDefault( s => s.IsStarter ) ?? Sectors.FirstOrDefault();

	/// <summary>The sector a world position is in, or null (deep space).</summary>
	public static SectorDefinition At( Vector3 worldPosition ) =>
		Sectors.Where( s => s.Contains( worldPosition ) ).OrderBy( s => s.Position.WithZ( 0 ).Distance( worldPosition.WithZ( 0 ) ) ).FirstOrDefault();

	public static SectorStreamer Of( Scene scene ) => scene?.GetAllComponents<SectorStreamer>().FirstOrDefault();

	public bool IsLoaded( SectorDefinition sector ) => sector is not null && _loaded.TryGetValue( sector, out var l ) && l.Root.IsValid();

	/// <summary>Sectors loaded here.</summary>
	public IEnumerable<SectorDefinition> LoadedSectors => _loaded.Values.Where( l => l.Root.IsValid() ).Select( l => l.Def );

	/// <summary>The built root of a loaded sector, or null.</summary>
	public GameObject RootOf( SectorDefinition sector ) => IsLoaded( sector ) ? _loaded[sector].Root : null;

	/// <summary>The sector this object is in (it's somewhere under a sector's root), or null.</summary>
	public SectorDefinition SectorOf( GameObject go )
	{
		for ( var p = go; p.IsValid() && p is not Sandbox.Scene; p = p.Parent )
			foreach ( var l in _loaded.Values ) if ( l.Root == p ) return l.Def;
		return null;
	}

	bool Simulates => !Networking.IsActive || Networking.IsHost;

	protected override void OnAwake()
	{
		if ( Scene.IsEditor ) return;
		// The host builds the starter sector straight away: players spawn there. A joining client adopts it from the
		// host's snapshot instead (or builds it when its pilot asks: SpaceGameManager.StationStartFor).
		if ( !Simulates ) return;
		AsteroidField.Memory.Clear();
		Ensure( Starter );
	}

	protected override void OnEnabled()
	{
		if ( Scene.IsEditor && PreviewInEditor ) foreach ( var s in Sectors ) Ensure( s );
	}

	protected override void OnDisabled()
	{
		if ( Scene.IsEditor ) UnloadAll();
	}

	protected override void OnValidate()
	{
		if ( !Scene.IsEditor ) return;
		UnloadAll();
		if ( PreviewInEditor && Active ) foreach ( var s in Sectors ) Ensure( s );
	}

	void UnloadAll()
	{
		foreach ( var l in _loaded.Values.ToList() ) if ( l.Root.IsValid() ) l.Root.Destroy();
		_loaded.Clear();
	}

	/// <summary>Make sure a sector is loaded here (adopting the host's copy if this machine was sent one). Returns its root.</summary>
	public GameObject Ensure( SectorDefinition sector )
	{
		if ( sector is null || sector.Prefab is null ) return null;
		if ( _loaded.TryGetValue( sector, out var l ) && l.Root.IsValid() ) { l.SinceWanted = 0; return l.Root; }
		var id = sector.Guid;
		if ( id == Guid.Empty ) { Log.Warning( $"Sector {sector.ResourcePath}: Id '{sector.Id}' isn't a guid" ); return null; }

		var root = Scene.Directory.FindByGuid( RootIdOf( sector ) );
		if ( !root.IsValid() )
		{
			root = SiteSpawn.Instantiate( sector.Prefab, id, null );
			if ( !root.IsValid() ) return null;
			root.WorldPosition = sector.Position;
		}
		root.Name = $"Sector {sector.DisplayName}";
		if ( Scene.IsEditor ) root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
		_loaded[sector] = new Loaded { Def = sector, Root = root, SinceWanted = 0 };
		return root;
	}

	readonly Dictionary<SectorDefinition, Guid> _rootIds = new();

	/// <summary>The id the sector's root has on every machine.</summary>
	public Guid RootIdOf( SectorDefinition sector )
	{
		if ( _rootIds.TryGetValue( sector, out var id ) ) return id;
		id = Guid.TryParse( sector.Prefab?.RootObject?["__guid"]?.ToString(), out var prefabRoot ) ? SiteSpawn.Derive( sector.Guid, prefabRoot ) : Guid.Empty;
		return _rootIds[sector] = id;
	}

	/// <summary>Unload a sector here now (moving networked objects out of it first).</summary>
	public void Unload( SectorDefinition sector )
	{
		if ( sector is null || !_loaded.Remove( sector, out var l ) || !l.Root.IsValid() ) return;
		var networked = new List<GameObject>();
		FindNetworked( l.Root, networked );
		foreach ( var go in networked )
		{
			bool keep = !Simulates || go.GetComponent<Ship>().IsValid() || go.GetComponent<PlayerCharacter>().IsValid();
			if ( keep ) go.SetParent( null, true );
			else go.Destroy();
		}
		l.Root.Destroy();
	}

	/// <summary>Network-spawned objects under <paramref name="go"/> (the top-most of each).</summary>
	static void FindNetworked( GameObject go, List<GameObject> into )
	{
		foreach ( var c in go.Children )
		{
			if ( c.NetworkMode == NetworkMode.Object ) into.Add( c );
			else FindNetworked( c, into );
		}
	}

	RealTimeSince _sinceEditorCheck;

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor )
		{
			// The sector assets may not be loaded yet when the scene opens: build the preview once they are.
			if ( PreviewInEditor && _loaded.Count == 0 && _sinceEditorCheck > 2f )
			{
				_sinceEditorCheck = 0;
				foreach ( var s in Sectors ) Ensure( s );
			}
			return;
		}

		// Where the players are: on the host every player (in a ship or on foot); on a client only our own camera.
		_points.Clear();
		if ( Scene.Camera.IsValid() ) _points.Add( Scene.Camera.WorldPosition );
		if ( Simulates )
			foreach ( var pilot in Scene.GetAllComponents<PlayerPilot>() )
			{
				if ( pilot.Ship.IsValid() ) _points.Add( pilot.Ship.WorldPosition );
				if ( pilot.Character.IsValid() ) _points.Add( pilot.Character.WorldPosition );
			}

		bool loadedOne = false;
		foreach ( var s in Sectors )
		{
			bool loaded = IsLoaded( s );
			// Sent in the host's snapshot when we joined: track it (it unloads like any other if we don't want it).
			if ( !loaded && Scene.Directory.FindByGuid( RootIdOf( s ) ).IsValid() ) { Ensure( s ); loaded = true; }
			bool wanted = s == Destination || _points.Any( p => s.Contains( p, loaded ? UnloadMargin : 1f ) );
			if ( wanted )
			{
				if ( loaded ) _loaded[s].SinceWanted = 0;
				else if ( !loadedOne ) { Ensure( s ); loadedOne = true; }   // one a frame: a sector is a big build
			}
			else if ( loaded && _loaded[s].SinceWanted > UnloadDelay ) Unload( s );
		}

		// Destroyed from outside (e.g. by a test): forget it.
		foreach ( var dead in _loaded.Where( kv => !kv.Value.Root.IsValid() ).Select( kv => kv.Key ).ToList() ) _loaded.Remove( dead );
	}
}
