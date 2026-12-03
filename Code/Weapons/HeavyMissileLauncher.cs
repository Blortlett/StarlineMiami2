using System;

namespace SpaceBox;

/// <summary>
/// Slow-reloading homing missile with splash damage. Locks onto the ship nearest the aim point
/// (within <see cref="LockRadius"/>); with no lock it flies to the aim point and carries on straight.
/// </summary>
[Title( "Heavy Missile Launcher" ), Category( "SpaceBox/Weapons" ), Icon( "rocket" )]
public class HeavyMissileLauncher : Weapon
{
	public override string DisplayName => "Heavy Missile";

	[Property, Group( "Missile" )] public Model MissileModel { get; set; }
	[Property, Group( "Missile" )] public float LaunchSpeed { get; set; } = 1310f;
	[Property, Group( "Missile" )] public float MaxSpeed { get; set; } = 6825f;
	[Property, Group( "Missile" )] public float Acceleration { get; set; } = 7875f;
	[Property, Group( "Missile" )] public float TurnRate { get; set; } = 150f;
	[Property, Group( "Missile" )] public float Lifetime { get; set; } = 4f;
	[Property, Group( "Missile" )] public float BlastRadius { get; set; } = 680f;
	public override float MaxReach => MaxSpeed * Lifetime + BlastRadius;
	[Property, Group( "Missile" )] public float BlastImpulse { get; set; } = 1050000f;
	/// <summary>How close to the aim point a ship must be to get locked.</summary>
	[Property, Group( "Missile" )] public float LockRadius { get; set; } = 2360f;

	public HeavyMissileLauncher()
	{
		FireInterval = 1.8f;
		Damage = 55f;
		GimbalAngle = 0f;
	}

	/// <summary>Who a missile fired right now would chase (null = none).</summary>
	public Ship FindLockTarget( Vector3? aimPoint )
	{
		if ( aimPoint is not Vector3 aim ) return null;

		Ship best = null;
		float bestDist = LockRadius;
		foreach ( var ship in Scene.GetAllComponents<Ship>() )
		{
			if ( ship == Ship || ship.IsDead ) continue;
			float d = ship.WorldPosition.WithZ( 0 ).Distance( aim.WithZ( 0 ) );
			if ( d < bestDist ) { bestDist = d; best = ship; }
		}
		return best;
	}

	protected override void Fire( in ShipInput input )
	{
		var dir = Ship.IsValid() ? Ship.Forward : WorldRotation.Forward;
		var shipVel = Ship.IsValid() ? Ship.Velocity : Vector3.Zero;
		var aim = input.AimPoint ?? WorldPosition + dir * 7875f;
		Hardpoint?.BroadcastShot( WorldPosition, dir * LaunchSpeed + shipVel, Damage * DamageScale, FindLockTarget( input.AimPoint ), aim );
	}

	public override void SpawnShot( Vector3 position, Vector3 velocity, float damage, Ship target, Vector3 aimPoint, bool authoritative )
	{
		Missile.Create( Scene, new Projectile.Settings
		{
			Position = position,
			Velocity = velocity,
			Damage = damage,
			Lifetime = Lifetime,
			Shooter = Ship?.GameObject,
			Authoritative = authoritative,
			Color = new Color( 1f, 0.55f, 0.2f ),
			Brightness = 2.5f,
			Length = 131f,
			Width = 37f,
			LightRadius = 680f,
			ImpactImpulse = BlastImpulse,
		}, MissileModel, target, aimPoint, MaxSpeed, Acceleration, TurnRate, BlastRadius );
	}
}
