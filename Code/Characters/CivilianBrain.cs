using System;

namespace SpaceBox;

/// <summary>
/// One ring hall's road, worked out at runtime from its houses' front doors (see <see cref="CivilianSpawner"/>):
/// an arc around the station's centre, all ship-local. Angles are radians relative to <see cref="Mid"/>.
/// </summary>
public sealed class CivStreet
{
	public string Hall;
	/// <summary>Direction of the hall's middle (radians, ship-local atan2).</summary>
	public float Mid;
	/// <summary>Walkable span along the road, relative to <see cref="Mid"/> (radians).</summary>
	public float Lo, Hi;
	/// <summary>The road's two edges (the house rows' front walls), distance from the station centre.</summary>
	public float RoadIn, RoadOut;

	public float Center => (RoadIn + RoadOut) * 0.5f;
	public float HalfWidth => (RoadOut - RoadIn) * 0.5f;

	/// <summary>Angle of a ship-local point, relative to <see cref="Mid"/> (radians, -π..π).</summary>
	public float AngleOf( Vector2 p )
	{
		float a = MathF.Atan2( p.y, p.x ) - Mid;
		while ( a > MathF.PI ) a -= 2f * MathF.PI;
		while ( a < -MathF.PI ) a += 2f * MathF.PI;
		return a;
	}

	public Vector2 Point( float angle, float radius )
	{
		float a = Mid + angle;
		return new Vector2( MathF.Cos( a ), MathF.Sin( a ) ) * radius;
	}

	/// <summary>A door on one of the road's edges (a front door), not an alley side door.</summary>
	public bool IsFront( Vector2 door ) => MathF.Abs( door.Length - RoadIn ) < 15f || MathF.Abs( door.Length - RoadOut ) < 15f;

	/// <summary>The middle of the road, halfway along the hall (ship-local).</summary>
	public Vector2 MidPoint => Point( (Lo + Hi) * 0.5f, Center );

	/// <summary>Doorways of a house that lead outside (the road or an alley).</summary>
	public static IEnumerable<Vector2> OutsideDoors( StationHouse h )
	{
		for ( int d = 0; d < h.Doors.Count && 2 * d + 1 < h.DoorRooms.Count; d++ )
			if ( h.DoorRooms[2 * d] == StationHouse.Outside || h.DoorRooms[2 * d + 1] == StationHouse.Outside )
				yield return h.DoorPoint( d );
	}

	/// <summary>
	/// A hall's road from its houses' outside doors. Every house in a row has its front doors on the row's road-side wall, so
	/// the two most common outside-door radii are the road's edges (alley side doors are scattered between). The span
	/// along the hall is the span of those front doors. Null if it can't be worked out.
	/// </summary>
	public static CivStreet FromHouses( string hall, IEnumerable<StationHouse> houses )
	{
		var outside = houses.SelectMany( OutsideDoors ).ToList();
		if ( outside.Count < 4 ) return null;

		var edges = outside.GroupBy( p => MathF.Round( p.Length / 10f ) * 10f ).OrderByDescending( g => g.Count() ).Take( 2 ).Select( g => g.Key ).OrderBy( r => r ).ToList();
		if ( edges.Count < 2 ) return null;

		var mean = outside.Aggregate( Vector2.Zero, ( a, b ) => a + b.Normal );
		var street = new CivStreet { Hall = hall, Mid = MathF.Atan2( mean.y, mean.x ), RoadIn = edges[0], RoadOut = edges[1] };
		var fronts = outside.Where( street.IsFront ).Select( street.AngleOf ).ToList();
		street.Lo = fronts.Min();
		street.Hi = fronts.Max();
		return street;
	}

	/// <summary>On the road (or near enough to run down it).</summary>
	public bool OnRoad( Vector2 p, float pad = 0f )
	{
		float r = p.Length;
		float a = AngleOf( p );
		return r >= RoadIn - pad && r <= RoadOut + pad && a >= Lo - 0.02f && a <= Hi + 0.02f;
	}
}

/// <summary>
/// The civilian's brain: background people for the housing halls, made by <see cref="CivilianSpawner"/>. Deliberately
/// dumb and cheap - no sight checks, no pathfinding beyond a house's own door graph, and it doesn't think at all
/// while no player is near (<see cref="CivilianSpawner.SleepDistance"/>).
///
/// | Role    | What it does |
/// |---------|--------------|
/// | Home    | Potters about its <see cref="StationHouse"/>: stands a while, walks to another room through the doorways. If a
///             gang quest takes the house it walks out and becomes a Walker. |
/// | Loiter  | Stands outside a front door facing the road, now and then turning a little. |
/// | Walker  | Strolls along the road in a lane, sometimes stopping; turns round at the ends of the hall. |
/// | Flee    | Hurt (or someone near it was): sprints out of the house if inside, then down the road away from whoever did
///             it, for a few seconds. Calms down into a Walker. |
/// | Aggro   | Homeless only (HomelessBrain.cs): bat out, chasing a player until leashed, then back to Home. |
///
/// Homeless squatters (<see cref="CivRole.Homeless"/> at spawn) are Home civilians in a wrecked house with the extras in
/// HomelessBrain.cs; they never flee.
/// </summary>
public partial class NpcCharacter
{
	public enum CivRole { None, Home, Loiter, Walker, Flee, Homeless, Aggro }

	/// <summary>Background civilian (see <see cref="CivilianSpawner"/>): unarmed, flees when hurt.</summary>
	public bool IsCivilian => Civ != CivRole.None;

	public CivRole Civ { get; private set; } = CivRole.None;

	/// <summary>Credits of cash an ordinary civilian (not homeless) drops when killed: a random amount from Min to Max.</summary>
	[Property, Group( "Civilian" )] public int CivilianCashMin { get; set; } = 20;
	[Property, Group( "Civilian" )] public int CivilianCashMax { get; set; } = 52;

	/// <summary>The hall road it lives on.</summary>
	public CivStreet Street { get; private set; }

	/// <summary>Its house (Home role; also kept for a fleeing home NPC).</summary>
	public StationHouse HomeHouse { get; private set; }

	/// <summary>Walking pace as a fraction of <see cref="CharacterBase.MaxSpeed"/>.</summary>
	float _civPace = 0.4f;
	float _lane;                 // walker: distance from the station centre it keeps to
	int _civDir = 1;             // walker / flee: +1 = increasing angle
	TimeUntil _civWait;          // home / loiter / walker: standing still until this runs out
	TimeUntil _civNextPause;     // walker: when it next considers stopping
	TimeUntil _fleeFor;
	Vector2 _fleeFrom;
	TimeUntil _nextAwakeCheck;
	bool _awake = true;
	List<Vector2> _civRoute;
	int _civRouteAt;

	/// <summary>Turn this (freshly spawned) NPC into a civilian on <paramref name="street"/>.</summary>
	public void MakeCivilian( CivRole role, CivStreet street, StationHouse home = null )
	{
		Civ = role;
		Street = street;
		HomeHouse = home;
		Weapon = null;              // unarmed: nothing to drop
		Rounds = 0;
		MaxHealth = 40f;
		Health = MaxHealth;
		CaptainPace = 1f;           // Walk() scales by this; civilians pass their own pace
		_civPace = Random.Shared.Float( 0.32f, 0.48f );
		GameObject.Name = $"Civilian ({role})";

		// Dressed for the quarter it lives in (upper class, slums, warzone); some street people are station workers.
		Tint = Color.White;
		bool indoors = role is CivRole.Home or CivRole.Homeless;
		Wear( Outfits.ForHall( street.Hall, !indoors, Random.Shared ), Random.Shared.Next() );
		if ( role == CivRole.Homeless ) MakeHomeless( home );   // dressed like the slum's poor for now

		_civDir = Random.Shared.Next( 2 ) == 0 ? -1 : 1;
		_lane = street.Center + _civDir * Random.Shared.Float( 70f, 200f );   // keep right-ish, clear of the kerb props
		_civWait = Random.Shared.Float( 0f, 6f );
		_civNextPause = Random.Shared.Float( 6f, 15f );
		_nextAwakeCheck = Random.Shared.Float( 0f, 1f );   // stagger the checks
	}

	Vector2 Me2 => new( LocalPosition.x, LocalPosition.y );

	/// <summary>Face a ship-local direction (smoothly).</summary>
	void Face( Vector2 dir, float dt, float rate = 6f )
	{
		if ( dir.LengthSquared < 0.0001f ) return;
		var yaw = MathF.Atan2( dir.y, dir.x ).RadianToDegree();
		LocalRotation = Rotation.Slerp( LocalRotation, Rotation.FromYaw( yaw ), MathF.Min( 1f, dt * rate ) );
	}

	/// <summary>Stand still. Skips the wall check once stopped (it's the expensive part and nothing's moving).</summary>
	void Stand( float dt )
	{
		if ( LocalVelocity.LengthSquared > 1f ) WalkLocal( Vector2.Zero, dt );
	}

	void CivilianUpdate( float dt )
	{
		// Asleep with nobody around: don't think, don't move. Checked about once a second.
		if ( _nextAwakeCheck <= 0f )
		{
			_nextAwakeCheck = 1f;
			_awake = Civ is CivRole.Flee or CivRole.Aggro || CivilianSpawner.PlayerNear( Ship, WorldPosition );
			if ( _awake && Civ == CivRole.Home && HomeHouse.IsValid() && (HomeHouse.Occupied || HouseLocks.Of( Scene )?.IsOwned( HomeHouse ) == true) ) LeaveHome();
		}
		if ( !_awake ) { Stand( dt ); return; }
		if ( IsHomeless ) WatchHouse();

		switch ( Civ )
		{
			case CivRole.Home: HomeUpdate( dt ); break;
			case CivRole.Loiter: LoiterUpdate( dt ); break;
			case CivRole.Walker: WalkerUpdate( dt ); break;
			case CivRole.Flee: FleeUpdate( dt ); break;
			case CivRole.Aggro: AggroUpdate( dt ); break;
		}
	}

	// ───────────────────────────── Home ─────────────────────────────

	void HomeUpdate( float dt )
	{
		if ( !HomeHouse.IsValid() ) { Civ = CivRole.Walker; return; }
		if ( _civRoute is not null && _civRouteAt < _civRoute.Count )
		{
			if ( IsHomeless && HomelessUnstick( dt ) ) return;
			FollowCivRoute( dt, _civPace * 0.8f, false );
			return;
		}

		Stand( dt );
		int from = HomeHouse.RoomAt( Me2 );
		bool outside = IsHomeless && from == StationHouse.Outside;    // a homeless back from a chase that didn't make it in
		if ( !outside && (_civWait > 0f || HomeHouse.Rooms.Count < 2) ) return;

		int to = Random.Shared.Next( HomeHouse.Rooms.Count );
		if ( to == from && HomeHouse.Rooms.Count > 1 ) to = (to + 1) % HomeHouse.Rooms.Count;
		_civRoute = outside ? HousePath( HomeHouse.RoomPoint( to ) ) : HomeHouse.Route( from, to );
		_civRouteAt = 0;
		if ( _civRoute is { Count: > 0 } )
			_civRoute[^1] += new Vector2( Random.Shared.Float( -60f, 60f ), Random.Shared.Float( -60f, 60f ) );
		_civWait = Random.Shared.Float( 5f, 14f );
	}

	/// <summary>A gang moved in: walk out the front door and become a street walker.</summary>
	void LeaveHome()
	{
		Civ = CivRole.Walker;
		_civRoute = HomeHouse.Route( HomeHouse.RoomAt( Me2 ), StationHouse.Outside );
		_civRouteAt = 0;
		HomeHouse = null;
	}

	// ───────────────────────────── Loiter ─────────────────────────────

	void LoiterUpdate( float dt )
	{
		Stand( dt );
		if ( _civWait > 0f ) return;
		// Look along the road a bit, then settle again.
		var toRoad = Street.Point( Street.AngleOf( Me2 ), Street.Center ) - Me2;
		var yaw = MathF.Atan2( toRoad.y, toRoad.x ).RadianToDegree() + Random.Shared.Float( -70f, 70f );
		LocalRotation = Rotation.FromYaw( yaw );
		_civWait = Random.Shared.Float( 4f, 12f );
	}

	// ───────────────────────────── Walker ─────────────────────────────

	void WalkerUpdate( float dt )
	{
		// Still on the way out of a house (left home, or calmed down from fleeing inside one).
		if ( _civRoute is not null && _civRouteAt < _civRoute.Count ) { FollowCivRoute( dt, _civPace, false ); return; }

		if ( _civWait > 0f ) { Stand( dt ); return; }
		if ( ToRoad( dt, _civPace, false ) ) return;
		if ( _civNextPause <= 0f )
		{
			_civNextPause = Random.Shared.Float( 8f, 20f );
			if ( Random.Shared.Float() < 0.35f ) { _civWait = Random.Shared.Float( 2f, 6f ); if ( Random.Shared.Float() < 0.3f ) _civDir = -_civDir; return; }
		}

		if ( !RoadStep( dt, _civPace, false ) )
		{
			// End of the hall: stop a moment and head back the other way.
			_civDir = -_civDir;
			_lane = Street.Center + _civDir * MathF.Abs( _lane - Street.Center );
			_civWait = Random.Shared.Float( 1f, 4f );
		}
	}

	/// <summary>One step along the road in <see cref="_civDir"/>, steering toward the lane. False at the hall's end.</summary>
	bool RoadStep( float dt, float pace, bool sprint )
	{
		var me = Me2;
		float a = Street.AngleOf( me );
		if ( (_civDir > 0 && a >= Street.Hi) || (_civDir < 0 && a <= Street.Lo) ) { Stand( dt ); return false; }

		float lead = 220f / Street.Center;   // aim a little way ahead along the arc
		var target = Street.Point( a + _civDir * lead, _lane );
		var dir = (target - me).Normal;
		Face( dir, dt );
		if ( sprint ) WalkLocal( dir, dt, true );
		else Walk( dir * pace, dt );
		return true;
	}

	// ───────────────────────────── Flee ─────────────────────────────

	/// <summary>Hurt: run from the attacker, and set off anyone close by too.</summary>
	void CivilianHurt( GameObject attacker )
	{
		var from = attacker.IsValid() && Ship.IsValid() ? Ship.WorldTransform.PointToLocal( attacker.WorldPosition ) : LocalPosition;
		var from2 = new Vector2( from.x, from.y );
		if ( IsHomeless ) HomelessHurt( attacker );   // fights back, never runs
		else StartFlee( from2 );

		if ( !Ship.IsValid() ) return;
		foreach ( var c in CharacterBase.All )
			if ( c is NpcCharacter n && n != this && n.IsCivilian && !n.IsHomeless && !n.IsDead && n.Ship == Ship
				&& (n.Me2 - Me2).LengthSquared < 700f * 700f )
				n.StartFlee( from2 );
	}

	void StartFlee( Vector2 from )
	{
		_fleeFrom = from;
		_fleeFor = Random.Shared.Float( 7f, 11f );
		_awake = true;
		var wasHome = Civ == CivRole.Home;
		Civ = CivRole.Flee;
		_civWait = 0f;

		// Inside a house: out the front door first.
		var house = HomeHouse.IsValid() ? HomeHouse : null;
		if ( house is not null && house.RoomAt( Me2 ) != StationHouse.Outside )
		{
			_civRoute = house.Route( house.RoomAt( Me2 ), StationHouse.Outside );
			_civRouteAt = 0;
		}
		else _civRoute = null;
		if ( wasHome ) HomeHouse = null;   // it won't go back in

		// Down the road away from the threat.
		float da = Street.AngleOf( Me2 ) - Street.AngleOf( from );
		_civDir = MathF.Abs( da ) < 0.0005f ? (Random.Shared.Next( 2 ) == 0 ? -1 : 1) : MathF.Sign( da );
	}

	void FleeUpdate( float dt )
	{
		if ( _fleeFor <= 0f )
		{
			Civ = CivRole.Walker;
			_lane = Street.Center + _civDir * Random.Shared.Float( 70f, 200f );
			_civWait = Random.Shared.Float( 1f, 3f );   // catch its breath
			return;
		}

		if ( _civRoute is not null && _civRouteAt < _civRoute.Count ) { FollowCivRoute( dt, 1f, true ); return; }

		if ( ToRoad( dt, 1f, true ) ) return;
		if ( !RoadStep( dt, 1f, true ) ) Stand( dt );   // cornered at the hall's end: cower
	}

	/// <summary>Off the road (out of an alley door): head straight across to it. True while doing so.</summary>
	bool ToRoad( float dt, float pace, bool sprint )
	{
		var me = Me2;
		if ( Street.OnRoad( me ) ) return false;
		var target = Street.Point( Math.Clamp( Street.AngleOf( me ), Street.Lo, Street.Hi ), _lane );
		var dir = (target - me).Normal;
		Face( dir, dt, sprint ? 12f : 8f );
		if ( sprint ) WalkLocal( dir, dt, true );
		else Walk( dir * pace, dt );
		return true;
	}

	// ───────────────────────────── Routes ─────────────────────────────

	void FollowCivRoute( float dt, float pace, bool sprint )
	{
		var me = Me2;
		var to = _civRoute[_civRouteAt] - me;
		if ( to.Length < 28f || _sinceMoved > 2f )
		{
			_civRouteAt++;
			_sinceMoved = 0f;
			if ( _civRouteAt >= _civRoute.Count ) { Stand( dt ); return; }
			to = _civRoute[_civRouteAt] - me;
		}
		var dir = to.Normal;
		Face( dir, dt, sprint ? 12f : 8f );
		if ( sprint ) { WalkLocal( dir, dt, true ); var now = Me2; if ( (now - _lastPos).Length > 12f ) { _lastPos = now; _sinceMoved = 0f; } }
		else Walk( dir * pace, dt );
	}
}
