using System;

namespace SpaceBox;

/// <summary>
/// Scientist on the pirate station (<see cref="PirateStationSpawner"/>): unarmed, lab coat, lives in a
/// <see cref="PatrolZone"/>. Never attacks, and doesn't mind players walking past.
///
/// | State  | What it does |
/// |--------|--------------|
/// | Work   | Lab: walks to a spot at a bench or machine, faces it and works there a while, then on to another room. In a
///            house: potters room to room, pausing. Asleep with no player near. |
/// | Flee   | Hears a gunshot within <see cref="ScientistHearing"/> (anyone's, through walls), sees someone die within
///            <see cref="ScientistDeathRadius"/>, or gets hurt: runs through the doorways to the room of its zone
///            furthest from it, then cowers there (crouched) until things have been quiet for <see cref="ScientistCalm"/>
///            seconds, then goes back to work. Another shot while cowering near it sends it running again. |
/// Drops a little cash.
/// </summary>
public partial class NpcCharacter
{
	public bool IsScientist { get; private set; }

	/// <summary>Running or cowering (for tests).</summary>
	public bool IsScientistScared => IsScientist && _sciScared;

	/// <summary>Hears gunshots within this (units, through walls).</summary>
	[Property, Group( "Scientist" )] public float ScientistHearing { get; set; } = 1400f;

	/// <summary>Someone dying within this sends it running.</summary>
	[Property, Group( "Scientist" )] public float ScientistDeathRadius { get; set; } = 700f;

	/// <summary>Seconds of quiet before it stops cowering.</summary>
	[Property, Group( "Scientist" )] public float ScientistCalm { get; set; } = 20f;

	bool _sciScared;
	bool _sciCowering;
	TimeSince _sinceScare;
	Vector2? _workFacing;

	/// <summary>Turn this (freshly spawned) NPC into a scientist living in <paramref name="zone"/>.</summary>
	public void MakeScientist( PatrolZone zone )
	{
		IsScientist = true;
		Zone = zone;
		Weapon = null;                // unarmed: nothing to drop but cash
		Rounds = 0;
		MaxHealth = 40f;
		Health = MaxHealth;
		CaptainPace = 1f;             // Walk() scales by this; the brain passes its own pace
		Tint = Color.White;
		Wear( Outfits.Scientist, Random.Shared.Next() );
		GameObject.Name = "Scientist";

		_civPace = Random.Shared.Float( 0.3f, 0.4f );
		_civWait = Random.Shared.Float( 0f, 4f );
		_nextAwakeCheck = Random.Shared.Float( 0f, 1f );
		LocalRotation = Rotation.FromYaw( Random.Shared.Float( 0f, 360f ) );
	}

	void ScientistUpdate( float dt )
	{
		Crouching = _sciCowering;
		if ( _sciScared ) { ScientistFleeUpdate( dt ); return; }

		if ( _nextAwakeCheck <= 0f )
		{
			_nextAwakeCheck = 1f;
			_awake = CivilianSpawner.PlayerNear( Ship, WorldPosition );
		}
		if ( !_awake ) { Stand( dt ); return; }

		if ( _civRoute is not null && _civRouteAt < _civRoute.Count ) { FollowCivRoute( dt, _civPace, false ); return; }

		// At the spot: face the bench / machine and get on with it.
		Stand( dt );
		if ( _workFacing is Vector2 f ) Face( f, dt, 4f );
		if ( _civWait > 0f ) return;
		ScientistNext();
	}

	void ScientistNext()
	{
		if ( !Zone.IsValid() ) return;
		var rng = Random.Shared;
		int from = Zone.NearestRoom( Me2 );
		var next = Zone.Neighbours( from ).ToList();
		bool lab = Zone.IsLab;
		// Lab: often another spot in the same room (the next bench), else next door. House: room to room.
		int to = lab && rng.Float() < 0.4f ? from
			: next.Count > 0 && rng.Float() < 0.8f ? next[rng.Next( next.Count )] : rng.Next( Zone.RoomCount );
		var spot = lab ? Zone.RandomWorkSpot( to, rng ) : Zone.RandomSpot( to, rng );
		_civRoute = Zone.Route( from, to, Me2, spot.At );
		_civRouteAt = 0;
		_sinceMoved = 0f;
		_workFacing = lab ? spot.Facing : null;
		_civWait = lab ? rng.Float( 8f, 22f ) : rng.Float( 4f, 12f );
	}

	/// <summary>Something frightening at ship-local <paramref name="from"/>: run to the far side of the zone (again, if
	/// it's already cowering somewhere the danger has come close to).</summary>
	void ScientistScare( Vector2 from )
	{
		_sinceScare = 0f;
		_awake = true;
		if ( _sciScared && !_sciCowering ) return;                                    // already running
		if ( _sciCowering && (from - Me2).LengthSquared > 900f * 900f ) return;     // far off: stay put
		_sciScared = true;
		_sciCowering = false;
		_workFacing = null;
		_civWait = 0f;
		if ( !Zone.IsValid() ) { _civRoute = null; return; }
		int at = Zone.NearestRoom( Me2 );
		int to = Zone.FurthestRoomFrom( from );
		if ( to == at && Zone.RoomCount > 1 )   // already the furthest room: the next furthest one
			to = Enumerable.Range( 0, Zone.RoomCount ).Where( r => r != at ).OrderByDescending( r => (Zone.RoomMiddle( r ) - from).LengthSquared ).First();
		// The spot in that room furthest from the danger.
		var spot = Zone.Spots( to ).OrderByDescending( s => (s.At - from).LengthSquared ).First();
		_civRoute = Zone.Route( at, to, Me2, spot.At ) ?? new List<Vector2> { spot.At };
		_civRouteAt = 0;
		_sinceMoved = 0f;
	}

	void ScientistFleeUpdate( float dt )
	{
		if ( !_sciCowering )
		{
			if ( _civRoute is not null && _civRouteAt < _civRoute.Count ) { FollowCivRoute( dt, 1f, true ); return; }
			_sciCowering = true;
		}
		Stand( dt );
		if ( _sinceScare > ScientistCalm )
		{
			_sciScared = false;
			_sciCowering = false;
			Crouching = false;
			_civWait = Random.Shared.Float( 2f, 5f );
		}
	}

	// ───────────────────────────── Hearing (host) ─────────────────────────────

	/// <summary>Host: a hand-weapon shot by <paramref name="shooter"/> from ship-local <paramref name="at"/> aboard
	/// <paramref name="ship"/>. Scientists who hear it run; pirates who hear it may join in.</summary>
	public static void HeardGunshot( CharacterBase shooter, Ship ship, Vector3 at )
	{
		if ( !ship.IsValid() ) return;
		var p = new Vector2( at.x, at.y );
		foreach ( var c in CharacterBase.All )
		{
			if ( c is not NpcCharacter n || n == shooter || n.IsDead || n.Ship != ship ) continue;
			if ( n.IsScientist && (n.Me2 - p).LengthSquared < n.ScientistHearing * n.ScientistHearing ) n.ScientistScare( p );
			else if ( n.IsPirate ) n.PirateHears( shooter, p );
		}
	}

	/// <summary>Host: <paramref name="victim"/> just died. Scientists near it run.</summary>
	public static void HeardDeath( CharacterBase victim )
	{
		if ( victim.IsEva || !victim.Ship.IsValid() ) return;
		var p = new Vector2( victim.LocalPosition.x, victim.LocalPosition.y );
		foreach ( var c in CharacterBase.All )
			if ( c is NpcCharacter n && n != victim && n.IsScientist && !n.IsDead && n.Ship == victim.Ship
				&& (n.Me2 - p).LengthSquared < n.ScientistDeathRadius * n.ScientistDeathRadius )
				n.ScientistScare( p );
	}

	void ScientistHurt( GameObject attacker )
	{
		var from = attacker.IsValid() && Ship.IsValid() ? Ship.WorldTransform.PointToLocal( attacker.WorldPosition ) : LocalPosition;
		_sciCowering = false;   // hit while cowering: run again
		_sciScared = false;
		ScientistScare( new Vector2( from.x, from.y ) );
	}
}
