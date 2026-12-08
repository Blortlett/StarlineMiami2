using System;

namespace SpaceBox;

/// <summary>
/// Tier 1 pirate on foot (<see cref="PirateStationSpawner"/>): lives in a <see cref="PatrolZone"/> of the pirate station
/// (a house or the lab), armed with a Rusty Pistol or Rusty Rifle. Pirates only patrol: they never stop to work.
///
/// | State  | What it does |
/// |--------|--------------|
/// | Patrol | Walks spot to spot round its zone through the doorways, pausing briefly. Asleep with no player near (like
///            civilians). Sees a player within <see cref="SightRange"/> with line of sight, gets shot, or hears a player's
///            gunshot within <see cref="PirateHearing"/> → Fight, and calls in the pirates of its zone and any pirate
///            within <see cref="PirateAlertRadius"/>. A pirate shooting at someone also sets off pirates who hear it. |
/// | Fight  | The captain's <c>Fight</c> (strafing bursts). Without line of sight: routes through its zone to the room the
///            target was last seen in (or heads straight for them outside the zone). After <see cref="GiveUpTime"/>
///            unseen → retraces its steps into the zone and patrols again. |
/// Damage is scaled by <see cref="GangDamageScale"/>; never runs dry or flees; drops its gun and some rounds.
/// Killing pirates is never a crime.
/// </summary>
public partial class NpcCharacter
{
	public bool IsPirate { get; private set; }

	/// <summary>The house or lab it patrols (pirates and scientists).</summary>
	public PatrolZone Zone { get; private set; }

	/// <summary>Hears a player's gunshot within this (units, through walls).</summary>
	[Property, Group( "Pirate" )] public float PirateHearing { get; set; } = 900f;

	/// <summary>Pirates within this of one that starts a fight join in.</summary>
	[Property, Group( "Pirate" )] public float PirateAlertRadius { get; set; } = 700f;

	/// <summary>In a fight (for tests and the HUD).</summary>
	public bool IsPirateFighting => IsPirate && _pirateTarget is not null;

	/// <summary>Open ground (the ruins): it keeps within this of its post.</summary>
	[Property, Group( "Pirate" )] public float PirateRoam { get; set; } = 550f;

	/// <summary>Where it keeps to on open ground (null in rooms).</summary>
	public Vector2? PiratePost { get; private set; }

	PlayerCharacter _pirateTarget;
	bool _pirateReturning;
	TimeUntil _nextPirateLook;

	/// <summary>Turn this (freshly spawned) NPC into a tier 1 pirate patrolling <paramref name="zone"/>.</summary>
	public void MakePirate( PatrolZone zone, ItemDefinition gun, Vector2? post = null )
	{
		IsPirate = true;
		Zone = zone;
		PiratePost = post;
		Weapon = gun ?? Items.RustyPistol;
		bool rifle = Weapon.HoldType == Sandbox.Citizen.CitizenAnimationHelper.HoldTypes.Rifle;
		Rounds = rifle ? 24 : 10;                 // what it drops
		MaxHealth = 70f;
		Health = MaxHealth;
		Tint = Color.White;
		Wear( Outfits.Pirate, Random.Shared.Next() );
		GameObject.Name = rifle ? "Pirate (Rifle)" : "Pirate";

		ShotInterval = rifle ? 0.13f : 0.45f;
		BurstShots = rifle ? new RangedFloat( 4f, 7f ) : new RangedFloat( 2f, 3f );
		BurstPause = rifle ? new RangedFloat( 1.0f, 1.8f ) : new RangedFloat( 0.8f, 1.6f );
		AimError = rifle ? 55f : 40f;
		ReactionTime = 0.6f;
		CaptainPace = 0.65f;

		_civPace = Random.Shared.Float( 0.38f, 0.46f );
		_civWait = Random.Shared.Float( 0f, 3f );
		_nextAwakeCheck = Random.Shared.Float( 0f, 1f );
		LocalRotation = Rotation.FromYaw( Random.Shared.Float( 0f, 360f ) );
	}

	void PirateUpdate( float dt )
	{
		if ( _pirateTarget is not null ) { PirateFightUpdate( dt ); return; }

		if ( _nextAwakeCheck <= 0f )
		{
			_nextAwakeCheck = 1f;
			_awake = _pirateReturning || CivilianSpawner.PlayerNear( Ship, WorldPosition );
		}
		if ( !_awake ) { Stand( dt ); return; }

		if ( _nextPirateLook <= 0f )
		{
			_nextPirateLook = 0.25f;
			var seen = Players.Where( CanSee ).OrderBy( p => (new Vector2( p.LocalPosition.x, p.LocalPosition.y ) - Me2).LengthSquared ).FirstOrDefault();
			if ( seen is not null ) { PirateAlert( seen ); return; }
		}

		if ( _civRoute is not null && _civRouteAt < _civRoute.Count ) { FollowCivRoute( dt, _civPace / CaptainPace, false ); return; }
		_pirateReturning = false;
		Stand( dt );
		if ( _civWait > 0f ) return;
		PatrolNext();
	}

	/// <summary>Off to another spot: usually a room next door, sometimes further, now and then the same room.</summary>
	void PatrolNext()
	{
		if ( !Zone.IsValid() ) return;
		var rng = Random.Shared;
		int from = Zone.NearestRoom( Me2 );
		if ( PiratePost is Vector2 post )
		{
			// Open ground: a spot near its post it can walk straight to (back to the post itself if none).
			var me = Me2;
			var near = Zone.Spots( from ).Where( s => (s.At - post).Length < PirateRoam && (s.At - me).Length > 120f && Zone.CanWalk( me, s.At ) ).ToList();
			_civRoute = near.Count > 0 ? new List<Vector2> { near[rng.Next( near.Count )].At } : Zone.Route( from, from, me, post );
			_civRouteAt = 0;
			_sinceMoved = 0f;
			_civWait = rng.Float( 1.5f, 4.5f );
			return;
		}
		var next = Zone.Neighbours( from ).ToList();
		int to = next.Count > 0 && rng.Float() < 0.75f ? next[rng.Next( next.Count )] : rng.Next( Zone.RoomCount );
		var spot = Zone.RandomSpot( to, rng );
		_civRoute = Zone.Route( from, to, Me2, spot.At );
		_civRouteAt = 0;
		_sinceMoved = 0f;
		_civWait = rng.Float( 1f, 3.5f );   // a short look round at each stop
	}

	/// <summary>Start a fight with <paramref name="p"/> and bring in the pirates of its zone and those close by.</summary>
	void PirateAlert( PlayerCharacter p )
	{
		PirateEngage( p );
		foreach ( var c in CharacterBase.All )
			if ( c is NpcCharacter n && n != this && n.IsPirate && !n.IsDead && n.Ship == Ship && n._pirateTarget is null
				&& (n.Zone == Zone || (n.Me2 - Me2).LengthSquared < PirateAlertRadius * PirateAlertRadius) )
				n.PirateEngage( p );
	}

	void PirateEngage( PlayerCharacter p )
	{
		if ( !p.IsValid() || _pirateTarget == p ) return;
		bool fresh = _pirateTarget is null;
		_pirateTarget = p;
		_pirateReturning = false;
		_awake = true;
		_civRoute = null;
		_lastSeen = new Vector2( p.LocalPosition.x, p.LocalPosition.y );
		_sinceSeen = 0f;
		_burstLeft = 0;
		_nextBurst = ReactionTime;
		_lastPos = Me2;
		_sinceMoved = 0f;
		if ( fresh ) { _crumbs.Clear(); _crumbs.Add( Me2 ); }
	}

	void PirateHurt( GameObject attacker )
	{
		if ( attacker?.GetComponent<PlayerCharacter>() is PlayerCharacter p && p.Ship == Ship && _pirateTarget is null ) PirateAlert( p );
		_sinceSeen = 0f;
	}

	/// <summary>A gunshot at ship-local <paramref name="at"/>: a player's within earshot → go for them; a pirate's at someone →
	/// join in against that someone.</summary>
	void PirateHears( CharacterBase shooter, Vector2 at )
	{
		if ( _pirateTarget is not null || (at - Me2).LengthSquared > PirateHearing * PirateHearing ) return;
		if ( shooter is PlayerCharacter p ) PirateAlert( p );
		else if ( shooter is NpcCharacter n && n.IsPirate && n._pirateTarget.IsValid() ) PirateEngage( n._pirateTarget );
	}

	void PirateFightUpdate( float dt )
	{
		var t = _pirateTarget;
		var me = Me2;
		bool los = false;
		if ( t.IsValid() && t.Ship == Ship )
		{
			los = CanSee( t );
			if ( los ) { _lastSeen = new Vector2( t.LocalPosition.x, t.LocalPosition.y ); _sinceSeen = 0f; }
		}
		if ( !t.IsValid() || t.Health <= 0f || t.Ship != Ship || t.IsEva || !t.IsOnFoot || _sinceSeen > GiveUpTime )
		{
			PirateCalm();
			return;
		}
		if ( _crumbs.Count == 0 || (me - _crumbs[^1]).LengthSquared > 60f * 60f ) { if ( _crumbs.Count < 400 ) _crumbs.Add( me ); }

		if ( los ) { _civRoute = null; Fight( t, dt ); return; }

		// No sight of them: through the zone's doorways to where they were last seen, else straight their way.
		if ( Zone.IsValid() && Zone.RoomAt( _lastSeen ) is int goal && goal != PatrolZone.Outside && Zone.RoomAt( me ) is int at && at != PatrolZone.Outside )
		{
			if ( _civRoute is null || _civRouteAt >= _civRoute.Count || _sinceMoved > 1.2f )
			{
				_civRoute = Zone.Route( at, goal, me, _lastSeen ) ?? new List<Vector2> { _lastSeen };
				_civRouteAt = 0;
				_sinceMoved = 0f;
			}
			if ( (me - _lastSeen).Length < 30f ) { Stand( dt ); return; }
			FollowCivRoute( dt, 1f, false );
			return;
		}
		Fight( t, dt );
	}

	/// <summary>Lost them: back the way it came into its zone, then patrol.</summary>
	void PirateCalm()
	{
		_pirateTarget = null;
		_pirateReturning = true;
		_civRoute = Enumerable.Reverse( _crumbs ).ToList();
		_civRouteAt = 0;
		_sinceMoved = 0f;
		_crumbs.Clear();
		_civWait = Random.Shared.Float( 1f, 3f );
	}
}
