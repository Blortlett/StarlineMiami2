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

	/// <summary>A guaranteed cluster of small mineable rocks around the spawn, within spacewalk tether range.</summary>
	[Property, Group( "Starter Cluster" )] public int StarterCount { get; set; } = 9;
	[Property, Group( "Starter Cluster" )] public RangedFloat StarterDistance { get; set; } = new( 750f, 1350f );
	[Property, Group( "Starter Cluster" )] public RangedFloat StarterScale { get; set; } = new( 0.5f, 1.2f );

	readonly List<(GameObject go, Rotation spin)> _spinners = new();

	protected override void OnStart()
	{
		if ( Models.Count == 0 ) return;

		var rng = new Random( Seed );

		for ( int i = 0; i < SolidCount; i++ )
			Spawn( rng, true );

		for ( int i = 0; i < StarterCount; i++ )
			SpawnStarter( rng, i );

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
		while ( solid && pos.Length < ClearRadius && ++tries < 20 );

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
		while ( p.Length < ClearRadius && ++tries < 20 );
		return WorldPosition + p;
	}

	Vector3 RandomStarterPoint( Random rng )
	{
		var dir = Rotation.FromYaw( rng.Float( 0f, 360f ) ).Forward;
		return WorldPosition + dir * rng.Float( StarterDistance.Min, StarterDistance.Max );
	}

	void SpawnStarter( Random rng, int i )
	{
		var model = Models[rng.Next( Models.Count )];
		if ( model is null ) return;
		var go = new GameObject( GameObject, true, "Asteroid (starter)" );
		go.NetworkMode = NetworkMode.Never;
		// Evenly around the spawn so some are always close to the airlock.
		var dir = Rotation.FromYaw( i * 360f / Math.Max( 1, StarterCount ) + rng.Float( -15f, 15f ) ).Forward;
		go.WorldPosition = WorldPosition + dir * rng.Float( StarterDistance.Min, StarterDistance.Max );
		go.WorldRotation = Rotation.From( rng.Float( 0, 360 ), rng.Float( 0, 360 ), rng.Float( 0, 360 ) );
		float scale = rng.Float( StarterScale.Min, StarterScale.Max );
		go.WorldScale = scale;
		go.Components.Create<ModelRenderer>().Model = model;
		// Starter rocks come back near the spawn, so the start area never runs dry.
		MakeMineable( go, model, scale, () => RandomStarterPoint( Random.Shared ) );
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
