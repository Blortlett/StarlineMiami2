using System;

namespace SpaceBox;

/// <summary>
/// A local-only flying bolt. Every client simulates its own copy (spawned by RPC); only the copy
/// marked <see cref="Settings.Authoritative"/> (the shooter's machine) applies damage and pushes.
/// Moves in OnUpdate and sweeps a sphere from last position to new position, so fast bolts can't
/// tunnel through thin ships.
/// </summary>
public class Projectile : Component
{
	public struct Settings
	{
		public Vector3 Position;
		public Vector3 Velocity;
		public float Damage;
		public float Lifetime;
		public GameObject Shooter;
		public bool Authoritative;
		public Color Color;
		public float Brightness;
		public float Length;
		public float Width;
		public float LightRadius;
		public float ImpactImpulse;
	}

	public Settings Config;
	public Vector3 Velocity;
	protected TimeSince Age;
	protected GameObject Visual;
	protected PointLight Light;

	public static Projectile Create( Scene scene, Settings s )
	{
		var go = CreateObject( scene, s, "Projectile" );
		var p = go.Components.Create<Projectile>();
		p.Init( s );

		// The bolt itself: a stretched glowing sphere along the flight direction.
		p.Visual = Effects.CreateGlow( go, s.Color * s.Brightness, new Vector3( s.Length, s.Width, s.Width ) );
		if ( s.LightRadius > 0f ) p.Light = Effects.CreateLight( go, s.Color, s.LightRadius );
		return p;
	}

	protected static GameObject CreateObject( Scene scene, Settings s, string name )
	{
		var go = new GameObject( true, name );
		go.NetworkMode = NetworkMode.Never;
		// Weapons fire inside FixedUpdate, and transforms set there get fixed-update interpolation -
		// which would visibly blend a brand-new bolt in from its default pose. Bolts move themselves
		// every frame anyway, so they never need it.
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NoInterpolation;
		go.WorldPosition = s.Position;
		go.WorldRotation = Rotation.LookAt( s.Velocity.WithZ( 0 ) );
		return go;
	}

	protected void Init( Settings s )
	{
		Config = s;
		Velocity = s.Velocity.WithZ( 0 );
		Age = 0f;
	}

	protected override void OnUpdate()
	{
		float dt = Time.Delta;
		if ( Age > Config.Lifetime ) { OnExpired(); return; }

		Steer( dt );

		var from = WorldPosition;
		var to = from + Velocity * dt;

		// Spacewalking characters aren't physics objects; check them directly.
		foreach ( var pc in CharacterBase.Spacewalkers )
		{
			if ( !pc.IsValid() || !pc.SegmentHits( from, to, Config.Width * 0.5f ) ) continue;
			OnHitCharacter( pc );
			return;
		}

		var trace = Scene.Trace.Ray( from, to ).Radius( MathF.Max( 10f, Config.Width * 0.5f ) );
		if ( Config.Shooter.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( Config.Shooter );
		var tr = trace.Run();

		if ( tr.Hit )
		{
			WorldPosition = tr.HitPosition;
			OnHit( tr );
			return;
		}

		WorldPosition = to;
		if ( Velocity.LengthSquared > 1f ) WorldRotation = Rotation.LookAt( Velocity );
	}

	/// <summary>Change <see cref="Velocity"/> each frame (homing etc).</summary>
	protected virtual void Steer( float dt ) { }

	protected virtual void OnHit( SceneTraceResult tr )
	{
		Effects.Impact( Scene, tr.HitPosition, Config.Color, Config.Width * 4f );

		if ( Config.Authoritative )
		{
			var ship = tr.GameObject?.GetComponentInParent<Ship>();
			if ( ship.IsValid() )
				ship.ApplyDamage( Config.Damage, tr.HitPosition, Config.Shooter );

			var body = tr.GameObject?.GetComponentInParent<Rigidbody>();
			if ( body.IsValid() && !ship.IsValid() )
				body.ApplyImpulseAt( tr.HitPosition, Velocity.Normal * Config.ImpactImpulse );
		}

		GameObject.Destroy();
	}

	protected virtual void OnHitCharacter( CharacterBase pc )
	{
		Effects.Impact( Scene, pc.WorldPosition, Config.Color, Config.Width * 4f );
		if ( Config.Authoritative ) pc.ApplyDamage( Config.Damage, Config.Shooter );
		GameObject.Destroy();
	}

	protected virtual void OnExpired()
	{
		GameObject.Destroy();
	}
}
