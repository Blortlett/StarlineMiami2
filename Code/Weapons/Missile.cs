using System;

namespace SpaceBox;

/// <summary>
/// Homing projectile with an accelerating motor and a splash-damage explosion.
/// Explodes on contact, within a proximity fuse of its target, or when its fuel runs out.
/// </summary>
public class Missile : Projectile
{
	public Ship Target;
	public Vector3 AimPoint;
	public float MaxSpeed, Acceleration, TurnRate, BlastRadius;

	bool _passedAimPoint;

	public static Missile Create( Scene scene, Settings s, Model model, Ship target, Vector3 aimPoint,
		float maxSpeed, float acceleration, float turnRate, float blastRadius )
	{
		var go = CreateObject( scene, s, "Missile" );
		var m = go.Components.Create<Missile>();
		m.Init( s );
		m.Target = target;
		m.AimPoint = aimPoint.WithZ( s.Position.z );
		m.MaxSpeed = maxSpeed;
		m.Acceleration = acceleration;
		m.TurnRate = turnRate;
		m.BlastRadius = blastRadius;

		if ( model is not null )
		{
			var body = new GameObject( go, true, "Body" );
			body.Flags |= GameObjectFlags.NoInterpolation;
			var r = body.Components.Create<ModelRenderer>();
			r.Model = model;
			r.RenderType = ModelRenderer.ShadowRenderType.Off;
			body.LocalScale = s.Length / MathF.Max( 1f, model.Bounds.Size.x );
		}
		else
		{
			Effects.CreateGlow( go, new Color( 0.8f, 0.8f, 0.85f ), new Vector3( s.Length, s.Width * 0.6f, s.Width * 0.6f ) );
		}

		// Exhaust flame behind the body.
		var flame = new GameObject( go, true, "Exhaust" );
		flame.Flags |= GameObjectFlags.NoInterpolation;
		flame.LocalPosition = new Vector3( -s.Length * 0.6f, 0, 0 );
		m.Visual = Effects.CreateGlow( flame, s.Color * s.Brightness, new Vector3( s.Length * 0.5f, s.Width, s.Width ) );
		m.Light = Effects.CreateLight( flame, s.Color, s.LightRadius );
		return m;
	}

	protected override void Steer( float dt )
	{
		Vector3 goal;
		if ( Target.IsValid() && !Target.IsDead )
		{
			// Lead the target a little.
			float t = WorldPosition.Distance( Target.WorldPosition ) / MathF.Max( 1310f, Velocity.Length );
			goal = Target.WorldPosition + Target.Velocity * t * 0.5f;

			if ( WorldPosition.WithZ( 0 ).Distance( Target.WorldPosition.WithZ( 0 ) ) < Target.Radius + 105f )
			{
				Explode( WorldPosition );
				return;
			}
		}
		else if ( !_passedAimPoint )
		{
			goal = AimPoint;
			if ( WorldPosition.WithZ( 0 ).Distance( AimPoint.WithZ( 0 ) ) < 395f ) _passedAimPoint = true;
		}
		else
		{
			goal = WorldPosition + Velocity; // dumb-fire straight on
		}

		var to = (goal - WorldPosition).WithZ( 0 );
		float speed = MathF.Min( Velocity.Length + Acceleration * dt, MaxSpeed );
		var dir = Velocity.Length > 1f ? Velocity.Normal : WorldRotation.Forward;

		if ( to.LengthSquared > 1f )
		{
			float curYaw = MathF.Atan2( dir.y, dir.x ).RadianToDegree();
			float wantYaw = MathF.Atan2( to.y, to.x ).RadianToDegree();
			float delta = MathX.DeltaDegrees( curYaw, wantYaw ).Clamp( -TurnRate * dt, TurnRate * dt );
			dir = Rotation.FromYaw( curYaw + delta ).Forward;
		}

		Velocity = dir * speed;
	}

	protected override void OnHit( SceneTraceResult tr ) => Explode( tr.HitPosition );
	protected override void OnHitCharacter( CharacterBase pc ) => Explode( pc.WorldPosition );
	protected override void OnExpired() => Explode( WorldPosition );

	void Explode( Vector3 at )
	{
		if ( !GameObject.IsValid() ) return;

		Effects.Explosion( Scene, at, BlastRadius );

		if ( Config.Authoritative )
		{
			foreach ( var ship in Scene.GetAllComponents<Ship>() )
			{
				if ( ship.IsDead ) continue;
				float d = ship.WorldPosition.WithZ( 0 ).Distance( at.WithZ( 0 ) ) - ship.Radius * 0.5f;
				if ( d > BlastRadius ) continue;

				// Full damage in the inner half, falling off to 30% at the edge. Can hit the shooter too.
				float falloff = MathX.Remap( d, BlastRadius * 0.5f, BlastRadius, 1f, 0.3f ).Clamp( 0.3f, 1f );
				ship.ApplyDamage( Config.Damage * falloff, at, Config.Shooter );
			}

			foreach ( var pc in CharacterBase.Spacewalkers.ToList() )
			{
				float d = pc.WorldPosition.WithZ( 0 ).Distance( at.WithZ( 0 ) );
				if ( d < BlastRadius ) pc.ApplyDamage( Config.Damage * MathX.Remap( d, 0, BlastRadius, 1f, 0.3f ), Config.Shooter );
			}

			foreach ( var body in Scene.GetAllComponents<Rigidbody>() )
			{
				if ( body.GetComponent<Ship>() is not null ) continue;
				var offset = (body.WorldPosition - at).WithZ( 0 );
				float d = offset.Length;
				if ( d > BlastRadius * 2f || d < 1f ) continue;
				body.ApplyImpulse( offset.Normal * Config.ImpactImpulse * (1f - d / (BlastRadius * 2f)) );
			}
		}

		GameObject.Destroy();
	}
}
