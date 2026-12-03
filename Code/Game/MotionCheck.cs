using System;

namespace SpaceBox;

/// <summary>
/// The host's speed and teleport check (Phase 4 of docs/plan-multiplayer.md). Each player simulates their own character
/// and the ship they fly, so a modified client could move them anywhere. Every <see cref="Window"/> seconds the host
/// compares a client-owned object's position with the last good one; a move further than its top speed allows (plus
/// slack for lag) is pulled back to the last good spot. Moving between frames of reference (boarding, airlocks, a new
/// spacewalk) isn't a speed, so it starts a fresh baseline instead.
/// One per watched object, held by the object itself and only used on the host.
/// </summary>
public sealed class MotionCheck
{
	public const float Window = 0.5f;
	/// <summary>Allowance on top of the real top speed, for lag bunching up updates.</summary>
	const float SpeedSlack = 1.5f;

	GameObject _frame;   // the parent the position is measured in (null = world)
	bool _eva;
	Vector3 _good;
	RealTimeSince _since;
	bool _started;
	bool _suspect;
	RealTimeSince _suspectFor;

	/// <summary>How long a violation must last before it's acted on. A position update can reach the host a moment
	/// before the parent change that goes with it (boarding), which looks like a jump in the old frame until it lands.</summary>
	const float Grace = 0.25f;

	/// <summary>The parent the last good position is in (send it with a pull-back, so the owner can ignore a stale one).</summary>
	public GameObject Frame => _frame;

	/// <summary>Forget the baseline (the host moved it itself, e.g. a ship respawn).</summary>
	public void Reset() => _started = false;

	/// <summary>Host, every frame: check <paramref name="go"/>, measured in its parent's space. <paramref name="topSpeed"/>
	/// is its fastest legit speed right now (units/s), <paramref name="extra"/> a flat allowance. Returns the last good
	/// local position when it moved too far (the caller pulls it back), else null.</summary>
	public Vector3? Check( GameObject go, bool eva, Func<Vector3, Vector3, float> topSpeed, float extra = 60f )
	{
		var frame = go.Parent;
		var now = go.LocalPosition;
		if ( !_started || frame != _frame || eva != _eva )
		{
			_started = true; _frame = frame; _eva = eva; _good = now; _since = 0f; _suspect = false;
			return null;
		}
		if ( _since < Window ) return null;

		float dt = _since;
		float allowed = topSpeed( _good, now ) * SpeedSlack * dt + extra;
		if ( Net.Distance2D( now, _good ) > allowed )
		{
			if ( !_suspect ) { _suspect = true; _suspectFor = 0f; return null; }
			if ( _suspectFor < Grace ) return null;
			_suspect = false; _since = 0f;
			return _good;
		}
		_suspect = false;
		_good = now; _since = 0f;
		return null;
	}

	static readonly Dictionary<Guid, RealTimeSince> _lastWarning = new();

	/// <summary>Log a pull-back, at most once a second per player.</summary>
	public static void Warn( GameObject go, string what )
	{
		var owner = go.Network.Owner;
		var id = owner?.Id ?? Guid.Empty;
		if ( _lastWarning.TryGetValue( id, out var since ) && since < 1f ) return;
		_lastWarning[id] = 0f;
		Log.Warning( $"Pulled back {owner?.DisplayName}'s {what}: moved faster than it can" );
	}
}
