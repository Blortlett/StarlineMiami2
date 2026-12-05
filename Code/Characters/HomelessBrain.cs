using System;

namespace SpaceBox;

/// <summary>
/// The homeless: squatters in the slums' wrecked houses (<see cref="CivilianSpawner.HomelessHalls"/>). Dressed and
/// pottering about like any slum civilian (the Home role, in their ruin), but:
///  - each time a player walks into their house, each of them has its own <see cref="HomelessAggroChance"/> to turn on them;
///    hurting one makes it turn on you too;
///  - aggravated (<see cref="CivRole.Aggro"/>) it pulls out its baseball bat and chases you, swinging when in reach, until it
///    gets <see cref="HomelessLeash"/> from its house (or loses you), then puts the bat away and walks back home;
///  - it never flees, and dies dropping <see cref="HomelessCash"/> credits of cash (not its bat).
/// Hurting one that's after you isn't a crime (<see cref="Wanted.ReportCrime"/>); hurting a calm one is.
/// </summary>
public partial class NpcCharacter
{
	/// <summary>A homeless squatter (see above).</summary>
	public bool IsHomeless { get; private set; }

	/// <summary>Chasing someone with a bat (homeless): fair game, like a gang member.</summary>
	public bool IsAggressive => Civ == CivRole.Aggro;

	/// <summary>Chance, per player entering its house, that it turns on them.</summary>
	[Property, Group( "Homeless" )] public float HomelessAggroChance { get; set; } = 0.1f;

	/// <summary>How far from its house it will chase (units; ~15 m).</summary>
	[Property, Group( "Homeless" )] public float HomelessLeash { get; set; } = 590f;

	/// <summary>Credits of cash it drops when killed.</summary>
	[Property, Group( "Homeless" )] public int HomelessCash { get; set; } = 10;

	PlayerCharacter _aggroTarget;
	HashSet<PlayerCharacter> _inHouse;    // players inside the house as of the last look (each entry rolls once)
	TimeUntil _nextHouseLook;
	TimeUntil _aggroRepath;
	TimeUntil _unstickFor;
	Vector2 _unstickDir;
	bool _replan;
	readonly List<Vector2> _crumbs = new();   // where it's walked since it set off (aggro): retraced to get home

	void MakeHomeless( StationHouse house )
	{
		IsHomeless = true;
		Civ = CivRole.Home;
		HomeHouse = house;
		MaxHealth = 50f;
		Health = MaxHealth;
		_inHouse = new();
		GameObject.Name = "Homeless";
	}

	/// <summary>Awake: who's in the house? Anyone who's just come in gets a roll to set this one off.</summary>
	void WatchHouse()
	{
		if ( _nextHouseLook > 0f || !HomeHouse.IsValid() ) return;
		_nextHouseLook = 0.25f;
		_inHouse.RemoveWhere( p => !p.IsValid() );
		foreach ( var p in Players )
		{
			if ( !HouseLocks.IsInside( HomeHouse, p ) ) { _inHouse.Remove( p ); continue; }
			if ( _inHouse.Add( p ) && Civ == CivRole.Home && Random.Shared.Float() < HomelessAggroChance ) StartAggro( p );
		}
	}

	/// <summary>Turn on <paramref name="p"/>: bat out, give chase.</summary>
	void StartAggro( PlayerCharacter p )
	{
		Civ = CivRole.Aggro;
		_aggroTarget = p;
		_awake = true;
		Weapon = Items.BaseballBat;     // in the hand now (HeldWeapon): drawn, swung, synced to everyone
		_crumbs.Clear();
		_crumbs.Add( Me2 );
		_civRoute = null;
		_aggroRepath = 0f;
		_civWait = 0f;
	}

	/// <summary>Leashed, or lost them: bat away, stroll back into a room of the house.</summary>
	void GoHome()
	{
		Civ = CivRole.Home;
		_aggroTarget = null;
		Weapon = null;
		if ( !HomeHouse.IsValid() ) { Civ = CivRole.Walker; return; }
		var room = HomeHouse.RoomPoint( Random.Shared.Next( HomeHouse.Rooms.Count ) ) + new Vector2( Random.Shared.Float( -60f, 60f ), Random.Shared.Float( -60f, 60f ) );
		if ( _crumbs.Count > 0 && HomeHouse.RoomAt( _crumbs[0] ) != StationHouse.Outside )
		{
			// Back the way it came (that way is known to be walkable), then on to a room.
			_civRoute = Enumerable.Reverse( _crumbs ).ToList();
			var start = _crumbs[0];
			_civRoute.AddRange( HouseRouteFrom( start, room ) );
		}
		else _civRoute = HousePath( room );
		_crumbs.Clear();
		_civRouteAt = 0;
		_sinceMoved = 0f;
		_civWait = Random.Shared.Float( 4f, 10f );
	}

	void AggroUpdate( float dt )
	{
		var t = _aggroTarget;
		if ( !HomeHouse.IsValid() || !t.IsValid() || t.Health <= 0f || t.Ship != Ship || t.IsEva || !t.IsOnFoot
			|| DistanceFromHouse( Me2 ) > HomelessLeash )
		{
			GoHome();
			return;
		}

		var me = Me2;
		if ( _crumbs.Count == 0 || (me - _crumbs[^1]).LengthSquared > 60f * 60f ) { if ( _crumbs.Count < 400 ) _crumbs.Add( me ); }
		var them = new Vector2( t.LocalPosition.x, t.LocalPosition.y );
		var to = them - me;
		float dist = to.Length;
		bool los = !Interior.ClipSegment( me, them ).Hit;
		var bat = Weapon;
		float reach = (bat?.Range ?? 60f) + Radius + t.Radius - 6f;

		if ( los )
		{
			_civRoute = null;
			var dir = dist > 0.1f ? to / dist : Vector2.Zero;
			Face( dir, dt, 14f );
			// Close in, then keep swinging (FireHandWeapon spaces the swings by the bat's FireInterval).
			if ( dist > reach * 0.6f ) WalkLocal( dir, dt, true ); else Stand( dt );
			if ( dist <= reach && bat is not null ) FireHandWeapon( t.WorldPosition );
			return;
		}

		// No line of sight: through the house's doorways toward them.
		if ( _civRoute is null || _civRouteAt >= _civRoute.Count || _aggroRepath <= 0f )
		{
			_civRoute = HousePath( them );
			_civRouteAt = 0;
			_aggroRepath = 0.6f;
		}
		FollowCivRoute( dt, 1f, true );
	}

	/// <summary>Walking home with no pathfinding, it can wedge on a wrecked front's wall stubs and rubble: no progress for a
	/// moment → sidestep briefly, then plan again from wherever that left it. True while it's handling it.</summary>
	bool HomelessUnstick( float dt )
	{
		if ( _unstickFor > 0f )
		{
			Face( _unstickDir, dt );
			Walk( _unstickDir * 0.6f, dt );
			return true;
		}
		if ( _replan )
		{
			_replan = false;
			_civRoute = HousePath( _civRoute[^1] );
			_civRouteAt = 0;
			_sinceMoved = 0f;
			return false;
		}
		if ( _sinceMoved < 1.2f ) return false;
		var to = (_civRoute[_civRouteAt] - Me2).Normal;
		var side = new Vector2( -to.y, to.x ) * (Random.Shared.Next( 2 ) == 0 ? -1f : 1f);
		_unstickDir = (side - to * 0.5f).Normal;
		_unstickFor = Random.Shared.Float( 0.5f, 0.9f );
		_sinceMoved = 0f;
		_replan = true;
		return true;
	}

	/// <summary>Got hurt: turn on whoever did it (a player). Never runs.</summary>
	void HomelessHurt( GameObject attacker )
	{
		if ( Civ != CivRole.Aggro && attacker?.GetComponent<PlayerCharacter>() is PlayerCharacter p && p.Ship == Ship ) StartAggro( p );
	}

	/// <summary>0 inside the house, else how far from its nearest outside doorway (ship-local).</summary>
	float DistanceFromHouse( Vector2 p )
	{
		var h = HomeHouse;
		if ( h.RoomAt( p ) != StationHouse.Outside ) return 0f;
		float best = float.MaxValue;
		for ( int i = 0; i < h.Doors.Count; i++ )
			if ( h.IsOutsideDoor( i ) ) best = MathF.Min( best, (h.DoorPoint( i ) - p).Length );
		return best == float.MaxValue ? (h.Center2 - p).Length : best;
	}

	/// <summary>Waypoints to a ship-local point using the house's door graph: out through the doorways if we're inside,
	/// in through the nearest outside doorway if it's inside and we're not; straight there otherwise.</summary>
	List<Vector2> HousePath( Vector2 target )
	{
		var h = HomeHouse;
		var me = Me2;
		int from = h.RoomAt( me ), to = h.RoomAt( target );
		List<Vector2> path;
		if ( from == to ) path = new();
		else if ( from == StationHouse.Outside )
		{
			path = new();
			// The nearest outside doorway we can walk straight up to: a wreck's "outside doors" include holes into the
			// next-door house, which from the street are behind a wall.
			int d = -1; Vector2 approach = default;
			foreach ( var i in Enumerable.Range( 0, h.Doors.Count ).Where( h.IsOutsideDoor ).OrderBy( i => (h.DoorPoint( i ) - me).LengthSquared ) )
			{
				var p = DoorApproach( h, i, me );
				if ( d < 0 ) { d = i; approach = p; }      // fallback: the nearest
				if ( !Interior.ClipSegment( me, p ).Hit ) { d = i; approach = p; break; }
			}
			if ( d >= 0 )
			{
				int room = h.DoorRooms[2 * d] == StationHouse.Outside ? h.DoorRooms[2 * d + 1] : h.DoorRooms[2 * d];
				path.Add( approach );     // line up square to the doorway first, on our side of it
				path.Add( h.DoorPoint( d ) );
				path.AddRange( h.Route( room, to ) ?? new List<Vector2>() );
			}
		}
		else path = h.Route( from, to ) ?? new List<Vector2>();
		path.Add( target );
		return path;
	}

	/// <summary>Through the house from <paramref name="from"/> (inside it) to <paramref name="target"/>.</summary>
	List<Vector2> HouseRouteFrom( Vector2 from, Vector2 target )
	{
		var path = HomeHouse.Route( HomeHouse.RoomAt( from ), HomeHouse.RoomAt( target ) ) ?? new List<Vector2>();
		path.Add( target );
		return path;
	}

	/// <summary>A point 70 out from doorway <paramref name="door"/>, square to its wall, on <paramref name="side"/>'s side.</summary>
	static Vector2 DoorApproach( StationHouse h, int door, Vector2 side )
	{
		var d = h.DoorPoint( door );
		if ( door >= h.DoorAlong.Count ) return d;
		float a = h.DoorAlong[door].DegreeToRadian();
		var n = new Vector2( -MathF.Sin( a ), MathF.Cos( a ) );
		if ( Vector2.Dot( n, side - d ) < 0f ) n = -n;
		return d + n * 70f;
	}
}
