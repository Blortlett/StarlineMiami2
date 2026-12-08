using System;

namespace SpaceBox;

/// <summary>
/// Trauma-based camera shake for the local player. Every jolt (a hit, an explosion, a dry click) adds "trauma",
/// 0..1, which drains at a steady rate. The shake is trauma squared, so small knocks barely move the screen and big
/// ones really jolt it; it moves along smooth noise rather than random jitter. A hit can also push the view away from
/// where it came from (<see cref="Kick"/>), which springs back. <see cref="ShipCamera"/> reads <see cref="Offset"/> and
/// <see cref="Roll"/> each frame and sets the strength of a full shake.
/// </summary>
public static class CameraShake
{
	/// <summary>Player setting: how strong all shake is, 0 = off, 1 = normal, up to 1.5. Saved between sessions.</summary>
	[ConVar( "shake_scale", ConVarFlags.Saved | ConVarFlags.GameSetting, Help = "Screen shake strength: 0 off, 1 normal, up to 1.5" )]
	public static float Scale { get; set; } = 1f;

	/// <summary>Current trauma, 0..1.</summary>
	public static float Trauma { get; private set; }

	static Vector2 _kick;   // screen-plane push, as a fraction of the camera height
	static float _time;

	/// <summary>Add a jolt. <paramref name="amount"/> is trauma, 0..1: ~0.1 a nudge, ~0.4 a pistol hit, 1 a full shake.</summary>
	public static void AddTrauma( float amount )
	{
		if ( amount <= 0f ) return;
		Trauma = Math.Clamp( Trauma + amount, 0f, 1f );
	}

	/// <summary>Push the view along <paramref name="worldDirection"/> (flattened). <paramref name="amount"/> is in the
	/// same units as trauma; the camera turns it into a distance.</summary>
	public static void Kick( Vector3 worldDirection, float amount )
	{
		var d = new Vector2( worldDirection.x, worldDirection.y );
		if ( amount <= 0f || d.LengthSquared < 0.0001f ) return;
		_kick += d.Normal * amount;
		if ( _kick.Length > 1.5f ) _kick = _kick.Normal * 1.5f;
	}

	/// <summary>Clear everything (death, debug camera).</summary>
	public static void Reset()
	{
		Trauma = 0f;
		_kick = Vector2.Zero;
	}

	/// <summary>Advance by <paramref name="dt"/>: trauma drains at <paramref name="decay"/> per second, the kick eases
	/// back with a <paramref name="kickReturn"/> second half-life-ish time constant.</summary>
	public static void Update( float dt, float decay, float kickReturn )
	{
		_time += dt;
		Trauma = MathF.Max( 0f, Trauma - decay * dt );
		_kick *= MathF.Exp( -dt / MathF.Max( 0.01f, kickReturn ) );
	}

	/// <summary>Shake strength right now, 0..1 (trauma squared, times the player's setting).</summary>
	public static float Shake => Trauma * Trauma * Math.Clamp( Scale, 0f, 1.5f );

	/// <summary>World-flat offset for this frame, in world units: the shake (up to <paramref name="maxOffset"/>) plus the
	/// kick (<paramref name="kickDistance"/> per unit of kick). <paramref name="speed"/>: how fast the noise moves.</summary>
	public static Vector3 Offset( float maxOffset, float kickDistance, float speed )
	{
		float s = Shake;
		float t = _time * speed;
		var shake = new Vector3( Noise( t, 0f ), Noise( t, 31.7f ), 0f ) * (maxOffset * s);
		var kick = new Vector3( _kick.x, _kick.y, 0f ) * (kickDistance * Math.Clamp( Scale, 0f, 1.5f ));
		return shake + kick;
	}

	/// <summary>Roll (yaw, for a top-down camera) for this frame, in degrees, up to <paramref name="maxRoll"/>.</summary>
	public static float Roll( float maxRoll, float speed ) => Noise( _time * speed, 77.3f ) * maxRoll * Shake;

	/// <summary>Smooth noise in -1..1: a few sines at unrelated frequencies, offset by <paramref name="seed"/>.</summary>
	static float Noise( float t, float seed )
	{
		float v = MathF.Sin( t * 1.00f + seed )
			+ MathF.Sin( t * 2.31f + seed * 1.7f ) * 0.6f
			+ MathF.Sin( t * 4.17f + seed * 2.3f ) * 0.35f;
		return v / 1.95f;
	}
}
