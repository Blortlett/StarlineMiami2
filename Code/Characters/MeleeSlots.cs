using System;

namespace SpaceBox;

/// <summary>
/// Melee positioning by reservation (after Tim Cain's slot system). Every character, as a melee target, owns a ring of
/// <see cref="SlotCount"/> spots around itself in its ship's local 2D. A melee attacker asks the target for a spot
/// (<see cref="Hold"/>) instead of running at the target's middle, so a crowd of bats spreads round you instead of
/// piling into one point. At most <see cref="MaxAttackers"/> attackers hold spots at once; the rest are turned away and
/// wait further back (<see cref="WaitRing"/>) for an opening.
///
/// A reservation is <b>Pending</b> until its attacker reaches the spot, then <b>Engaged</b>:
///  - Pending runs out after a while (<see cref="PendingTime"/> plus travel time) → the spot is freed.
///  - Engaged but off its spot for <see cref="DriftTime"/> (the target ran) → back to Pending with a fresh clock.
///  - A spot that ends up in or behind a wall (the target backed into a corner) is freed; its attacker asks again.
///  - The target becoming unreachable clears everything: dead, gone, off the ship, spacewalking, seated (not on foot),
///    or teleported. Plain walking does not: the spots move with the target.
/// A wide attacker (<see cref="CharacterBase.MeleeSlotWidth"/> &gt; 1) takes that many neighbouring spots, moving out
/// anyone already in them (the "adjoining reservation").
///
/// Host-only like the NPC brains, and lazy: nothing ticks; each target re-checks itself at most once a frame, when an
/// attacker asks.
/// </summary>
public sealed class MeleeSlots
{
	public const int SlotCount = 8;
	/// <summary>Attackers holding spots (pending or engaged) at once.</summary>
	public const int MaxAttackers = 4;
	/// <summary>Seconds a pending reservation lasts, on top of the time to walk there.</summary>
	const float PendingTime = 2f;
	/// <summary>Within this of its spot an attacker is engaged.</summary>
	const float ConfirmDistance = 24f;
	/// <summary>An engaged attacker this far off its spot for <see cref="DriftTime"/> goes back to pending.</summary>
	const float DriftDistance = 60f;
	const float DriftTime = 1.5f;
	/// <summary>A target that jumps this far between checks has teleported.</summary>
	const float TeleportDistance = 250f;
	/// <summary>How far past the slot ring the turned-away attackers wait.</summary>
	public const float WaitGap = 150f;

	[ConVar( "melee_slots_debug" )] public static bool Debug { get; set; }

	public enum SlotState { None, Pending, Engaged }

	sealed class Reservation
	{
		public int First;      // first spot of the run
		public int Width;      // spots taken, clockwise from First
		public bool Engaged;
		public TimeUntil Expires;
		public TimeSince OffSpot;
	}

	public CharacterBase Target { get; }
	readonly CharacterBase[] _holder = new CharacterBase[SlotCount];
	readonly Dictionary<CharacterBase, Reservation> _held = new();

	Ship _ship;
	Vector2 _lastPos;
	float _lastCheckTime = -1f;
	RealTimeSince _sinceCheck;

	public MeleeSlots( CharacterBase target ) => Target = target;

	// ───────────────────────────── Attacker API ─────────────────────────────

	/// <summary>Keep (or get) <paramref name="attacker"/>'s spot. Returns its point in ship-local 2D, or null when
	/// turned away (all full, or nothing reachable): wait at <see cref="WaitRing"/> and ask again.</summary>
	public Vector2? Hold( CharacterBase attacker )
	{
		Check();
		if ( !Reachable() ) return null;
		if ( !_held.TryGetValue( attacker, out var r ) ) r = Request( attacker );
		if ( r is null ) return null;

		var spot = SpotPoint( r, attacker );
		float off = (Pos( attacker ) - spot).Length;
		if ( !r.Engaged )
		{
			if ( off <= ConfirmDistance ) { r.Engaged = true; r.OffSpot = 0f; }
		}
		else if ( off <= DriftDistance ) r.OffSpot = 0f;
		else if ( r.OffSpot > DriftTime ) { r.Engaged = false; r.Expires = ExpiryFor( attacker, spot ); }
		return spot;
	}

	public void Release( CharacterBase attacker )
	{
		if ( !_held.Remove( attacker, out var r ) ) return;
		for ( int k = 0; k < r.Width; k++ )
		{
			int i = (r.First + k) % SlotCount;
			if ( _holder[i] == attacker ) _holder[i] = null;
		}
	}

	public SlotState StateOf( CharacterBase attacker ) =>
		_held.TryGetValue( attacker, out var r ) ? (r.Engaged ? SlotState.Engaged : SlotState.Pending) : SlotState.None;

	/// <summary>How far from the target an attacker with no spot waits.</summary>
	public float WaitRing( CharacterBase attacker ) => Ring( attacker ) + WaitGap;

	/// <summary>Distance from the target's centre to the spots for <paramref name="attacker"/>: just inside swing reach.</summary>
	public float Ring( CharacterBase attacker ) =>
		Target.Radius + attacker.Radius + (attacker.HeldWeapon?.Range ?? 60f) * 0.6f;

	// ───────────────────────────── Releasing everyone an attacker holds ─────────────────────────────

	static readonly List<MeleeSlots> Live = new();

	/// <summary>Drop every reservation <paramref name="attacker"/> has, on any target (it died, calmed down, left).</summary>
	public static void ReleaseAll( CharacterBase attacker )
	{
		for ( int i = Live.Count - 1; i >= 0; i-- )
		{
			if ( !Live[i].Target.IsValid() ) { Live[i].Clear(); Live.RemoveAt( i ); continue; }
			Live[i].Release( attacker );
		}
	}

	internal void Register() { if ( !Live.Contains( this ) ) Live.Add( this ); }

	internal void Clear()
	{
		Array.Clear( _holder );
		_held.Clear();
	}

	// ───────────────────────────── Internals ─────────────────────────────

	static Vector2 Pos( CharacterBase c ) => new( c.LocalPosition.x, c.LocalPosition.y );

	static Vector2 Dir( float slot )
	{
		float a = slot * (MathF.PI * 2f / SlotCount);
		return new Vector2( MathF.Cos( a ), MathF.Sin( a ) );
	}

	/// <summary>The middle of a reservation's run of spots, for this attacker's ring.</summary>
	Vector2 SpotPoint( Reservation r, CharacterBase attacker ) =>
		Pos( Target ) + Dir( r.First + (r.Width - 1) * 0.5f ) * Ring( attacker );

	bool Reachable()
	{
		var t = Target;
		if ( !t.IsValid() || !t.CanBeShot || t.Health <= 0f || t.IsEva || !t.Ship.IsValid() || !t.Interior.IsValid() ) return false;
		if ( t is PlayerCharacter p && !p.IsOnFoot ) return false;
		return true;
	}

	/// <summary>Once a frame: clear everything if the target became unreachable or teleported, then drop dead
	/// attackers, run-out pending ones and spots that are now in walls.</summary>
	void Check()
	{
		if ( _lastCheckTime == Time.Now ) return;   // once a frame
		_lastCheckTime = Time.Now;
		Register();

		var pos = Pos( Target );
		bool jumped = _ship is not null && _sinceCheck < 0.5f && (pos - _lastPos).Length > TeleportDistance;
		bool moved = Target.Ship != _ship;
		_lastPos = pos;
		_ship = Target.Ship;
		_sinceCheck = 0f;
		if ( !Reachable() || jumped || moved ) { Clear(); return; }

		foreach ( var (a, r) in _held.ToList() )
		{
			bool gone = !a.IsValid() || a.Health <= 0f || a.Ship != Target.Ship || a.IsEva
				|| (a is NpcCharacter n && n.IsDead);
			if ( gone || (!r.Engaged && r.Expires <= 0f) || Blocked( r, a ) ) Release( a );
		}

		if ( Debug ) Draw();
	}

	TimeUntil ExpiryFor( CharacterBase attacker, Vector2 spot ) =>
		PendingTime + (Pos( attacker ) - spot).Length / MathF.Max( 50f, attacker.MaxSpeed );

	bool Blocked( Reservation r, CharacterBase attacker )
	{
		for ( int k = 0; k < r.Width; k++ )
			if ( SpotBlocked( (r.First + k) % SlotCount, attacker ) ) return true;
		return false;
	}

	/// <summary>Is spot <paramref name="i"/>, at this attacker's ring, inside a wall or behind one from the target?</summary>
	bool SpotBlocked( int i, CharacterBase attacker )
	{
		var interior = Target.Interior;
		var c = Pos( Target );
		var p = c + Dir( i ) * Ring( attacker );
		if ( (interior.ResolveCircle( p, attacker.Radius ) - p).Length > 2f ) return true;
		return interior.ClipSegment( c, p ).Hit;
	}

	/// <summary>A new reservation: the free run of spots facing the attacker most closely. A wide attacker may take
	/// spots that are held, moving their holders out.</summary>
	Reservation Request( CharacterBase attacker )
	{
		if ( _held.Count >= MaxAttackers ) return null;
		int width = Math.Clamp( attacker.MeleeSlotWidth, 1, SlotCount );

		var bearing = Pos( attacker ) - Pos( Target );
		float bearingSlot = bearing.LengthSquared < 1f ? 0f
			: MathF.Atan2( bearing.y, bearing.x ) / (MathF.PI * 2f / SlotCount);

		int best = -1; float bestScore = float.MaxValue;
		for ( int first = 0; first < SlotCount; first++ )
		{
			bool ok = true;
			int evicted = 0;
			for ( int k = 0; k < width && ok; k++ )
			{
				int i = (first + k) % SlotCount;
				if ( SpotBlocked( i, attacker ) ) ok = false;
				else if ( _holder[i] is not null )
				{
					if ( width == 1 ) ok = false;   // only the adjoining reservation moves people out
					else evicted++;
				}
			}
			if ( !ok ) continue;

			float mid = first + (width - 1) * 0.5f;
			float diff = MathF.Abs( ((mid - bearingSlot) % SlotCount + SlotCount * 1.5f) % SlotCount - SlotCount * 0.5f );
			float score = diff + evicted * SlotCount;   // prefer runs nobody's in
			if ( score < bestScore ) { bestScore = score; best = first; }
		}
		if ( best < 0 ) return null;

		// Adjoining: whoever's in the way gives up its spot and asks again next frame.
		for ( int k = 0; k < width; k++ )
			if ( _holder[(best + k) % SlotCount] is CharacterBase other ) Release( other );

		var r = new Reservation { First = best, Width = width };
		r.Expires = ExpiryFor( attacker, SpotPoint( r, attacker ) );
		for ( int k = 0; k < width; k++ ) _holder[(best + k) % SlotCount] = attacker;
		_held[attacker] = r;
		return r;
	}

	/// <summary>melee_slots_debug: free spots green, pending yellow, engaged red, walled-off grey; wait ring white.</summary>
	void Draw()
	{
		var ship = Target.Ship;
		var overlay = Target.Scene?.DebugOverlay;
		if ( overlay is null || !ship.IsValid() ) return;
		float z = Target.Interior.FloorHeight + 4f;
		Vector3 World( Vector2 p ) => ship.WorldTransform.PointToWorld( new Vector3( p.x, p.y, z ) );

		var c = Pos( Target );
		var sample = _held.Keys.FirstOrDefault( a => a.IsValid() ) ?? Target;
		float ring = Ring( sample );
		for ( int i = 0; i < SlotCount; i++ )
		{
			var a = _holder[i];
			Color col = a is not null
				? (_held.TryGetValue( a, out var r ) && r.Engaged ? Color.Red : Color.Yellow)
				: SpotBlocked( i, sample ) ? Color.Gray : Color.Green;
			overlay.Sphere( new Sphere( World( c + Dir( i ) * ring ), 8f ), col );
		}
		var pts = Enumerable.Range( 0, 33 ).Select( k => World( c + Dir( k * SlotCount / 32f ) * (ring + WaitGap) ) );
		overlay.Line( pts, Color.White.WithAlpha( 0.4f ) );
	}
}
