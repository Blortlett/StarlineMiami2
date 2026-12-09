using System;

namespace SpaceBox;

/// <summary>
/// The gang member's brain: a hostile NPC on foot that holds a <see cref="StationHouse"/> (made by
/// <see cref="QuestLog"/>). Like the captain it works in ship-local 2D, with <see cref="ShipInterior.ClipSegment"/> for
/// line of sight; it gets around the house through its doorways (<see cref="StationHouse.Route"/>).
///
/// | State   | What it does |
/// |---------|--------------|
/// | Patrol  | Wanders room to room through the doorways, pausing in each. Spots a player in sight within
///             <see cref="SightRange"/> (or gets shot) → Fight, and alerts the rest of the gang in the house. |
/// | Fight   | With line of sight: faces you, strafes and fires bursts (the captain's <c>Fight</c>). Without: routes to
///             where it last saw you, room by room. After <see cref="GiveUpTime"/> with no sight of you → Patrol. |
/// | Dead    | Falls, drops its gun and some rounds (NpcCharacter). |
/// </summary>
public partial class NpcCharacter
{
	/// <summary>Hostile gang member: attacks players, and hurting it is never a crime.</summary>
	public bool IsHostile { get; private set; }

	/// <summary>The house it holds.</summary>
	public StationHouse House { get; private set; }

	[Property, Group( "Gang" )] public float SightRange { get; set; } = 1100f;

	/// <summary>Seconds without seeing the player before going back to patrolling.</summary>
	[Property, Group( "Gang" )] public float GiveUpTime { get; set; } = 8f;

	/// <summary>Damage dealt, as a fraction of the gun's own (gang guns hit softer than yours so 4 of them is fair).</summary>
	[Property, Group( "Gang" )] public float GangDamageScale { get; set; } = 0.55f;

	public enum GangState { Patrol, Fight }
	public GangState Gang { get; private set; } = GangState.Patrol;

	List<Vector2> _route;
	int _routeAt;
	TimeUntil _patrolWait;
	Vector2 _lastSeen;
	TimeSince _sinceSeen;
	PlayerCharacter _gangTarget;

	/// <summary>Turn this NPC into a gang member holding <paramref name="house"/>, armed with <paramref name="gun"/>.</summary>
	public void MakeGangMember( StationHouse house, ItemDefinition gun )
	{
		IsHostile = true;
		House = house;
		Weapon = gun ?? Items.RustyPistol;
		bool rifle = Weapon.HoldType == Sandbox.Citizen.CitizenAnimationHelper.HoldTypes.Rifle;   // any tier
		Rounds = rifle ? 24 : 10;                       // what it drops
		GameObject.Name = rifle ? "Gang Member (Rifle)" : "Gang Member";
		Tint = Color.White;
		Wear( Outfits.Gang, Random.Shared.Next() );   // the gang uniform (red beanie/bandana, dark jackets) marks them now

		// The captain's combat tuning, set per gun: the rifle sprays longer bursts.
		ShotInterval = rifle ? 0.13f : 0.45f;
		BurstShots = rifle ? new RangedFloat( 4f, 7f ) : new RangedFloat( 2f, 3f );
		BurstPause = rifle ? new RangedFloat( 1.0f, 1.8f ) : new RangedFloat( 0.8f, 1.6f );
		AimError = rifle ? 55f : 40f;
		ReactionTime = 0.6f;
		CaptainPace = 0.6f;
		Gang = GangState.Patrol;
		_patrolWait = Random.Shared.Float( 0.5f, 3f );
		LocalRotation = Rotation.FromYaw( Random.Shared.Float( 0f, 360f ) );
	}

	int MyRoom => House.IsValid() ? House.RoomAt( new Vector2( LocalPosition.x, LocalPosition.y ) ) : StationHouse.Outside;

	/// <summary>Players on foot in our station, alive.</summary>
	IEnumerable<PlayerCharacter> Players => CharacterBase.All.OfType<PlayerCharacter>()
		.Where( c => c.IsValid() && c.Ship == Ship && !c.IsEva && c.IsOnFoot && c.Health > 0f );

	/// <summary>The nearest player in our ship we can see (every frame: a plain loop, no LINQ garbage).</summary>
	PlayerCharacter NearestSeenPlayer()
	{
		var me = LocalPosition.WithZ( 0 );
		PlayerCharacter best = null;
		float bestD = float.MaxValue;
		var all = CharacterBase.All;
		for ( int i = 0; i < all.Count; i++ )
		{
			if ( all[i] is not PlayerCharacter c || !c.IsValid() || c.Ship != Ship || c.IsEva || !c.IsOnFoot || c.Health <= 0f ) continue;
			float d = c.LocalPosition.WithZ( 0 ).Distance( me );
			if ( d < bestD && CanSee( c ) ) { bestD = d; best = c; }
		}
		return best;
	}

	bool CanSee( PlayerCharacter p )
	{
		var me = new Vector2( LocalPosition.x, LocalPosition.y );
		var them = new Vector2( p.LocalPosition.x, p.LocalPosition.y );
		return (them - me).Length <= SightRange && !Interior.ClipShot( me, them ).Hit;
	}

	void GangUpdate( float dt )
	{
		var seen = NearestSeenPlayer();
		if ( seen is not null )
		{
			if ( Gang != GangState.Fight ) Alert( seen );
			_gangTarget = seen;
			_lastSeen = new Vector2( seen.LocalPosition.x, seen.LocalPosition.y );
			_sinceSeen = 0f;
		}

		if ( Gang == GangState.Fight )
		{
			if ( !_gangTarget.IsValid() || _gangTarget.Health <= 0f || _gangTarget.Ship != Ship || _gangTarget.IsEva || _sinceSeen > GiveUpTime )
			{
				BackToPatrol();
				return;
			}
			if ( seen is not null ) { _route = null; Fight( seen, dt ); }
			else Chase( dt );
			return;
		}

		Patrol( dt );
	}

	/// <summary>Start fighting <paramref name="p"/>, and wake up the rest of the gang in the house.</summary>
	void Alert( PlayerCharacter p )
	{
		EnterFight( p );
		if ( !House.IsValid() ) return;
		foreach ( var mate in Ship.GetComponentsInChildren<NpcCharacter>() )
			if ( mate != this && mate.IsHostile && !mate.IsDead && mate.House == House && mate.Gang != GangState.Fight )
				mate.EnterFight( p );
	}

	void EnterFight( PlayerCharacter p )
	{
		Gang = GangState.Fight;
		_gangTarget = p;
		_lastSeen = new Vector2( p.LocalPosition.x, p.LocalPosition.y );
		_sinceSeen = 0f;
		_route = null;
		_burstLeft = 0;
		_nextBurst = ReactionTime;
		_lastPos = new Vector2( LocalPosition.x, LocalPosition.y );
		_sinceMoved = 0f;
	}

	void BackToPatrol()
	{
		Gang = GangState.Patrol;
		_gangTarget = null;
		_route = null;
		_patrolWait = Random.Shared.Float( 1f, 2.5f );
	}

	/// <summary>Got shot: turn on whoever did it, even without having seen them.</summary>
	void GangHurt( GameObject attacker )
	{
		if ( attacker?.GetComponent<PlayerCharacter>() is PlayerCharacter p && Gang != GangState.Fight ) Alert( p );
	}

	void Patrol( float dt )
	{
		if ( _route is null || _routeAt >= _route.Count )
		{
			WalkLocal( Vector2.Zero, dt );
			if ( _patrolWait > 0f || !House.IsValid() || House.Rooms.Count == 0 ) return;
			int from = MyRoom;
			int to = Random.Shared.Next( House.Rooms.Count );
			if ( House.Rooms.Count > 1 && to == from ) to = (to + 1) % House.Rooms.Count;
			_route = House.Route( from, to );
			_routeAt = 0;
			if ( _route is not null && _route.Count > 0 )   // somewhere in the room, not dead centre
				_route[^1] += new Vector2( Random.Shared.Float( -70f, 70f ), Random.Shared.Float( -70f, 70f ) );
			_patrolWait = Random.Shared.Float( 1.5f, 4f );
			return;
		}
		FollowRoute( dt, 0.45f );
	}

	/// <summary>No line of sight in a fight: route through the house to the room they were last seen in.</summary>
	void Chase( float dt )
	{
		var me = new Vector2( LocalPosition.x, LocalPosition.y );
		if ( _route is null || _routeAt >= _route.Count || _sinceMoved > 1.2f )
		{
			int from = MyRoom;
			int to = House.IsValid() ? House.RoomAt( _lastSeen ) : StationHouse.Outside;
			_route = House.IsValid() ? House.Route( from, to ) ?? new List<Vector2>() : new List<Vector2>();
			_route.Add( _lastSeen );
			_routeAt = 0;
			_sinceMoved = 0f;
		}
		if ( (me - _lastSeen).Length < 30f ) { WalkLocal( Vector2.Zero, dt ); return; }
		FollowRoute( dt, 1f );
	}

	void FollowRoute( float dt, float pace )
	{
		var me = new Vector2( LocalPosition.x, LocalPosition.y );
		var goal = _route[_routeAt];
		var to = goal - me;
		if ( to.Length < 28f )
		{
			_routeAt++;
			if ( _routeAt >= _route.Count ) { WalkLocal( Vector2.Zero, dt ); return; }
			to = _route[_routeAt] - me;
		}
		var dir = to.Normal;
		LocalRotation = Rotation.Slerp( LocalRotation, Rotation.FromYaw( MathF.Atan2( dir.y, dir.x ).RadianToDegree() ), MathF.Min( 1f, dt * 8f ) );
		Walk( dir * pace, dt );
		// Stuck on a corner for a while (patrolling): give up on this leg.
		if ( Gang == GangState.Patrol && _sinceMoved > 2f ) { _route = null; _sinceMoved = 0f; }
	}
}
