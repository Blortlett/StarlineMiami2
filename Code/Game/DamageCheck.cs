using System;

namespace SpaceBox;

/// <summary>
/// The host's checks on damage a client reports (Phase 4 of docs/plan-multiplayer.md). Shooters work out their own hits,
/// but all damage lands through the host (<see cref="CharacterBase.ApplyDamage"/>, <see cref="Ship.ApplyDamage"/>),
/// which calls <see cref="Allow"/> first. A client's damage is refused if:
/// <list type="bullet">
/// <item>it's credited to a ship or character the client doesn't own, or one that's dead;</item>
/// <item>the target is further away than the attacker's longest-reaching weapon (plus slack for lag and motion);</item>
/// <item>it beats what the attacker's weapons can deal: a per-target budget that refills at their top damage per second
/// and holds a couple of volleys (so a missile's blast can hit several targets, and a burst after a pause is fine).</item>
/// </list>
/// The host's own damage and NPCs' are trusted. Offline nothing is checked.
/// </summary>
public static class DamageCheck
{
	/// <summary>Allowance on top of the real numbers, for lag and frame timing.</summary>
	const float Slack = 1.5f;
	const float RangeSlack = 1000f;

	record struct Budget( float Tokens, RealTimeSince Since );
	static readonly Dictionary<(Guid caller, Guid victim), Budget> _budgets = new();
	static readonly Dictionary<Guid, RealTimeSince> _lastWarning = new();

	/// <summary>Host, inside a damage RPC: may the calling connection deal <paramref name="amount"/> to
	/// <paramref name="victim"/>, credited to <paramref name="attacker"/>?</summary>
	public static bool Allow( GameObject attacker, GameObject victim, float amount )
	{
		if ( !Networking.IsActive || Rpc.Caller is not Connection caller || caller.IsHost ) return true;
		if ( !attacker.IsValid() || attacker.Network.OwnerId != caller.Id ) return Refuse( caller, "credited to something it doesn't own" );
		if ( !Stats( attacker, out float reach, out float dps, out float volley ) ) return Refuse( caller, "the attacker can't deal damage" );

		float speed = attacker.GetComponent<Ship>()?.Speed ?? 0f;
		if ( Net.Distance2D( attacker.WorldPosition, victim.WorldPosition ) > reach * 1.3f + speed + RangeSlack )
			return Refuse( caller, "target out of range" );

		var key = (caller.Id, victim.Id);
		float cap = volley * 2f * Slack;
		var b = _budgets.TryGetValue( key, out var had ) ? had : new Budget( cap, 0f );
		float tokens = MathF.Min( cap, b.Tokens + (float)b.Since * dps * Slack );
		if ( amount > tokens ) { _budgets[key] = new Budget( tokens, 0f ); return Refuse( caller, $"too much damage ({amount:0.#} > {tokens:0.#} allowed)" ); }
		_budgets[key] = new Budget( tokens - amount, 0f );
		return true;
	}

	/// <summary>What <paramref name="attacker"/> can do at most: its longest reach, damage per second and one volley's damage.
	/// False if it can't deal damage at all (dead, or unarmed).</summary>
	static bool Stats( GameObject attacker, out float reach, out float dps, out float volley )
	{
		reach = dps = volley = 0f;
		if ( attacker.GetComponent<CharacterBase>() is CharacterBase ch )
		{
			if ( ch.Health <= 0f || ch.ShownWeapon is not ItemDefinition gun || gun.Damage <= 0f ) return false;
			float hit = ch.HandWeaponDamage( gun ) * Math.Max( 1, gun.Pellets );   // a shotgun blast is several hits at once
			reach = gun.Range;
			dps = hit / MathF.Max( 0.05f, gun.FireInterval );
			volley = hit;
			return true;
		}
		if ( attacker.GetComponent<Ship>() is Ship ship )
		{
			if ( ship.IsDead ) return false;
			foreach ( var w in ship.Weapons )
			{
				if ( !w.IsValid() ) continue;
				reach = MathF.Max( reach, w.MaxReach );
				dps += w.MaxDps;
				volley += w.MaxHit;
			}
			return dps > 0f;
		}
		return false;
	}

	static bool Refuse( Connection caller, string why )
	{
		// One line a second per player at most: a cheating client would otherwise flood the host's log.
		if ( !_lastWarning.TryGetValue( caller.Id, out var since ) || since > 1f )
		{
			Log.Warning( $"Refused damage from {caller.DisplayName}: {why}" );
			_lastWarning[caller.Id] = 0f;
		}
		return false;
	}
}
