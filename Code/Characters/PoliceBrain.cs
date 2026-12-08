using System;

namespace SpaceBox;

/// <summary>
/// Station police on foot (<see cref="CivilianSpawner.PoliceHalls"/>): officers walking a beat along a hall's road, armed
/// with a pistol. Block officers each walk their own stretch (hall end → alley, alley → alley, alley → hall end); a pair
/// walks the whole hall together, the second a step behind and beside the first. So most of the time there's one officer
/// or none near you, and now and then three.
///
/// | State  | What it does |
/// |--------|--------------|
/// | Patrol | Walks its beat up and down the road, pausing at the ends; the pair's follower keeps beside its partner. Asleep
///            with no player near (like civilians). Looks for a <see cref="Wanted"/> player in sight within
///            <see cref="PoliceSight"/>: → Chase, and calls its partner in. |
/// | Chase  | The captain's <c>Fight</c> (strafing bursts with the pistol; without line of sight it heads their way). Gives up
///            when they're no longer wanted (and haven't just shot at it), dead, gone, or unseen for
///            <see cref="PoliceGiveUp"/> → retraces its steps to the beat and patrols again. |
/// Hurt by a player, it goes for them whether they're wanted or not. Damage is scaled by <see cref="GangDamageScale"/>;
/// never runs dry or flees; drops its pistol and some rounds.
///
/// Police only know where you are while you're out on the streets (the road and the alleys): inside a house
/// (<see cref="StationHouse.IsIndoors"/>) they can't spot you, and one chasing you loses you after
/// <see cref="PoliceLoseIndoors"/> unless you've just hurt it. Out on the street a chasing officer keeps track of you
/// even without line of sight, and runs down the road your way. Every officer who can actually see a wanted player
/// restarts their wanted timer (<see cref="Wanted.Spotted"/>).
/// Reinforcements (<see cref="PoliceReinforce"/>, sent by <see cref="CivilianSpawner"/> at 2 stars and up) start out
/// chasing their player and walk the whole hall when they lose them.
/// </summary>
public partial class NpcCharacter
{
	public bool IsPolice { get; private set; }

	/// <summary>Chasing someone (for tests and the HUD).</summary>
	public bool IsPoliceChasing => IsPolice && _policeTarget is not null;

	/// <summary>Who it's after (null on patrol).</summary>
	public PlayerCharacter PoliceTarget => _policeTarget;

	/// <summary>Spots wanted players within this, in line of sight (units; ~33 m).</summary>
	[Property, Group( "Police" )] public float PoliceSight { get; set; } = 1300f;

	/// <summary>Seconds without seeing its target before it goes back on patrol.</summary>
	[Property, Group( "Police" )] public float PoliceGiveUp { get; set; } = 10f;

	/// <summary>Seconds after its target goes into a house before it loses them.</summary>
	[Property, Group( "Police" )] public float PoliceLoseIndoors { get; set; } = 2f;

	/// <summary>Sent in after a wanted player (<see cref="CivilianSpawner"/>), not one of the hall's own officers.</summary>
	public bool IsReinforcement { get; private set; }

	/// <summary>A reinforcement: already after <paramref name="target"/> when it arrives.</summary>
	public void PoliceReinforce( PlayerCharacter target )
	{
		IsReinforcement = true;
		_awake = true;
		if ( target.IsValid() ) PoliceChase( target, false );
	}

	static bool Hidden( PlayerCharacter p ) => StationHouse.IsIndoors( p );
	static void SpottedBy( PlayerCharacter p ) => p.Player?.GetComponent<Wanted>()?.Spotted();
	TimeUntil _nextSpotted;

	float _beatLo, _beatHi;          // its stretch of road: angles relative to Street.Mid (radians)
	NpcCharacter _partner;           // the pair: the other one
	bool _follows;                   // the pair's second: keeps beside _partner instead of leading
	PlayerCharacter _policeTarget;
	TimeSince _sinceProvoked = 999f; // since its target last hurt it
	TimeUntil _nextPoliceLook;
	bool _policeReturning;

	/// <summary>Turn this (freshly spawned) NPC into an officer walking <paramref name="street"/> between angles
	/// <paramref name="lo"/> and <paramref name="hi"/>; with <paramref name="partner"/>, it follows that officer.</summary>
	public void MakePolice( CivStreet street, float lo, float hi, NpcCharacter partner = null )
	{
		IsPolice = true;
		Street = street;
		_beatLo = MathF.Min( lo, hi );
		_beatHi = MathF.Max( lo, hi );
		Weapon = Items.RustyPistol;
		Rounds = 10;                     // what it drops
		MaxHealth = 80f;
		Health = MaxHealth;
		Tint = Color.White;
		Wear( Outfits.Police, Random.Shared.Next() );
		GameObject.Name = "Police Officer";

		ShotInterval = 0.45f;
		BurstShots = new RangedFloat( 2f, 3f );
		BurstPause = new RangedFloat( 0.9f, 1.6f );
		AimError = 40f;
		ReactionTime = 0.5f;
		CaptainPace = 0.65f;

		_civPace = Random.Shared.Float( 0.36f, 0.42f );
		_civDir = Random.Shared.Next( 2 ) == 0 ? -1 : 1;
		_lane = street.Center + Random.Shared.Float( -150f, 150f );
		_civWait = Random.Shared.Float( 0f, 3f );
		_nextAwakeCheck = Random.Shared.Float( 0f, 1f );

		if ( partner.IsValid() && partner.IsPolice && !partner.IsDead )
		{
			_partner = partner;
			_follows = true;
			partner._partner = this;
			partner._follows = false;
		}
	}

	static bool IsWanted( PlayerCharacter p ) => p.Player?.GetComponent<Wanted>()?.IsWanted == true;

	void PoliceUpdate( float dt )
	{
		if ( _policeTarget is not null ) { PoliceChaseUpdate( dt ); return; }

		if ( _nextAwakeCheck <= 0f )
		{
			_nextAwakeCheck = 1f;
			_awake = _policeReturning || CivilianSpawner.PlayerNear( Ship, WorldPosition );
		}
		if ( !_awake ) { Stand( dt ); return; }

		// Anyone wanted in sight?
		if ( _nextPoliceLook <= 0f )
		{
			_nextPoliceLook = 0.25f;
			var me = Me2;
			var seen = Players.Where( p => IsWanted( p ) && !Hidden( p ) ).Select( p => (p, at: new Vector2( p.LocalPosition.x, p.LocalPosition.y )) )
				.Where( x => (x.at - me).Length <= PoliceSight && !Interior.ClipSegment( me, x.at ).Hit )
				.OrderBy( x => (x.at - me).LengthSquared ).Select( x => x.p ).FirstOrDefault();
			if ( seen is not null ) { SpottedBy( seen ); PoliceChase( seen, true ); return; }
		}

		if ( _policeReturning )
		{
			if ( _civRoute is not null && _civRouteAt < _civRoute.Count ) { FollowCivRoute( dt, _civPace, false ); return; }
			_policeReturning = false;
		}

		if ( _follows && _partner.IsValid() && !_partner.IsDead && _partner.IsPolice ) { FollowPartner( dt ); return; }
		_follows = false;

		if ( _civWait > 0f ) { Stand( dt ); return; }
		if ( !BeatStep( dt ) )
		{
			// End of the beat: look about, then head back the other way.
			_civDir = -_civDir;
			_civWait = Random.Shared.Float( 1.5f, 4f );
		}
	}

	/// <summary>One step along the beat in <see cref="_civDir"/>, toward its lane. False at the end of the beat.</summary>
	bool BeatStep( float dt )
	{
		var me = Me2;
		float a = Street.AngleOf( me );
		if ( (_civDir > 0 && a >= _beatHi) || (_civDir < 0 && a <= _beatLo) ) { Stand( dt ); return false; }
		var target = Street.Point( Math.Clamp( a + _civDir * 220f / Street.Center, _beatLo, _beatHi ), _lane );
		var dir = (target - me).Normal;
		Face( dir, dt );
		Walk( dir * _civPace, dt );
		return true;
	}

	/// <summary>The pair's second: a step behind its partner and to the side, facing the same way when stopped.</summary>
	void FollowPartner( float dt )
	{
		var p = _partner;
		var pm = p.Me2;
		float side = p._lane < Street.Center ? 1f : -1f;      // the road side away from the kerb it's nearest
		var spot = Street.Point( Street.AngleOf( pm ) - p._civDir * 50f / Street.Center, p._lane + side * 90f );
		var to = spot - Me2;
		if ( to.Length < 25f )
		{
			Stand( dt );
			LocalRotation = Rotation.Slerp( LocalRotation, p.LocalRotation, MathF.Min( 1f, dt * 4f ) );
			return;
		}
		Face( to.Normal, dt );
		Walk( to.Normal * (to.Length > 200f ? 0.9f : p._civPace * 1.1f), dt );
	}

	/// <summary>Go after <paramref name="p"/>; <paramref name="callPartner"/>: bring the partner along too.</summary>
	void PoliceChase( PlayerCharacter p, bool callPartner )
	{
		if ( _policeTarget == p ) return;
		bool fresh = _policeTarget is null;
		_policeTarget = p;
		_policeReturning = false;
		_awake = true;
		_civRoute = null;
		_sinceSeen = 0f;
		_burstLeft = 0;
		_nextBurst = ReactionTime;
		_lastPos = Me2;
		_sinceMoved = 0f;
		if ( fresh ) { _crumbs.Clear(); _crumbs.Add( Me2 ); }
		if ( callPartner && _partner.IsValid() && !_partner.IsDead && _partner.IsPolice ) _partner.PoliceChase( p, false );
	}

	void PoliceHurt( GameObject attacker )
	{
		if ( attacker?.GetComponent<PlayerCharacter>() is not PlayerCharacter p || p.Ship != Ship ) return;
		PoliceChase( p, true );
		_sinceProvoked = 0f;
	}

	void PoliceChaseUpdate( float dt )
	{
		var t = _policeTarget;
		var me = Me2;
		bool los = false;
		if ( t.IsValid() && t.Ship == Ship )
		{
			var them = new Vector2( t.LocalPosition.x, t.LocalPosition.y );
			bool hidden = Hidden( t );
			los = !hidden && (them - me).Length <= PoliceSight * 1.5f && !Interior.ClipSegment( me, them ).Hit;
			// Out on the street they know where you are; in a house only if you've just hurt them.
			if ( !hidden || _sinceProvoked < 10f ) _sinceSeen = 0f;
			else if ( _sinceSeen < PoliceGiveUp - PoliceLoseIndoors ) _sinceSeen = PoliceGiveUp - PoliceLoseIndoors;
			if ( los && _nextSpotted <= 0f ) { _nextSpotted = 0.5f; SpottedBy( t ); }
		}
		if ( !t.IsValid() || t.Health <= 0f || t.Ship != Ship || t.IsEva || !t.IsOnFoot || _sinceSeen > PoliceGiveUp
			|| (!IsWanted( t ) && _sinceProvoked > 10f) )
		{
			PoliceCalm();
			return;
		}
		if ( _crumbs.Count == 0 || (me - _crumbs[^1]).LengthSquared > 60f * 60f ) { if ( _crumbs.Count < 400 ) _crumbs.Add( me ); }
		if ( !los && RunDownRoad( t, dt ) ) return;
		Fight( t, dt );
	}

	/// <summary>No line of sight and the target's well along the hall: run down the road their way (a straight line
	/// would run into the house rows on the curve). False when they're close enough along it for <see cref="Fight"/>.</summary>
	bool RunDownRoad( PlayerCharacter t, float dt )
	{
		if ( Street is null ) return false;
		var me = Me2;
		var them = new Vector2( t.LocalPosition.x, t.LocalPosition.y );
		float am = Street.AngleOf( me ), at = Street.AngleOf( them );
		float gap = (at - am) * Street.Center;
		if ( MathF.Abs( gap ) < 250f ) return false;
		float step = MathF.Sign( gap ) * MathF.Min( MathF.Abs( gap ), 300f ) / Street.Center;
		float lane = Math.Clamp( them.Length, Street.RoadIn + 60f, Street.RoadOut - 60f );
		var dir = (Street.Point( am + step, lane ) - me).Normal;
		LocalRotation = Rotation.FromYaw( MathF.Atan2( dir.y, dir.x ).RadianToDegree() );
		Walk( dir, dt );
		return true;
	}

	/// <summary>Back on patrol: the way it came, then onto its beat.</summary>
	void PoliceCalm()
	{
		_policeTarget = null;
		_policeReturning = true;
		_civRoute = Enumerable.Reverse( _crumbs ).ToList();
		var start = _crumbs.Count > 0 ? _crumbs[0] : Me2;
		_civRoute.Add( Street.Point( Math.Clamp( Street.AngleOf( start ), _beatLo, _beatHi ), _lane ) );
		_civRouteAt = 0;
		_sinceMoved = 0f;
		_crumbs.Clear();
		_civWait = Random.Shared.Float( 1f, 3f );
	}
}
