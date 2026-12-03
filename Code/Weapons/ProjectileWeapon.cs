using System;

namespace SpaceBox;

/// <summary>
/// A gun that fires straight-flying glowing bolts. The owner decides to fire; the bolt is spawned on
/// every client via RPC so everyone sees it, but only the owner's copy deals damage.
/// </summary>
public abstract class ProjectileWeapon : Weapon
{
	[Property, Group( "Projectile" )] public float Speed { get; set; } = 11810f;
	[Property, Group( "Projectile" )] public float Range { get; set; } = 7875f;
	public override float MaxReach => Range;
	/// <summary>Random yaw spread per shot, degrees.</summary>
	[Property, Group( "Projectile" )] public float Spread { get; set; } = 0.5f;
	[Property, Group( "Projectile" )] public Color Color { get; set; } = new Color( 0.3f, 0.9f, 1f );
	[Property, Group( "Projectile" )] public float Brightness { get; set; } = 2f;
	[Property, Group( "Projectile" )] public float Length { get; set; } = 210f;
	[Property, Group( "Projectile" )] public float Width { get; set; } = 26f;
	[Property, Group( "Projectile" )] public float LightRadius { get; set; } = 0f;
	/// <summary>Push given to physics objects (asteroids) on hit.</summary>
	[Property, Group( "Projectile" )] public float ImpactImpulse { get; set; } = 13125f;

	protected override void Fire( in ShipInput input )
	{
		var dir = ApplySpread( AimDirection( input.AimPoint ), Spread );
		var shipVel = Ship.IsValid() ? Ship.Velocity : Vector3.Zero;
		Hardpoint?.BroadcastShot( WorldPosition, dir * Speed + shipVel, Damage * DamageScale, null, default );
	}

	public override void SpawnShot( Vector3 position, Vector3 velocity, float damage, Ship target, Vector3 aimPoint, bool authoritative )
	{
		Projectile.Create( Scene, new Projectile.Settings
		{
			Position = position,
			Velocity = velocity,
			Damage = damage,
			Lifetime = Range / MathF.Max( 1f, Speed ),
			Shooter = Ship?.GameObject,
			Authoritative = authoritative,
			Color = Color,
			Brightness = Brightness,
			Length = Length,
			Width = Width,
			LightRadius = LightRadius,
			ImpactImpulse = ImpactImpulse,
		} );
	}
}

/// <summary>Accurate, mid-rate energy bolts. The all-round gun.</summary>
[Title( "Pulse Laser" ), Category( "SpaceBox/Weapons" ), Icon( "flash_on" )]
public class PulseLaser : ProjectileWeapon
{
	public override string DisplayName => "Pulse Laser";

	public PulseLaser()
	{
		FireInterval = 0.2f;
		Damage = 7f;
		GimbalAngle = 6f;
		Speed = 13125f;
		Range = 8400f;
		Spread = 0.4f;
		Color = new Color( 0.3f, 0.9f, 1f );
		Brightness = 2.2f;
		Length = 236f;
		Width = 26f;
		LightRadius = 315f;
		ImpactImpulse = 21000f;
	}
}

/// <summary>Spins up to a hosepipe of weak, inaccurate tracers.</summary>
[Title( "Gatling Cannon" ), Category( "SpaceBox/Weapons" ), Icon( "blur_on" )]
public class GatlingCannon : ProjectileWeapon
{
	public override string DisplayName => "Gatling Cannon";

	/// <summary>Seconds between shots when the barrels first start turning.</summary>
	[Property, Group( "Spin Up" )] public float SpinUpInterval { get; set; } = 0.22f;
	[Property, Group( "Spin Up" )] public float SpinUpTime { get; set; } = 0.6f;

	/// <summary>0..1 barrel spin.</summary>
	public float Spin { get; private set; }

	public GatlingCannon()
	{
		FireInterval = 0.07f;
		Damage = 2.5f;
		GimbalAngle = 8f;
		Speed = 11025f;
		Range = 6825f;
		Spread = 2.2f;
		Color = new Color( 1f, 0.7f, 0.3f );
		Brightness = 1.8f;
		Length = 118f;
		Width = 16f;
		LightRadius = 0f;
		ImpactImpulse = 7875f;
	}

	protected override void OnTrigger( bool held, float dt )
	{
		float rate = dt / MathF.Max( 0.01f, SpinUpTime );
		Spin = (Spin + (held ? rate : -rate * 0.7f)).Clamp( 0f, 1f );
	}

	protected override float CurrentInterval => MathX.Lerp( SpinUpInterval, FireInterval, Spin );
}
