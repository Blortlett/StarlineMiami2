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

	readonly List<(GameObject go, Rotation spin)> _spinners = new();

	protected override void OnStart()
	{
		if ( Models.Count == 0 ) return;

		var rng = new Random( Seed );

		for ( int i = 0; i < SolidCount; i++ )
			Spawn( rng, true );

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

		var go = new GameObject( GameObject, true, solid ? "Asteroid" : "Asteroid (bg)" );
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = WorldPosition + pos;
		go.WorldRotation = Rotation.From( rng.Float( 0, 360 ), rng.Float( 0, 360 ), rng.Float( 0, 360 ) );
		go.WorldScale = scale;

		var renderer = go.Components.Create<ModelRenderer>();
		renderer.Model = model;

		if ( solid )
		{
			// Heavy and static-ish: ships bounce off, rocks barely move. Kinematic rocks would be
			// cheaper, but nudging a rock with a bomber is half the fun.
			var col = go.Components.Create<SphereCollider>();
			col.Radius = model.Bounds.Size.Length * 0.25f;
			col.Center = model.Bounds.Center;

			var rb = go.Components.Create<Rigidbody>();
			rb.Gravity = false;
			rb.MassOverride = 20000f * scale * scale;
			rb.LinearDamping = 0.6f;
			rb.AngularDamping = 0.2f;
			rb.Locking = new PhysicsLock { Z = true };
		}
		else
		{
			renderer.Tint = BackgroundTint;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			var axis = new Vector3( rng.Float( -1, 1 ), rng.Float( -1, 1 ), rng.Float( -1, 1 ) ).Normal;
			_spinners.Add( (go, Rotation.FromAxis( axis, rng.Float( 2f, 10f ) )) );
		}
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
