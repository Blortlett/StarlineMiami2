using System;

namespace SpaceBox;

/// <summary>Which trigger fires a weapon. Primary = left click, Secondary = right click.</summary>
public enum FireGroup
{
	Primary,
	Secondary,
}

/// <summary>
/// Base for anything a ship can shoot. A weapon is a component on a hardpoint - a child object of the
/// ship placed where the muzzle is. Mount two of the same weapon on two hardpoints for a "dual" gun;
/// the ship staggers them so they fire alternately.
///
/// Weapons only think on the ship owner's machine. To make a new weapon, subclass this (or
/// <see cref="ProjectileWeapon"/>) and implement <see cref="Fire"/>.
/// </summary>
public abstract class Weapon : Component
{
	[Property] public FireGroup Group { get; set; } = FireGroup.Primary;

	/// <summary>Seconds between shots (per weapon).</summary>
	[Property, Group( "Firing" )] public float FireInterval { get; set; } = 0.25f;

	/// <summary>Damage per hit, before armor/shields and the pilot's damage scale.</summary>
	[Property, Group( "Firing" )] public float Damage { get; set; } = 5f;

	/// <summary>How far (degrees) the gun can swivel off the nose to converge on the aim point.</summary>
	[Property, Group( "Firing" )] public float GimbalAngle { get; set; } = 6f;

	/// <summary>Consumed per shot from the pilot's inventory (players only; NPCs fire free). Null = no ammo needed.</summary>
	public ItemDefinition AmmoItem { get; set; }

	/// <summary>Shown on the HUD.</summary>
	public abstract string DisplayName { get; }

	public Ship Ship => _ship.IsValid() ? _ship : (_ship = GetComponentInParent<Ship>());
	Ship _ship;

	/// <summary>The hardpoint this weapon is mounted on (network traffic goes through it: <see cref="Hardpoint.BroadcastShot"/>).</summary>
	public Hardpoint Hardpoint => GetComponent<Hardpoint>( true );

	/// <summary>Make this machine's copy of a shot (bolt, missile). <paramref name="authoritative"/>: ours, so it deals damage.</summary>
	public virtual void SpawnShot( Vector3 position, Vector3 velocity, float damage, Ship target, Vector3 aimPoint, bool authoritative ) { }

	/// <summary>Delay applied on trigger press so paired guns alternate. Set by <see cref="Ship"/>.</summary>
	public float PhaseOffset { get; set; }

	/// <summary>0 = just fired, 1 = ready. For the HUD.</summary>
	public float Readiness => _interval <= 0f ? 1f : (1f - MathF.Max( 0f, NextFire ) / _interval).Clamp( 0f, 1f );

	protected TimeUntil NextFire;

	/// <summary>The aim point from the latest tick (for continuous weapons).</summary>
	protected Vector3? LastAimPoint { get; private set; }
	float _interval = 1f;
	bool _wasHeld;

	/// <summary>Called by the ship every physics tick (owner only).</summary>
	public void UpdateTrigger( bool held, in ShipInput input, float dt )
	{
		if ( held && !_wasHeld && NextFire < PhaseOffset )
			NextFire = PhaseOffset;
		_wasHeld = held;

		LastAimPoint = input.AimPoint;
		OnTrigger( held, dt );

		if ( held && NextFire <= 0f )
		{
			if ( !ConsumeAmmo() ) { NextFire = 0.5f; return; }
			Fire( input );
			_interval = CurrentInterval;
			NextFire = _interval;
		}
	}

	/// <summary>Take one round from the pilot's inventory if this weapon uses ammo.</summary>
	bool ConsumeAmmo()
	{
		if ( AmmoItem is null ) return true;
		if ( Ship?.Pilot is AIPilot ) return true;   // NPCs fire free
		var inv = Ship?.OwnerInventory;
		if ( inv is null ) return true;
		if ( inv.ConsumePredicted( AmmoItem, 1 ) ) return true;   // the host takes the real round from the broadcast
		if ( !IsProxy ) Toast.Warn( $"Out of {AmmoItem.DisplayName}" );
		return false;
	}

	/// <summary>Seconds until the next shot. Override for spin-up etc.</summary>
	protected virtual float CurrentInterval => FireInterval;

	/// <summary>Every tick, held or not - for spin-up/charge style weapons.</summary>
	protected virtual void OnTrigger( bool held, float dt ) { }

	protected abstract void Fire( in ShipInput input );

	/// <summary>Pilot-specific damage multiplier (AI pilots, i.e. police in pursuit, hit softer: <see cref="AIPilot.EngageDamageScale"/>).</summary>
	protected float DamageScale => Ship?.Pilot?.DamageScale ?? 1f;

	// Upper bounds for the host's damage check (DamageCheck), at full damage and full rate.
	/// <summary>Furthest this weapon can deal damage.</summary>
	public virtual float MaxReach => 0f;
	/// <summary>Most damage per second.</summary>
	public virtual float MaxDps => MaxHit / MathF.Max( 0.03f, FireInterval );
	/// <summary>Most damage one shot does.</summary>
	public virtual float MaxHit => Damage;

	/// <summary>Nose direction, swivelled toward the aim point by up to <see cref="GimbalAngle"/>.</summary>
	protected Vector3 AimDirection( Vector3? aimPoint )
	{
		var fwd = Ship.IsValid() ? Ship.Forward : WorldRotation.Forward.WithZ( 0 ).Normal;
		if ( aimPoint is not Vector3 aim ) return fwd;

		var to = (aim - WorldPosition).WithZ( 0 );
		if ( to.LengthSquared < 1f ) return fwd;

		float fwdYaw = MathF.Atan2( fwd.y, fwd.x ).RadianToDegree();
		float toYaw = MathF.Atan2( to.y, to.x ).RadianToDegree();
		float delta = MathX.DeltaDegrees( fwdYaw, toYaw ).Clamp( -GimbalAngle, GimbalAngle );
		return Rotation.FromYaw( fwdYaw + delta ).Forward;
	}

	protected static Vector3 ApplySpread( Vector3 dir, float degrees )
	{
		if ( degrees <= 0f ) return dir;
		float yaw = MathF.Atan2( dir.y, dir.x ).RadianToDegree() + Game.Random.Float( -degrees, degrees );
		return Rotation.FromYaw( yaw ).Forward;
	}
}
