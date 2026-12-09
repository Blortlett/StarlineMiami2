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

	/// <summary>Show the starter sector in the editor (not saved: edit a sector in its prefab).</summary>
	[Property] public bool PreviewInEditor { get; set; } = true;

	/// <summary>Show every sector in the editor, not just the starter (two trade stations and more: slow).</summary>
	[Property] public bool PreviewAllInEditor { get; set; }

	IEnumerable<SectorDefinition> Previewed => PreviewAllInEditor ? AllSectors : AllSectors.Where( s => s == MyStarter );

	/// <summary>Where the star is (it's only drawn on the system map). Each sector's sunlight comes from here.</summary>
	[Property] public Vector3 StarPosition { get; set; } = new( -450000, -200000, 0 );

	/// <summary>The scene's sun: turned to face away from the star, and tinted, for the sector you're in. Empty = the
	/// scene's first directional light.</summary>
	[Property] public DirectionalLight Sun { get; set; }

	/// <summary>The scene's nebula backdrop: given the sector's material. Empty = the <see cref="SpaceBox.Backdrop"/>'s renderer.</summary>
	[Property] public ModelRenderer Backdrop { get; set; }

	/// <summary>The sector this machine's camera is in (null in deep space).</summary>
	public SectorDefinition Current { get; private set; }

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

	/// <summary>The solar system: every sector (the scene lists them, so they load with it). Empty = every sector asset
	/// that happens to be loaded.</summary>
	[Property] public List<SectorDefinition> System { get; set; } = new();

	/// <summary>This scene's sectors, closest to the star first.</summary>
	public IReadOnlyList<SectorDefinition> AllSectors
	{
		get
		{
			// Read many times a frame (At, CentreAt, the streamer itself): rebuilt once a second at most, or when the
			// system list changes (sector assets can turn up late in the editor).
			int count = System?.Count ?? -1;
			if ( _allSectors is not null && _allSectorsAt < 1f && count == _allSectorsCount ) return _allSectors;
			_allSectorsAt = 0f;
			_allSectorsCount = count;
			return _allSectors = (System is { Count: > 0 } ? System.Where( s => s is not null ) : ResourceLibrary.GetAll<SectorDefinition>())
				.Where( s => s.Prefab is not null ).OrderBy( s => s.Order ).ToList();
		}
	}

	List<SectorDefinition> _allSectors;
	RealTimeSince _allSectorsAt;
	int _allSectorsCount;

	/// <summary>The active scene's sectors, closest to the star first.</summary>
	public static IReadOnlyList<SectorDefinition> Sectors =>
		Of( Game.ActiveScene )?.AllSectors ?? ResourceLibrary.GetAll<SectorDefinition>().Where( s => s.Prefab is not null ).OrderBy( s => s.Order ).ToList();

	/// <summary>The sector new players start in.</summary>
	public static SectorDefinition Starter => Sectors.FirstOrDefault( s => s.IsStarter ) ?? Sectors.FirstOrDefault();

	SectorDefinition MyStarter => AllSectors.FirstOrDefault( s => s.IsStarter ) ?? AllSectors.FirstOrDefault();

	/// <summary>The centre of the sector a world position is in (the origin in deep space).</summary>
	public static Vector3 CentreAt( Vector3 worldPosition ) => At( worldPosition )?.Position ?? Vector3.Zero;

	/// <summary>The sector a world position is in, or null (deep space).</summary>
	public static SectorDefinition At( Vector3 worldPosition )
	{
		var all = Sectors;
		SectorDefinition best = null;
		float bestD = float.MaxValue;
		for ( int i = 0; i < all.Count; i++ )
		{
			var s = all[i];
			if ( !s.Contains( worldPosition ) ) continue;
			float d = s.Position.WithZ( 0 ).Distance( worldPosition.WithZ( 0 ) );
			if ( d < bestD ) { bestD = d; best = s; }
		}
		return best;
	}

	public static SectorStreamer Of( Scene scene )
	{
		if ( _of.IsValid() && _of.Scene == scene ) return _of;
		return _of = scene?.GetAllComponents<SectorStreamer>().FirstOrDefault();
	}

	static SectorStreamer _of;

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
		_clientWants.Clear();
		Ensure( MyStarter );
	}

	protected override void OnEnabled()
	{
		if ( Scene.IsEditor && PreviewInEditor ) foreach ( var s in Previewed ) Ensure( s );
	}

	protected override void OnDisabled()
	{
		if ( Scene.IsEditor ) UnloadAll();
	}

	protected override void OnValidate()
	{
		if ( !Scene.IsEditor ) return;
		UnloadAll();
		if ( PreviewInEditor && Active ) foreach ( var s in Previewed ) Ensure( s );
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
		id = Guid.TryParse( SiteSpawn.Content( sector.Prefab )?["__guid"]?.ToString(), out var prefabRoot ) ? SiteSpawn.Derive( sector.Guid, prefabRoot ) : Guid.Empty;
		if ( id != Guid.Empty ) _rootIds[sector] = id;
		return id;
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
				foreach ( var s in Previewed ) Ensure( s );
			}
			return;
		}

		// Where the players are: on the host every player (in a ship or on foot); on a client only our own camera.
		// A ship on a jump's travel wants only its destination: the sectors it passes on the way aren't loaded.
		_points.Clear();
		_jumpTargets.Clear();
		bool travelling = ShipOf( PlayerPilot.Local ) is Ship mine && mine.JumpPhase == JumpPhase.Travel;
		if ( Scene.Camera.IsValid() && !travelling ) _points.Add( Scene.Camera.WorldPosition );
		UpdateLook();
		if ( Simulates )
			foreach ( var pilot in Scene.GetAllComponents<PlayerPilot>() )
			{
				var ship = ShipOf( pilot );
				if ( ship?.HostJumpTarget is SectorDefinition target ) _jumpTargets.Add( target );
				if ( ship.IsValid() && ship.JumpPhase == JumpPhase.Travel ) continue;
				if ( pilot.Ship.IsValid() ) _points.Add( pilot.Ship.WorldPosition );
				if ( pilot.Character.IsValid() ) _points.Add( pilot.Character.WorldPosition );
			}

		bool loadedOne = false;
		foreach ( var s in AllSectors )
		{
			bool loaded = IsLoaded( s );
			// Sent in the host's snapshot when we joined: track it (it unloads like any other if we don't want it).
			if ( !loaded && Scene.Directory.FindByGuid( RootIdOf( s ) ).IsValid() ) { Ensure( s ); loaded = true; }
			bool wanted = s == Destination || _jumpTargets.Contains( s ) || NearAnyPoint( s, loaded ? UnloadMargin : 1f )
				|| (Simulates && AnyClientWants( s ));
			if ( wanted )
			{
				if ( loaded ) _loaded[s].SinceWanted = 0;
				else if ( !loadedOne ) { Ensure( s ); loadedOne = true; }   // one a frame: a sector is a big build
			}
			else if ( loaded && _loaded[s].SinceWanted > UnloadDelay ) Unload( s );
		}

		if ( !Simulates ) TellHost();

		// Destroyed from outside (e.g. by a test): forget it.
		_dead.Clear();
		foreach ( var kv in _loaded ) if ( !kv.Value.Root.IsValid() ) _dead.Add( kv.Key );
		foreach ( var dead in _dead ) _loaded.Remove( dead );
	}

	// Every frame, so no lambdas or LINQ (they allocate).
	readonly List<SectorDefinition> _dead = new();

	bool NearAnyPoint( SectorDefinition s, float margin )
	{
		for ( int i = 0; i < _points.Count; i++ ) if ( s.Contains( _points[i], margin ) ) return true;
		return false;
	}

	bool AnyClientWants( SectorDefinition s )
	{
		if ( _clientWants.Count == 0 ) return false;
		foreach ( var kv in _clientWants )
			if ( kv.Value.Contains( s.ResourcePath ) && Connection.Find( kv.Key ) is not null ) return true;
		return false;
	}

	readonly HashSet<SectorDefinition> _jumpTargets = new();

	/// <summary>The ship a player is in: flying it, or aboard it on foot.</summary>
	static Ship ShipOf( PlayerPilot pilot ) =>
		pilot is null ? null : pilot.Ship.IsValid() ? pilot.Ship : pilot.Character.IsValid() && pilot.Character.Ship.IsValid() ? pilot.Character.Ship : null;

	// ───────────────────────────── Clients tell the host where they are ─────────────────────────────
	// A client's character can be somewhere the host hasn't loaded (an admin teleport now, a jump's arrival later). Its
	// parent - a station in that sector - doesn't exist on the host, so the host can't tell where it is from its position.
	// So each client tells the host which sectors it has loaded, and the host keeps those loaded too.

	readonly Dictionary<Guid, HashSet<string>> _clientWants = new();
	string _told;

	void TellHost()
	{
		var mine = string.Join( ";", LoadedSectors.Select( x => x.ResourcePath ).OrderBy( x => x ) );
		if ( mine == _told || !Networking.IsActive ) return;
		_told = mine;
		WantSectors( mine );
	}

	/// <summary>Host: does <paramref name="connection"/> have <paramref name="sector"/> loaded? (Unknown yet = yes.)</summary>
	public bool ConnectionWants( Guid connection, SectorDefinition sector ) =>
		!_clientWants.TryGetValue( connection, out var paths ) || paths.Contains( sector.ResourcePath );

	[Rpc.Host]
	static void WantSectors( string paths )
	{
		var me = Of( Game.ActiveScene );
		if ( me is null || Rpc.Caller is null ) return;
		me._clientWants[Rpc.Caller.Id] = paths.Split( ';', StringSplitOptions.RemoveEmptyEntries ).ToHashSet();
	}

	// ───────────────────────────── The look of the sector you're in ─────────────────────────────

	void UpdateLook()
	{
		// Not set in the inspector: the scene's (only) sun and its nebula backdrop.
		if ( !Sun.IsValid() ) Sun = Scene.GetAllComponents<DirectionalLight>().FirstOrDefault();
		if ( !Backdrop.IsValid() ) Backdrop = Scene.GetAllComponents<SpaceBox.Backdrop>().FirstOrDefault()?.GetComponent<ModelRenderer>();
		var cam = Scene.Camera;
		var here = cam.IsValid() ? At( cam.WorldPosition ) : null;
		if ( here == Current ) return;
		Current = here;
		if ( here is null ) return;   // deep space: keep the last sector's look

		if ( Sun.IsValid() )
		{
			// Light travels from the star to the sector: keep the scene's pitch, turn the yaw.
			var dir = (here.Position - StarPosition).WithZ( 0 );
			var angles = Sun.WorldRotation.Angles();
			if ( dir.Length > 1f ) Sun.WorldRotation = Rotation.From( angles.pitch, Rotation.LookAt( dir ).Yaw(), 0 );
			Sun.LightColor = here.SunColor;
		}
		if ( Backdrop.IsValid() && here.Backdrop is not null )
		{
			Backdrop.MaterialOverride = here.Backdrop;
			Backdrop.Tint = here.BackdropTint;
		}
	}
}
