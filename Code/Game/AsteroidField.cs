using System;

namespace SpaceBox;

/// <summary>
/// Scatters asteroids around so there's something to judge speed and drift against.
/// Rocks on the flight plane are solid physics props you can bump; rocks below the plane are
/// background-only and give the top-down view some parallax depth (the "2.5D" bit).
/// Generated locally on every client from <see cref="Seed"/>, so nothing needs networking.
///
/// A field belongs to a sector (<see cref="SectorStreamer"/>), and its object id is the same on every machine, so mining
/// messages name the field by id. When the host unloads a sector its fields remember their mined rocks
/// (<see cref="Memory"/>) and put them back when it loads again.
/// </summary>
[Title( "Asteroid Field" ), Category( "SpaceBox" ), Icon( "scatter_plot" )]
public class AsteroidField : Component
{
	[Property] public List<Model> Models { get; set; } = new();
	[Property] public int Seed { get; set; } = 1337;
	[Property] public float Radius { get; set; } = 31500f;

	/// <summary>Leave this area clear so you don't spawn inside a rock.</summary>
	[Property] public float ClearRadius { get; set; } = 3150f;

	/// <summary>Rocks also keep this far outside every station's footprint (static ships), so none spawn inside one.</summary>
	[Property] public float StationClearance { get; set; } = 2000f;

	[Property, Group( "Flight Plane" )] public int SolidCount { get; set; } = 90;
	[Property, Group( "Flight Plane" )] public RangedFloat SolidScale { get; set; } = new( 0.6f, 4f );

	[Property, Group( "Background" )] public int BackgroundCount { get; set; } = 260;
	[Property, Group( "Background" )] public RangedFloat BackgroundDepth { get; set; } = new( -9190f, -1575f );
	[Property, Group( "Background" )] public RangedFloat BackgroundScale { get; set; } = new( 1f, 8f );
	[Property, Group( "Background" )] public Color BackgroundTint { get; set; } = new Color( 0.45f, 0.5f, 0.6f );

	/// <summary>Solid (flight-plane) asteroids are mineable. They get this tint so they read clearly against the background rocks.</summary>
	[Property, Group( "Mining" )] public Color MineableTint { get; set; } = new Color( 1.15f, 0.95f, 0.78f );
	/// <summary>Rock per unit of asteroid scale (a scale-2 rock holds about 2x this).</summary>
	[Property, Group( "Mining" )] public float RockPerScale { get; set; } = 22f;

	/// <summary>A guaranteed cluster of small mineable rocks around the spawn, within spacewalk tether range.
	/// The ring round the spawn is cut into <see cref="StarterSegments"/> slices; this many of them, picked at random,
	/// get one rock each. Two neighbouring slices always stay empty, so there's a way out for the ship.</summary>
	[Property, Group( "Starter Cluster" )] public int StarterCount { get; set; } = 4;
	[Property, Group( "Starter Cluster" )] public int StarterSegments { get; set; } = 8;
	[Property, Group( "Starter Cluster" )] public RangedFloat StarterDistance { get; set; } = new( 750f, 1350f );
	[Property, Group( "Starter Cluster" )] public RangedFloat StarterScale { get; set; } = new( 0.5f, 1.2f );

	readonly List<(GameObject go, ModelRenderer renderer, Rotation spin)> _spinners = new();

	// ───────────────────────────── Mining over the network ─────────────────────────────
	// The rocks are local objects made from the seed, so they're found by field id + RockId. The RPCs are static: they find
	// the field themselves, so they don't depend on it being networked.

	/// <summary>A rock the host changed, kept while its field's sector is unloaded.</summary>
	public record struct RockSave( int Id, int Remaining, bool Depleted, Vector3 Position, float RespawnAt );

	/// <summary>Host: changed rocks of fields that aren't loaded, by field id. Cleared when the game starts.</summary>
	public static readonly Dictionary<Guid, List<RockSave>> Memory = new();

	readonly List<Mineable> _rocks = new();
	readonly Dictionary<int, float> _pendingMine = new();
	TimeSince _sinceMineSent;
	readonly Dictionary<Guid, RealTimeSince> _lastMineBy = new();

	/// <summary>The fastest mining there is (the ship Mining Laser), Rock per second. Requests are capped to this.</summary>
	public const float MaxMineRate = 6f;

	/// <summary>How far from a rock's centre a player may mine it: Mining Laser range plus a rock's size plus slack for lag.</summary>
	public const float MineReach = 4500f;

	public Mineable RockById( int id ) => id >= 0 && id < _rocks.Count ? _rocks[id] : null;

	/// <summary>The field closest to a world point (the one in that sector), or null.</summary>
	public static AsteroidField Nearest( Scene scene, Vector3 point ) =>
		scene.GetAllComponents<AsteroidField>().OrderBy( f => f.WorldPosition.WithZ( 0 ).Distance( point.WithZ( 0 ) ) ).FirstOrDefault();

	static AsteroidField Find( Guid field ) => Game.ActiveScene?.Directory.FindByGuid( field )?.GetComponent<AsteroidField>();

	/// <summary>Client: add to the amount we'll ask the host for (sent five times a second).</summary>
	public void QueueMine( Mineable rock, float amount )
	{
		_pendingMine[rock.RockId] = _pendingMine.GetValueOrDefault( rock.RockId ) + amount;
	}

	protected override void OnUpdate()
	{
		// Client: ask once, from the first update - a joining client's fields start while it is still loading the
		// host's snapshot, before it can send anything.
		if ( !_askedState && Networking.IsActive && !Networking.IsHost )
		{
			_askedState = true;
			RequestState( GameObject.Id );
		}

		if ( _pendingMine.Count > 0 && _sinceMineSent > 0.2f )
		{
			foreach ( var (id, amount) in _pendingMine ) RequestMine( GameObject.Id, id, amount );
			_pendingMine.Clear();
			_sinceMineSent = 0f;
		}
		UpdateSpinners();
	}

	/// <summary>Host: a player mined rock <paramref name="id"/>. The amount is capped by how long since their last
	/// request at <see cref="MaxMineRate"/>, and they must be near it (on a spacewalk, or in a ship they own).</summary>
	[Rpc.Host]
	public static void RequestMine( Guid fieldId, int id, float amount )
	{
		var field = Find( fieldId );
		var rock = field?.RockById( id );
		var who = Net.CallerId;
		if ( rock is null || rock.IsDepleted || amount <= 0f ) return;

		float elapsed = field._lastMineBy.TryGetValue( who, out var last ) ? MathF.Min( last, 1f ) : 0.25f;
		field._lastMineBy[who] = 0f;
		amount = MathF.Min( amount, MaxMineRate * MathF.Max( elapsed, 0.05f ) * 1.5f );

		var scene = field.Scene;
		var ch = Net.CharacterOf( scene, who );
		bool near = (ch.IsValid() && ch.IsEva && Net.Distance2D( ch.WorldPosition, rock.WorldPosition ) < MineReach)
			|| scene.GetAllComponents<Ship>().Any( s => !s.IsStatic && s.Network.OwnerId == who && Net.Distance2D( s.WorldPosition, rock.WorldPosition ) < MineReach );
		if ( !near ) return;

		if ( Net.InventoryOf( scene, who ) is PlayerInventory inv ) rock.Mine( amount, inv );
	}

	/// <summary>Host: tell everyone a rock's state (after mining, depletion or respawn).</summary>
	public void Publish( Mineable rock )
	{
		if ( Networking.IsActive && Networking.IsHost && rock.RockId >= 0 )
			RockState( GameObject.Id, rock.RockId, rock.Remaining, rock.IsDepleted, rock.WorldPosition );
	}

	/// <summary>Host: bring a player who just joined up to date with every rock that has changed.</summary>
	public void SendStateTo( Connection connection )
	{
		using ( Rpc.FilterInclude( connection ) )
			foreach ( var rock in _rocks.Where( r => r.IsValid() && r.Touched ) )
				RockState( GameObject.Id, rock.RockId, rock.Remaining, rock.IsDepleted, rock.WorldPosition );
	}

	/// <summary>Client: our copy of a field was just made (we joined, or its sector loaded here); ask for its changed rocks.</summary>
	[Rpc.Host]
	static void RequestState( Guid fieldId )
	{
		if ( Rpc.Caller is null ) return;
		Find( fieldId )?.SendStateTo( Rpc.Caller );
	}

	[Rpc.Broadcast]
	static void RockState( Guid fieldId, int id, int remaining, bool depleted, Vector3 position )
	{
		if ( Net.IsAuthority ) return;
		Find( fieldId )?.RockById( id )?.ApplyState( remaining, depleted, position );
	}

	/// <summary>Host: the sector is unloading (or the game ending): remember the rocks that changed.</summary>
	protected override void OnDestroy()
	{
		if ( Scene.IsEditor || !Net.IsAuthority ) return;
		var changed = _rocks.Where( r => r.IsValid() && r.Touched ).Select( r => r.Save() ).ToList();
		if ( changed.Count > 0 ) Memory[GameObject.Id] = changed;
		else Memory.Remove( GameObject.Id );
	}

	protected override void OnStart()
	{
		if ( Models.Count == 0 ) return;

		// Stations' footprints (field-local XY centre, keep-out radius). Read from their colliders: their OnStart may not have run yet.
		_stations = Scene.GetAllComponents<Ship>()
			.Where( s => s.IsStatic && s.FootprintRadius() is not null )
			.Select( s => ((s.WorldPosition - WorldPosition).WithZ( 0 ), s.FootprintRadius().Value + StationClearance) )
			.ToList();

		var rng = new Random( Seed );

		for ( int i = 0; i < SolidCount; i++ )
			Spawn( rng, true );

		foreach ( var segment in PickStarterSegments( rng ) )
			SpawnStarter( rng, segment );

		for ( int i = 0; i < BackgroundCount; i++ )
			Spawn( rng, false );

		// Host: rocks mined before the sector last unloaded. (A client asks the host for its changed rocks: OnUpdate.)
		if ( Net.IsAuthority && Memory.Remove( GameObject.Id, out var saved ) )
			foreach ( var save in saved ) if ( RockById( save.Id ) is Mineable rock ) rock.Pending = save;
	}

	bool _askedState;

	void Spawn( Random rng, bool solid )
	{
		var model = Models[rng.Next( Models.Count )];
		if ( model is null ) return;

		Vector3 pos;
		int tries = 0;
		do
		{
			pos = new Vector3( rng.Float( -1f, 1f ), rng.Float( -1f, 1f ), 0 ) * Radius;
		}
		while ( ((solid && pos.Length < ClearRadius) || InsideStation( pos )) && ++tries < 20 );

		float scale = solid
			? rng.Float( SolidScale.Min, SolidScale.Max )
			: rng.Float( BackgroundScale.Min, BackgroundScale.Max );

		if ( !solid )
			pos.z = rng.Float( BackgroundDepth.Min, BackgroundDepth.Max );

		var go = new GameObject( GameObject, true, solid ? "Asteroid (mineable)" : "Asteroid (bg)" );
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = WorldPosition + pos;
		go.WorldRotation = Rotation.From( rng.Float( 0, 360 ), rng.Float( 0, 360 ), rng.Float( 0, 360 ) );
		go.WorldScale = scale;

		var renderer = go.Components.Create<ModelRenderer>();
		renderer.Model = model;

		if ( solid )
		{
			MakeMineable( go, model, scale, () => RandomFieldPoint( Random.Shared ) );
		}
		else
		{
			renderer.Tint = BackgroundTint;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			var axis = new Vector3( rng.Float( -1, 1 ), rng.Float( -1, 1 ), rng.Float( -1, 1 ) ).Normal;
			_spinners.Add( (go, renderer, Rotation.FromAxis( axis, rng.Float( 2f, 10f ) )) );
		}
	}

	/// <summary>Static, solid, mineable: everything you can bump into on the flight plane can be mined.</summary>
	void MakeMineable( GameObject go, Model model, float scale, Func<Vector3> respawnAt )
	{
		var col = go.Components.Create<SphereCollider>();
		col.Radius = model.Bounds.Size.Length * 0.25f;
		col.Center = model.Bounds.Center;
		col.Static = true;

		var renderer = go.GetComponent<ModelRenderer>();
		renderer.Tint = MineableTint;

		var m = go.Components.Create<Mineable>();
		m.RockId = _rocks.Count;
		m.Field = this;
		_rocks.Add( m );
		m.MaxAmount = Math.Max( 8, (int)(RockPerScale * scale * MathF.Max( 1f, model.Bounds.Size.x / 300f )) );
		m.RespawnPosition = respawnAt;
	}

	Vector3 RandomFieldPoint( Random rng )
	{
		Vector3 p;
		int tries = 0;
		do p = new Vector3( rng.Float( -1f, 1f ), rng.Float( -1f, 1f ), 0 ) * Radius;
		while ( (p.Length < ClearRadius || InsideStation( p )) && ++tries < 20 );
		return WorldPosition + p;
	}

	List<(Vector3 centre, float radius)> _stations = new();

	/// <summary>Is this field-local point (XY) inside a station's keep-out circle?</summary>
	bool InsideStation( Vector3 p ) => _stations.Any( s => p.WithZ( 0 ).Distance( s.centre ) < s.radius );

	/// <summary>Which ring slices get a starter rock: random ones, never the two neighbouring slices kept as the exit lane.</summary>
	List<int> PickStarterSegments( Random rng )
	{
		int n = Math.Max( 3, StarterSegments );
		int lane = rng.Next( n );
		var free = Enumerable.Range( 0, n ).Where( s => s != lane && s != (lane + 1) % n ).OrderBy( _ => rng.Next() ).ToList();
		return free.Take( Math.Clamp( StarterCount, 0, free.Count ) ).ToList();
	}

	/// <summary>A point in ring slice <paramref name="segment"/>, kept off its edges so rocks in neighbouring slices don't touch.</summary>
	Vector3 RandomStarterPoint( Random rng, int segment )
	{
		float slice = 360f / Math.Max( 3, StarterSegments );
		var dir = Rotation.FromYaw( (segment + rng.Float( 0.25f, 0.75f )) * slice ).Forward;
		return WorldPosition + dir * rng.Float( StarterDistance.Min, StarterDistance.Max );
	}

	void SpawnStarter( Random rng, int segment )
	{
		var model = Models[rng.Next( Models.Count )];
		if ( model is null ) return;
		var go = new GameObject( GameObject, true, "Asteroid (starter)" );
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = RandomStarterPoint( rng, segment );
		go.WorldRotation = Rotation.From( rng.Float( 0, 360 ), rng.Float( 0, 360 ), rng.Float( 0, 360 ) );
		float scale = rng.Float( StarterScale.Min, StarterScale.Max );
		go.WorldScale = scale;
		go.Components.Create<ModelRenderer>().Model = model;
		// Starter rocks come back in their own slice near the spawn, so the start area never runs dry and the lane stays open.
		MakeMineable( go, model, scale, () => RandomStarterPoint( Random.Shared, segment ) );
	}

	/// <summary>Turn the background rocks the camera can see (a slow tumble nobody can time: the ones out of view just wait).</summary>
	void UpdateSpinners()
	{
		if ( Application.IsDedicatedServer || _spinners.Count == 0 ) return;
		var cam = Scene.Camera;
		if ( !cam.IsValid() ) return;
		var frustum = cam.GetFrustum();
		float dt = Time.Delta;
		for ( int i = 0; i < _spinners.Count; i++ )
		{
			var (go, renderer, spin) = _spinners[i];
			if ( !go.IsValid() || !renderer.IsValid() || !frustum.IsInside( renderer.Bounds, true ) ) continue;
			go.WorldRotation = Rotation.Slerp( Rotation.Identity, spin, dt ) * go.WorldRotation;
		}
	}
}
