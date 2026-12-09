using System;

namespace SpaceBox;

/// <summary>
/// The captain's brain: a small state machine on <see cref="NpcCharacter"/> (when <see cref="IsCaptain"/> is set).
/// No pathfinding - it works in ship-local 2D like all interior walking (<see cref="CharacterBase.WalkLocal"/>), and uses
/// <see cref="ShipInterior.ClipSegment"/> for line of sight.
///
/// | State       | What it does |
/// |-------------|--------------|
/// | AtHelm      | Hidden and seated at the helm stand point; the AI flies. A player coming aboard brings it out. |
/// | Fighting    | Visible. Faces the nearest player aboard; with line of sight it strafes and fires bursts from a weaker pistol
///                 (<see cref="CaptainDamage"/>, a slower rate, <see cref="AimError"/>); without, it slides along the walls toward them.
///                 With nobody aboard for <see cref="ReturnDelay"/> seconds it heads back. |
/// | Returning   | Walks back to the helm stand point (snapping there if it gets stuck), heals, and sits down: AtHelm. |
/// | Dead        | The body falls, then goes (see NpcCharacter). Its ship turns derelict (<see cref="Boardable"/>). |
/// </summary>
public partial class NpcCharacter
{
	public enum CaptainState { AtHelm, Fighting, Returning, Dead }

	/// <summary>This NPC is a ship's captain and runs the brain below. Off = a passive body (test dummy).</summary>
	[Property, Group( "Captain" )] public bool IsCaptain { get; set; }

	/// <summary>Damage per hit from the captain's pistol (the player's Pistol does 15).</summary>
	[Property, Group( "Captain" )] public float CaptainDamage { get; set; } = 8f;

	/// <summary>Seconds between the captain's shots inside a burst (the gun's own limit still applies).</summary>
	[Property, Group( "Captain" )] public float ShotInterval { get; set; } = 0.5f;

	/// <summary>Shots per burst.</summary>
	[Property, Group( "Captain" )] public RangedFloat BurstShots { get; set; } = new( 2f, 4f );

	/// <summary>Pause between bursts, in seconds.</summary>
	[Property, Group( "Captain" )] public RangedFloat BurstPause { get; set; } = new( 1.0f, 2.0f );

	/// <summary>How far (units, sideways at the target) a shot can be off.</summary>
	[Property, Group( "Captain" )] public float AimError { get; set; } = 40f;

	/// <summary>Seconds between spotting you and the first shot.</summary>
	[Property, Group( "Captain" )] public float ReactionTime { get; set; } = 0.8f;

	/// <summary>Seconds with nobody aboard before the captain walks back to the helm.</summary>
	[Property, Group( "Captain" )] public float ReturnDelay { get; set; } = 4f;

	/// <summary>Walking speed while fighting/returning, as a fraction of <see cref="CharacterBase.MaxSpeed"/>.</summary>
	[Property, Group( "Captain" ), Range( 0.1f, 1f )] public float CaptainPace { get; set; } = 0.65f;

	public CaptainState State { get; private set; } = CaptainState.AtHelm;

	/// <summary>Who the captain is fighting (a player aboard), if anyone.</summary>
	public PlayerCharacter Target { get; private set; }

	public override float HandWeaponDamage( ItemDefinition gun ) => IsCaptain ? CaptainDamage : IsHostile || IsCrew || IsPolice || IsPirate || IsWarGang ? gun.Damage * GangDamageScale : gun.Damage;

	TimeSince _sinceTarget;
	TimeUntil _nextBurst;
	TimeSince _sinceCaptainShot;
	int _burstLeft;
	float _strafeSign = 1f;
	TimeUntil _strafeFlip;
	float _slideSign = 1f;
	Vector2 _lastPos;
	TimeSince _sinceMoved;
	TimeSince _sinceReturning;

	/// <summary>Ship-local XY of the helm stand point (or the interior spawn point, or where we are).</summary>
	Vector2 HelmPoint
	{
		get
		{
			var helm = Ship.GetComponentInChildren<Helm>( true );
			var marker = helm?.StandPoint ?? Interior.SpawnPoint;
			if ( !marker.IsValid() ) return new Vector2( LocalPosition.x, LocalPosition.y );
			var p = Interior.ToShipLocal( marker ).Position;
			return new Vector2( p.x, p.y );
		}
	}

	/// <summary>Hidden and seated at the helm.</summary>
	void SeatAtHelm()
	{
		State = CaptainState.AtHelm;
		Target = null;
		if ( Interior.IsValid() && Ship.IsValid() )
		{
			var p = HelmPoint;
			LocalPosition = new Vector3( p.x, p.y, Interior.FloorHeight );
		}
		LocalVelocity = Vector2.Zero;
		BodyShown = false;
	}

	/// <summary>Leave the helm and fight <paramref name="target"/>: appear at the stand point.</summary>
	void StartFighting( PlayerCharacter target )
	{
		bool fromHelm = State == CaptainState.AtHelm;
		State = CaptainState.Fighting;
		Target = target;
		_sinceTarget = 0f;
		if ( fromHelm )
		{
			var p = HelmPoint;
			LocalPosition = new Vector3( p.x, p.y, Interior.FloorHeight );
		}
		BodyShown = true;
		_burstLeft = 0;
		_nextBurst = ReactionTime;
		_lastPos = new Vector2( LocalPosition.x, LocalPosition.y );
		_sinceMoved = 0f;
	}

	/// <summary>The player was knocked out (or otherwise gone): heal and walk back to the helm now.</summary>
	public void StandDown()
	{
		if ( IsDead ) return;
		Health = MaxHealth;
		Target = null;
		if ( State != CaptainState.AtHelm ) BeginReturn();
	}

	void BeginReturn()
	{
		State = CaptainState.Returning;
		Target = null;
		_sinceReturning = 0f;
		_lastPos = new Vector2( LocalPosition.x, LocalPosition.y );
		_sinceMoved = 0f;
	}

	/// <summary>The nearest player standing inside our ship (alive, on foot).</summary>
	PlayerCharacter FindTarget()
	{
		// Every frame: a plain loop (no LINQ garbage).
		var me = LocalPosition.WithZ( 0 );
		PlayerCharacter best = null;
		float bestD = float.MaxValue;
		var all = CharacterBase.All;
		for ( int i = 0; i < all.Count; i++ )
		{
			if ( all[i] is not PlayerCharacter c || !c.IsValid() || c.Ship != Ship || c.IsEva || !c.IsOnFoot || c.Health <= 0f ) continue;
			float d = c.LocalPosition.WithZ( 0 ).Distance( me );
			if ( d < bestD ) { bestD = d; best = c; }
		}
		return best;
	}

	void CaptainUpdate( float dt )
	{
		var target = FindTarget();

		switch ( State )
		{
			case CaptainState.AtHelm:
				if ( target is not null ) StartFighting( target );
				break;

			case CaptainState.Returning:
				if ( target is not null ) { StartFighting( target ); break; }
				Return( dt );
				break;

			case CaptainState.Fighting:
				if ( target is not null ) { Target = target; _sinceTarget = 0f; Fight( target, dt ); }
				else
				{
					WalkLocal( Vector2.Zero, dt );
					if ( _sinceTarget > ReturnDelay ) BeginReturn();
				}
				break;
		}
	}

	void Fight( PlayerCharacter target, float dt )
	{
		var me = new Vector2( LocalPosition.x, LocalPosition.y );
		var them = new Vector2( target.LocalPosition.x, target.LocalPosition.y );
		var to = them - me;
		float dist = to.Length;
		var dir = dist > 0.1f ? to / dist : Vector2.Zero;
		var side = new Vector2( -dir.y, dir.x );

		// Face them.
		if ( dist > 0.1f ) LocalRotation = Rotation.FromYaw( MathF.Atan2( dir.y, dir.x ).RadianToDegree() );

		bool los = !Interior.ClipShot( me, them ).Hit;
		Vector2 wish;
		if ( los )
		{
			// In the open: strafe a little, keeping a middling distance.
			if ( _strafeFlip <= 0f ) { _strafeSign = Random.Shared.Float() < 0.5f ? -1f : 1f; _strafeFlip = Random.Shared.Float( 0.8f, 1.8f ); }
			wish = side * _strafeSign * 0.6f;
			if ( dist < 180f ) wish -= dir * 0.7f;
			else if ( dist > 550f ) wish += dir * 0.6f;
		}
		else
		{
			// No line of sight: head their way, sliding sideways along whatever wall is in between.
			wish = dir * 0.6f + side * _slideSign * 0.8f;
		}

		Walk( wish, dt );
		if ( !los && _sinceMoved > 0.6f ) { _slideSign = -_slideSign; _sinceMoved = 0f; }

		// Bursts with aim error, only with a clear shot in range.
		var gun = HeldWeapon;
		if ( gun is null || !los || dist > gun.Range ) return;
		if ( _burstLeft <= 0 )
		{
			if ( _nextBurst > 0f ) return;
			_burstLeft = (int)MathF.Round( Random.Shared.Float( BurstShots.Min, BurstShots.Max ) );
		}
		if ( _sinceCaptainShot < ShotInterval ) return;

		var aimWorld = target.WorldPosition;
		var sideWorld = Ship.WorldRotation * new Vector3( side.x, side.y, 0 );
		aimWorld += sideWorld * Random.Shared.Float( -AimError, AimError );
		if ( FireHandWeapon( aimWorld ) == ShotResult.Fired )
		{
			_sinceCaptainShot = 0f;
			if ( --_burstLeft <= 0 ) _nextBurst = Random.Shared.Float( BurstPause.Min, BurstPause.Max );
		}
	}

	void Return( float dt )
	{
		var me = new Vector2( LocalPosition.x, LocalPosition.y );
		var to = HelmPoint - me;
		// Back at the helm, or stuck on a wall for a while (nobody's watching: snap there).
		if ( to.Length < 20f || (_sinceMoved > 1.5f) || _sinceReturning > 15f )
		{
			Health = MaxHealth;
			SeatAtHelm();
			return;
		}
		if ( to.Length > 0.1f ) LocalRotation = Rotation.FromYaw( MathF.Atan2( to.y, to.x ).RadianToDegree() );
		Walk( to.Normal, dt );
	}

	/// <summary>Walk at the captain's pace; tracks whether we're actually getting anywhere.</summary>
	void Walk( Vector2 wish, float dt )
	{
		if ( wish.Length > 1f ) wish = wish.Normal;
		WalkLocal( wish * CaptainPace, dt );
		var now = new Vector2( LocalPosition.x, LocalPosition.y );
		if ( (now - _lastPos).Length > 12f ) { _lastPos = now; _sinceMoved = 0f; }
	}
}
