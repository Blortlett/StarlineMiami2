using System;

namespace SpaceBox;

/// <summary>
/// Closing in with a melee weapon, shared by every bat-swinging brain (alley gang, homeless). Instead of running at the
/// target's middle, it reserves one of the target's <see cref="MeleeSlots"/> and stands there swinging. Turned away
/// (the target already has <see cref="MeleeSlots.MaxAttackers"/> on it), it hangs back on the waiting ring, drifting
/// round it and facing the target, until a spot opens. It swings at anyone in reach either way.
/// </summary>
public partial class NpcCharacter
{
	CharacterBase _meleeTarget;
	float _waitOrbit = Random.Shared.Float() < 0.5f ? -1f : 1f;

	/// <summary>With line of sight to <paramref name="t"/>: to our spot (or the waiting ring), face them, swing in reach.</summary>
	void MeleeApproach( CharacterBase t, float dt )
	{
		if ( _meleeTarget != t ) { MeleeDisengage(); _meleeTarget = t; }

		var me = Me2;
		var to = new Vector2( t.LocalPosition.x, t.LocalPosition.y ) - me;
		float dist = to.Length;
		var dir = dist > 0.1f ? to / dist : Vector2.Zero;
		float reach = (Weapon?.Range ?? 60f) + Radius + t.Radius - 6f;
		Face( dir, dt, 14f );

		var slots = t.MeleeSlots;
		Vector2 wish;
		bool waiting = false;
		if ( slots.Hold( this ) is Vector2 spot )
		{
			// Our spot: walk onto it, easing in over the last stretch.
			var toSpot = spot - me;
			float d = toSpot.Length;
			wish = d < 6f ? Vector2.Zero : toSpot / d * MathF.Min( 1f, d / 40f );
		}
		else
		{
			// Turned away: keep to the waiting ring (backing off slower than closing in), drifting round it.
			waiting = true;
			float err = dist - slots.WaitRing( this );
			var tangent = new Vector2( -dir.y, dir.x );
			wish = dir * Math.Clamp( err / 60f, -0.6f, 1f ) + tangent * (_waitOrbit * 0.25f + WaitSpread( t, me, tangent ));
		}

		if ( wish.LengthSquared > 0.0001f ) WalkLocal( wish.Length > 1f ? wish.Normal : wish, dt );
		else Stand( dt );
		if ( (me - _lastPos).Length > 12f ) { _lastPos = me; _sinceMoved = 0f; }
		if ( waiting && _sinceMoved > 1.2f ) { _waitOrbit = -_waitOrbit; _sinceMoved = 0f; }   // drifted into a wall: turn round

		if ( dist <= reach && Weapon is not null ) FireHandWeapon( t.WorldPosition );
	}

	/// <summary>Waiting on the ring: a sideways push away from others waiting on the same target, so they fan out
	/// round it instead of bunching on one point. Along <paramref name="tangent"/> only (it doesn't fight the ring).</summary>
	float WaitSpread( CharacterBase t, Vector2 me, Vector2 tangent )
	{
		const float Space = 80f;
		float push = 0f;
		foreach ( var c in CharacterBase.All )
		{
			if ( c == this || c is not NpcCharacter n || n._meleeTarget != t || t.MeleeSlots.StateOf( n ) != MeleeSlots.SlotState.None ) continue;
			var d = me - n.Me2;
			float len = d.Length;
			if ( len >= Space ) continue;
			// Right on top of each other: split by id so they go opposite ways.
			float along = len > 0.5f ? Vector2.Dot( d / len, tangent ) : (GameObject.Id.CompareTo( n.GameObject.Id ) < 0 ? -1f : 1f);
			push += MathF.Sign( along ) * (1f - len / Space);
		}
		return Math.Clamp( push, -1f, 1f ) * 0.8f;
	}

	/// <summary>Done with melee (calmed down, gone home): give back our spot.</summary>
	void MeleeDisengage()
	{
		if ( _meleeTarget.IsValid() ) _meleeTarget.MeleeSlots.Release( this );
		_meleeTarget = null;
	}
}
