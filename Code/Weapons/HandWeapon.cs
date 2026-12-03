using System;

namespace SpaceBox;

/// <summary>What <see cref="CharacterBase.FireHandWeapon"/> did.</summary>
public enum ShotResult
{
	/// <summary>A round was used and a shot went out.</summary>
	Fired,
	/// <summary>Still waiting for the gun's <see cref="ItemDefinition.FireInterval"/>.</summary>
	Cooldown,
	/// <summary>No rounds left: clicked empty.</summary>
	Empty,
	/// <summary>Not holding a hand weapon.</summary>
	NoWeapon,
}

/// <summary>
/// The hand-weapon shot, shared by the player and NPC characters (called from
/// <see cref="CharacterBase.FireHandWeapon"/>, which handles the fire rate and ammo). Hitscan, flattened to the play plane:
///  - <b>Inside a ship</b>: the shot is worked out in ship-local 2D. It stops at the first interior wall
///    (<see cref="ShipInterior.ClipSegment"/>; walls aren't colliders), then hits the nearest character aboard the same ship.
///  - <b>Outside</b> (spacewalk): a scene trace, so asteroids and hulls block it, then the nearest spacewalker.
/// Bolts only ever hurt characters, never ships or asteroids. Damage goes through
/// <see cref="CharacterBase.ApplyDamage"/> with the shooter as attacker, which is what lets it land inside a ship.
/// </summary>
public static class HandWeapon
{
	/// <summary>Height above the floor the shot (and its tracer) travels at, inside a ship.</summary>
	public const float ShotHeight = 46f;

	/// <summary>Extra reach added to a target's radius for a hit.</summary>
	public const float HitSlack = 8f;

	/// <summary>The result of one shot: where it went, who it hit (if anyone), and whether a wall/rock stopped it.</summary>
	public readonly record struct Shot( Vector3 From, Vector3 To, CharacterBase Victim, bool Blocked );

	/// <summary>Fire one shot from <paramref name="shooter"/> toward <paramref name="aim"/> (world space), with the
	/// gun's spread, range and damage. Draws the tracer and applies the damage. No ammo or rate checks here.</summary>
	public static Shot Fire( CharacterBase shooter, ItemDefinition gun, Vector3 aim )
	{
		var dirWorld = (aim - shooter.WorldPosition).WithZ( 0 );
		if ( dirWorld.LengthSquared < 1f ) dirWorld = shooter.WorldRotation.Forward.WithZ( 0 );
		float spread = gun.Spread > 0f ? Game.Random.Float( -gun.Spread, gun.Spread ) : 0f;

		var shot = !shooter.IsEva && shooter.Interior.IsValid()
			? Inside( shooter, gun, dirWorld, spread )
			: Outside( shooter, gun, dirWorld, spread );

		if ( shot.Victim.IsValid() )
		{
			shot.Victim.ApplyDamage( shooter.HandWeaponDamage( gun ), shooter.GameObject );
			Effects.Impact( shooter.Scene, shot.To, new Color( 1f, 0.3f, 0.25f ), 14f );
		}
		else if ( shot.Blocked ) Effects.Impact( shooter.Scene, shot.To, gun.TracerColor, 10f );

		return shot;
	}

	static Shot Inside( CharacterBase shooter, ItemDefinition gun, Vector3 dirWorld, float spread )
	{
		var ship = shooter.Ship;
		var interior = shooter.Interior;

		// Aim direction into the ship's frame (direction only, like PlayerCharacter.Aim: no position mismatch).
		var d3 = ship.WorldRotation.Inverse * dirWorld;
		var dir = Rotate( new Vector2( d3.x, d3.y ).Normal, spread );
		var from = new Vector2( shooter.LocalPosition.x, shooter.LocalPosition.y ) + dir * (shooter.Radius + 2f);
		var clip = interior.ClipSegment( from, from + dir * gun.Range );

		CharacterBase victim = null; float bestT = float.MaxValue; var end = clip.End;
		foreach ( var c in CharacterBase.All )
		{
			if ( c == shooter || !c.IsValid() || !c.CanBeShot || c.IsEva || c.Ship != ship ) continue;
			var p = new Vector2( c.LocalPosition.x, c.LocalPosition.y );
			if ( !SegmentReach( p, from, clip.End, c.Radius + HitSlack, out float t ) || t >= bestT ) continue;
			bestT = t; victim = c;
		}
		if ( victim is not null ) end = from + (clip.End - from) * bestT;

		// Tracer in world space, parented to the ship so it rides along with it.
		float z = interior.FloorHeight + ShotHeight;
		var a = ship.WorldTransform.PointToWorld( new Vector3( from.x, from.y, z ) );
		var b = ship.WorldTransform.PointToWorld( new Vector3( end.x, end.y, z ) );
		Effects.Tracer( shooter.Scene, a, b, gun.TracerColor, parent: ship.GameObject );
		return new Shot( a, b, victim, victim is null && clip.Hit );
	}

	static Shot Outside( CharacterBase shooter, ItemDefinition gun, Vector3 dirWorld, float spread )
	{
		var d = Rotate( new Vector2( dirWorld.x, dirWorld.y ).Normal, spread );
		var dir = new Vector3( d.x, d.y, 0 );
		var from = shooter.WorldPosition + dir * (shooter.Radius + 4f);
		var to = from + dir * gun.Range;

		// Asteroids and hulls stop it (they're colliders). Characters aren't, so they're tested below.
		var tr = shooter.Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( shooter.GameObject ).Run();
		var end = tr.Hit ? tr.HitPosition.WithZ( from.z ) : to;

		CharacterBase victim = null; float bestT = float.MaxValue;
		var a2 = new Vector2( from.x, from.y ); var b2 = new Vector2( end.x, end.y );
		foreach ( var c in CharacterBase.Spacewalkers )
		{
			if ( c == shooter || !c.CanBeShot ) continue;
			if ( !SegmentReach( new Vector2( c.WorldPosition.x, c.WorldPosition.y ), a2, b2, c.Radius + HitSlack, out float t ) || t >= bestT ) continue;
			bestT = t; victim = c;
		}
		if ( victim is not null ) end = from + (end - from) * bestT;

		Effects.Tracer( shooter.Scene, from, end, gun.TracerColor );
		return new Shot( from, end, victim, victim is null && tr.Hit );
	}

	/// <summary>Is <paramref name="p"/> within <paramref name="reach"/> of segment a→b? <paramref name="t"/> = how far along (0..1).</summary>
	static bool SegmentReach( Vector2 p, Vector2 a, Vector2 b, float reach, out float t )
	{
		var ab = b - a;
		float len2 = ab.LengthSquared;
		t = len2 > 0.001f ? Math.Clamp( Vector2.Dot( p - a, ab ) / len2, 0f, 1f ) : 0f;
		return (a + ab * t - p).Length <= reach;
	}

	static Vector2 Rotate( Vector2 v, float degrees )
	{
		if ( degrees == 0f ) return v;
		float r = degrees.DegreeToRadian(), c = MathF.Cos( r ), s = MathF.Sin( r );
		return new Vector2( v.x * c - v.y * s, v.x * s + v.y * c );
	}
}
