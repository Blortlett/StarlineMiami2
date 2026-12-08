using System;

namespace SpaceBox;

/// <summary>
/// The melee hit, shared by the player and NPC characters (called from <see cref="CharacterBase"/> once a swing's
/// <see cref="ItemDefinition.HitDelay"/> is up). Everyone in front of the swinger within the weapon's reach and
/// <see cref="ItemDefinition.SwingArc"/> is hit, worked out flat on the play plane like <see cref="HandWeapon"/>:
///  - <b>Inside a ship</b>: in ship-local 2D, characters aboard the same ship; an interior wall between
///    (<see cref="ShipInterior.ClipSegment"/>) protects them.
///  - <b>Outside</b> (spacewalk): other spacewalkers; anything a scene trace hits in between protects them.
/// Damage goes through <see cref="CharacterBase.ApplyDamage"/> with the swinger as attacker, so the usual damage rules apply.
/// </summary>
public static class Melee
{
	/// <summary>Swing <paramref name="weapon"/> from <paramref name="attacker"/> toward <paramref name="aim"/> (world space)
	/// and damage everyone it reaches. Returns where each victim was hit (world space), for the impact effects.</summary>
	public static List<(CharacterBase Victim, Vector3 At)> Swing( CharacterBase attacker, ItemDefinition weapon, Vector3 aim )
	{
		var hits = new List<(CharacterBase, Vector3)>();
		var dirWorld = (aim - attacker.WorldPosition).WithZ( 0 );
		if ( dirWorld.LengthSquared < 1f ) dirWorld = attacker.WorldRotation.Forward.WithZ( 0 );
		float cosHalf = MathF.Cos( (weapon.SwingArc * 0.5f).DegreeToRadian() );

		if ( !attacker.IsEva && attacker.Interior.IsValid() )
		{
			var ship = attacker.Ship;
			var interior = attacker.Interior;
			var d3 = ship.WorldRotation.Inverse * dirWorld;
			var dir = new Vector2( d3.x, d3.y ).Normal;
			var from = new Vector2( attacker.LocalPosition.x, attacker.LocalPosition.y );
			foreach ( var c in CharacterBase.All )
			{
				if ( c == attacker || !c.IsValid() || !c.CanBeShot || c.IsEva || c.Ship != ship ) continue;
				var p = new Vector2( c.LocalPosition.x, c.LocalPosition.y );
				if ( !InArc( p - from, dir, weapon.Range + c.Radius, attacker.Radius + c.Radius, cosHalf ) ) continue;
				if ( interior.ClipSegment( from, p ).Hit ) continue;
				hits.Add( (c, c.WorldPosition + Vector3.Up * HandWeapon.ShotHeight) );
			}
		}
		else
		{
			var dir = new Vector2( dirWorld.x, dirWorld.y ).Normal;
			var from = new Vector2( attacker.WorldPosition.x, attacker.WorldPosition.y );
			foreach ( var c in CharacterBase.Spacewalkers )
			{
				if ( c == attacker ) continue;
				var p = new Vector2( c.WorldPosition.x, c.WorldPosition.y );
				if ( !InArc( p - from, dir, weapon.Range + c.Radius, attacker.Radius + c.Radius, cosHalf ) ) continue;
				var tr = attacker.Scene.Trace.Ray( attacker.WorldPosition, c.WorldPosition.WithZ( attacker.WorldPosition.z ) )
					.IgnoreGameObjectHierarchy( attacker.GameObject ).IgnoreGameObjectHierarchy( c.GameObject ).Run();
				if ( tr.Hit ) continue;
				hits.Add( (c, c.WorldPosition) );
			}
		}

		foreach ( var (victim, _) in hits ) victim.ApplyDamage( attacker.HandWeaponDamage( weapon ), attacker.GameObject, weapon.ResourcePath );
		return hits;
	}

	/// <summary>Is offset <paramref name="d"/> within <paramref name="reach"/> and inside the arc around <paramref name="dir"/>?
	/// Anyone closer than <paramref name="touching"/> (bodies overlapping) counts whatever the angle.</summary>
	static bool InArc( Vector2 d, Vector2 dir, float reach, float touching, float cosHalf )
	{
		float len = d.Length;
		if ( len > reach ) return false;
		if ( len <= touching * 0.6f ) return true;
		return Vector2.Dot( d / len, dir ) >= cosHalf;
	}
}
