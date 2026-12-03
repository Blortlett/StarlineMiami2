using System;

namespace SpaceBox;

/// <summary>
/// Scatters asteroids around so there's something to judge speed and drift against.
/// Rocks on the flight plane are solid physics props you can bump; rocks below the plane are
/// background-only and give the top-down view some parallax depth (the "2.5D" bit).
/// Generated locally on every client from <see cref="Seed"/>, so nothing needs networking.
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

	readonly List<(GameObject go, Rotation spin)> _spinners = new();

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
	}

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
			_spinners.Add( (go, Rotation.FromAxis( axis, rng.Float( 2f, 10f ) )) );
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

	protected override void OnUpdate()
	{
		foreach ( var (go, spin) in _spinners )
		{
			if ( !go.IsValid() ) continue;
			go.WorldRotation = Rotation.Slerp( Rotation.Identity, spin, Time.Delta ) * go.WorldRotation;
		}
	}
}
