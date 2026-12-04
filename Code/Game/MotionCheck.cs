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

	/// <summary>Host switch for test scripts that teleport things on purpose (on by default).</summary>
	public static bool Enabled { get; set; } = true;

	public enum Verdict { Ok, TooFast, BadFrameChange }

	/// <summary>The last good position (in <see cref="Frame"/>'s space): where a pull-back sends it.</summary>
	public Vector3 Good => _good;

	bool _framePending;
	RealTimeSince _framePendingFor;

	/// <summary>Forget the baseline (the host moved it itself, e.g. a ship respawn).</summary>
	public void Reset() => _started = false;

	/// <summary>
	/// Host, every frame: check <paramref name="go"/>, measured in its parent's space. <paramref name="topSpeed"/> is its
	/// fastest legit speed between two local points (units/s), <paramref name="extra"/> a flat allowance.
	/// A change of parent (or of <paramref name="eva"/>) is a fresh baseline, unless <paramref name="frameChange"/> is given:
	/// then, once it has settled (<see cref="Grace"/>), it's asked whether the move from (old frame, last good position) to
	/// (new frame, position) was legit. <see cref="Verdict.TooFast"/> and <see cref="Verdict.BadFrameChange"/> mean send it
	/// back to <see cref="Good"/> in <see cref="Frame"/>.
	/// </summary>
	public Verdict Check( GameObject go, bool eva, Func<Vector3, Vector3, float> topSpeed, float extra = 60f,
		Func<GameObject, Vector3, GameObject, Vector3, bool> frameChange = null )
	{
		var frame = go.Parent;
		var now = go.LocalPosition;
		if ( !_started || !Enabled )
		{
			Baseline( frame, eva, now );
			return Verdict.Ok;
		}
		if ( frame != _frame || eva != _eva )
		{
			if ( frameChange is null ) { Baseline( frame, eva, now ); return Verdict.Ok; }
			if ( !_framePending ) { _framePending = true; _framePendingFor = 0f; return Verdict.Ok; }
			if ( _framePendingFor < Grace ) return Verdict.Ok;
			if ( frameChange( _frame, _good, frame, now ) ) { Baseline( frame, eva, now ); return Verdict.Ok; }
			// Keep the old baseline (it's sent back there), and give the send-back a second to arrive before judging again.
			_framePendingFor = -1f;
			return Verdict.BadFrameChange;
		}
		_framePending = false;
		if ( _since < Window ) return Verdict.Ok;

		float dt = _since;
		float allowed = topSpeed( _good, now ) * SpeedSlack * dt + extra;
		if ( Net.Distance2D( now, _good ) > allowed )
		{
			if ( !_suspect ) { _suspect = true; _suspectFor = 0f; return Verdict.Ok; }
			if ( _suspectFor < Grace ) return Verdict.Ok;
			_suspect = false; _since = 0f;
			return Verdict.TooFast;
		}
		_suspect = false;
		_good = now; _since = 0f;
		return Verdict.Ok;
	}

	void Baseline( GameObject frame, bool eva, Vector3 at )
	{
		_started = true; _frame = frame; _eva = eva; _good = at; _since = 0f; _suspect = false; _framePending = false;
	}

	/// <summary>World position of <paramref name="local"/> in <paramref name="frame"/> (the scene = world).</summary>
	public static Vector3 ToWorld( GameObject frame, Vector3 local ) =>
		frame is null || frame is Scene ? local : frame.WorldTransform.PointToWorld( local );

	static readonly Dictionary<Guid, RealTimeSince> _lastWarning = new();

	/// <summary>Log a correction ("Pulled back X's what: why"), at most once a second per player.</summary>
	public static void Warn( GameObject go, string what, string why = "moved faster than it can" )
	{
		var owner = go.Network.Owner;
		var id = owner?.Id ?? Guid.Empty;
		if ( _lastWarning.TryGetValue( id, out var since ) && since < 1f ) return;
		_lastWarning[id] = 0f;
		Log.Warning( $"Pulled back {owner?.DisplayName}'s {what}: {why}" );
	}
}
