using System;

namespace SpaceBox;

/// <summary>
/// One warzone gang squad (<see cref="CivilianSpawner.WarGangHalls"/>): 3-5 members roaming the whole hall's road
/// together. The first one still standing leads (walks the road end to end, drifting between kerbs); the rest keep in a
/// loose file behind it. They shoot any player they see on sight. Squads never fight each other, or hurt each other's
/// members with strays.
/// </summary>
public sealed class WarSquad
{
	public string Name;
	public CivStreet Street;
	public readonly List<NpcCharacter> Members = new();

	/// <summary>Who the whole squad is after (null: patrolling).</summary>
	public PlayerCharacter Target;

	/// <summary>Since any member last saw <see cref="Target"/>.</summary>
	public TimeSince SinceSeen;

	/// <summary>Patrol direction along the road (+1 / -1) and the lane (radius) the leader is heading for.</summary>
	public int Dir = 1;
	public float Lane;
	public TimeUntil NextLane;

	public NpcCharacter Leader
	{
		get
		{
			Members.RemoveAll( m => !m.IsValid() );
			return Members.FirstOrDefault( m => !m.IsDead );
		}
	}

	public bool AnyAlive => Leader is not null;

	/// <summary>Everyone still standing goes for <paramref name="p"/>.</summary>
	public void Engage( PlayerCharacter p )
	{
		SinceSeen = 0f;
		if ( Target == p ) return;
		Target = p;
		Members.RemoveAll( m => !m.IsValid() );
		foreach ( var m in Members )
			if ( !m.IsDead ) m.WarEngage();
	}

	/// <summary>Done fighting: everyone retraces their steps to the road and the squad patrols on.</summary>
	public void CalmDown()
	{
		Target = null;
		Members.RemoveAll( m => !m.IsValid() );
		foreach ( var m in Members )
			if ( !m.IsDead ) m.WarCalm();
	}
}

/// <summary>
/// The warzone gang member's brain (see <see cref="WarSquad"/>). Works in ship-local 2D like the other brains.
///
/// | State  | What it does |
/// |--------|--------------|
/// | Patrol | The leader walks the hall's road end to end, pausing at the ends; the others keep a step behind it. Asleep
///            with no player near (like civilians). Any member that sees a player within <see cref="WarSight"/> (line of
///            sight; walls and ruins block it) → the whole squad fights. |
/// | Fight  | Guns: the captain's <c>Fight</c> (strafing bursts). Bats: a spot round the player and swing
///            (<see cref="MeleeApproach"/>). Out of sight they head the player's way, down the road if they're far along it.
///            Gives up when no member has seen the player for <see cref="WarGiveUp"/>, they leave the hall, die or go →
///            retrace steps and patrol again. |
/// Hurt by a player, its squad goes for them. Damage is scaled by <see cref="GangDamageScale"/>; never runs dry or
/// flees. Fair game (never a crime). Drops its weapon (+ rounds), <see cref="WarCashMin"/>-<see cref="WarCashMax"/> cash
/// and a bunch of drugs (see <see cref="WarGangDrops"/>).
/// </summary>
public partial class NpcCharacter
{
	/// <summary>The warzone squad it belongs to (null: not a warzone gang member).</summary>
	public WarSquad Squad { get; private set; }

	public bool IsWarGang => Squad is not null;

	/// <summary>Its squad is fighting someone.</summary>
	public bool IsWarFighting => Squad?.Target is not null;

	/// <summary>Spots players within this, in line of sight (units; ~30 m).</summary>
	[Property, Group( "Warzone Gang" )] public float WarSight { get; set; } = 1200f;

	/// <summary>Seconds with nobody in the squad seeing its target before they give up.</summary>
	[Property, Group( "Warzone Gang" )] public float WarGiveUp { get; set; } = 12f;

	[Property, Group( "Warzone Gang" )] public int WarCashMin { get; set; } = 60;
	[Property, Group( "Warzone Gang" )] public int WarCashMax { get; set; } = 80;

	bool _warReturning;
	TimeUntil _nextWarLook;
	int _squadSlot;                  // place in the file behind the leader (1, 2, ...)

	/// <summary>Turn this (freshly spawned) NPC into a member of <paramref name="squad"/>, carrying <paramref name="weapon"/>.</summary>
	public void MakeWarGang( WarSquad squad, ItemDefinition weapon )
	{
		Squad = squad;
		squad.Members.Add( this );
		Street = squad.Street;
		Weapon = weapon ?? Items.RustyPistol;
		var hold = Weapon.HoldType;
		bool rifle = hold == Sandbox.Citizen.CitizenAnimationHelper.HoldTypes.Rifle;
		bool shotgun = hold == Sandbox.Citizen.CitizenAnimationHelper.HoldTypes.Shotgun;
		Rounds = !Weapon.IsHandWeapon ? 0 : rifle ? 24 : shotgun ? 6 : 10;   // what it drops
		MaxHealth = DefaultMaxHealth;
		Health = MaxHealth;
		Tint = Color.White;
		Wear( Outfits.Gang, Random.Shared.Next() );
		GameObject.Name = $"Warzone Gang ({Weapon.DisplayName})";

		ShotInterval = rifle ? 0.13f : shotgun ? 1.0f : 0.45f;
		BurstShots = rifle ? new RangedFloat( 4f, 7f ) : shotgun ? new RangedFloat( 1f, 2f ) : new RangedFloat( 2f, 3f );
		BurstPause = rifle ? new RangedFloat( 1.0f, 1.8f ) : new RangedFloat( 0.8f, 1.6f );
		AimError = rifle ? 55f : 40f;
		ReactionTime = 0.6f;
		CaptainPace = 0.6f;

		_squadSlot = squad.Members.Count - 1;
		_civPace = 0.4f;
		_nextAwakeCheck = Random.Shared.Float( 0f, 1f );
		if ( squad.Target.IsValid() ) WarEngage();   // a replacement joining a fight
	}

	internal void WarEngage()
	{
		_warReturning = false;
		_awake = true;
		_civRoute = null;
		_burstLeft = 0;
		_nextBurst = ReactionTime;
		_lastPos = Me2;
		_sinceMoved = 0f;
		_crumbs.Clear();
		_crumbs.Add( Me2 );
	}

	internal void WarCalm()
	{
		MeleeDisengage();
		_warReturning = true;
		_civRoute = Enumerable.Reverse( _crumbs ).ToList();
		_civRouteAt = 0;
		_sinceMoved = 0f;
		_crumbs.Clear();
		_civWait = Random.Shared.Float( 1f, 3f );
	}

	void WarHurt( GameObject attacker )
	{
		if ( attacker?.GetComponent<PlayerCharacter>() is PlayerCharacter p && p.Ship == Ship ) Squad.Engage( p );
	}

	void WarUpdate( float dt )
	{
		var squad = Squad;
		if ( squad.Target is not null ) { WarFightUpdate( dt ); return; }

		if ( _nextAwakeCheck <= 0f )
		{
			_nextAwakeCheck = 1f;
			// The whole squad wakes and sleeps by its leader, so nobody's left frozen behind.
			var by = squad.Leader ?? this;
			_awake = _warReturning || CivilianSpawner.PlayerNear( Ship, by.WorldPosition );
		}
		if ( !_awake ) { Stand( dt ); return; }

		// Anyone in sight?
		if ( _nextWarLook <= 0f )
		{
			_nextWarLook = 0.25f;
			var me = Me2;
			var seen = Players.Select( p => (p, at: new Vector2( p.LocalPosition.x, p.LocalPosition.y )) )
				.Where( x => (x.at - me).Length <= WarSight && !Interior.ClipShot( me, x.at ).Hit )
				.OrderBy( x => (x.at - me).LengthSquared ).Select( x => x.p ).FirstOrDefault();
			if ( seen is not null ) { squad.Engage( seen ); return; }
		}

		if ( _warReturning )
		{
			if ( _civRoute is not null && _civRouteAt < _civRoute.Count ) { FollowCivRoute( dt, 0.6f, false ); return; }
			_warReturning = false;
		}

		var leader = squad.Leader;
		if ( leader == this ) LeadPatrol( dt );
		else if ( leader is not null ) FollowLeader( leader, dt );
	}

	/// <summary>The leader: down the road one way, a pause at the end, back the other. Drifts between lanes as it goes.</summary>
	void LeadPatrol( float dt )
	{
		var squad = Squad;
		var st = Street;
		if ( squad.Lane <= 0f || squad.NextLane <= 0f )
		{
			squad.Lane = Random.Shared.Float( st.RoadIn + 120f, st.RoadOut - 120f );
			squad.NextLane = Random.Shared.Float( 8f, 20f );
		}
		if ( _civWait > 0f ) { Stand( dt ); return; }

		var me = Me2;
		float a = st.AngleOf( me );
		if ( (squad.Dir > 0 && a >= st.Hi - 0.01f) || (squad.Dir < 0 && a <= st.Lo + 0.01f) )
		{
			squad.Dir = -squad.Dir;
			_civWait = Random.Shared.Float( 2f, 5f );
			Stand( dt );
			return;
		}
		var target = st.Point( Math.Clamp( a + squad.Dir * 220f / st.Center, st.Lo, st.Hi ), squad.Lane );
		var dir = (target - me).Normal;
		Face( dir, dt );
		Walk( dir * _civPace, dt );
	}

	/// <summary>In file behind the leader, alternating sides; far behind (a replacement, or after a fight) it runs down the road.</summary>
	void FollowLeader( NpcCharacter leader, float dt )
	{
		var st = Street;
		var squad = Squad;
		var me = Me2;
		var lp = leader.Me2;
		float la = st.AngleOf( lp );
		int row = (_squadSlot + 1) / 2;
		float side = _squadSlot % 2 == 1 ? 1f : -1f;
		float radius = Math.Clamp( lp.Length + side * 70f, st.RoadIn + 50f, st.RoadOut - 50f );
		var spot = st.Point( la - squad.Dir * (row * 90f) / st.Center, radius );
		var to = spot - me;

		float gap = (st.AngleOf( spot ) - st.AngleOf( me )) * st.Center;
		if ( MathF.Abs( gap ) > 350f )
		{
			// Well along the road: run down it (a straight line would cut through the house rows on the curve).
			float am = st.AngleOf( me );
			float step = MathF.Sign( gap ) * 300f / st.Center;
			var dir = (st.Point( am + step, Math.Clamp( me.Length, st.RoadIn + 60f, st.RoadOut - 60f ) ) - me).Normal;
			Face( dir, dt );
			Walk( dir * 0.9f, dt );
			return;
		}
		if ( to.Length < 25f )
		{
			Stand( dt );
			LocalRotation = Rotation.Slerp( LocalRotation, leader.LocalRotation, MathF.Min( 1f, dt * 4f ) );
			return;
		}
		Face( to.Normal, dt );
		Walk( to.Normal * (to.Length > 200f ? 0.9f : _civPace * 1.15f), dt );
	}

	void WarFightUpdate( float dt )
	{
		var squad = Squad;
		var t = squad.Target;
		var me = Me2;
		bool los = false;
		if ( t.IsValid() && t.Ship == Ship )
		{
			var them = new Vector2( t.LocalPosition.x, t.LocalPosition.y );
			los = (them - me).Length <= WarSight * 1.5f && !Interior.ClipShot( me, them ).Hit;
			if ( los ) squad.SinceSeen = 0f;
		}
		bool leftHall = t.IsValid() && Street is not null && OutsideHall( t );
		if ( !t.IsValid() || t.Health <= 0f || t.Ship != Ship || t.IsEva || !t.IsOnFoot || squad.SinceSeen > WarGiveUp || leftHall )
		{
			squad.CalmDown();
			return;
		}
		if ( _crumbs.Count == 0 || (me - _crumbs[^1]).LengthSquared > 60f * 60f ) { if ( _crumbs.Count < 400 ) _crumbs.Add( me ); }

		if ( !los && RunDownRoad( t, dt ) ) return;
		if ( Weapon is not null && Weapon.IsHandWeapon ) { Fight( t, dt ); return; }
		if ( los ) { MeleeApproach( t, dt ); return; }
		var to = new Vector2( t.LocalPosition.x, t.LocalPosition.y ) - me;
		var d = to.LengthSquared > 0.01f ? to.Normal : Vector2.Zero;
		var s = new Vector2( -d.y, d.x );
		Face( d, dt, 10f );
		Walk( d * 0.8f + s * _slideSign * 0.8f, dt );
		if ( _sinceMoved > 0.6f ) { _slideSign = -_slideSign; _sinceMoved = 0f; }
	}

	/// <summary>Past either end of the hall (out to a dock or spoke).</summary>
	bool OutsideHall( PlayerCharacter t )
	{
		float a = Street.AngleOf( new Vector2( t.LocalPosition.x, t.LocalPosition.y ) );
		return a < Street.Lo - 0.03f || a > Street.Hi + 0.03f;
	}

	/// <summary>What a warzone gang member drops besides its weapon: cash, and always some Alien Cloves, often Space
	/// Rocks, now and then Moon Juice.</summary>
	void WarGangDrops( List<ItemStack> drops )
	{
		int cash = Random.Shared.Next( WarCashMin, Math.Max( WarCashMin, WarCashMax ) + 1 );
		if ( cash > 0 && Items.Cash is not null ) drops.Add( new ItemStack( Items.Cash, cash ) );
		if ( Items.AlienCloves is not null ) drops.Add( new ItemStack( Items.AlienCloves, Random.Shared.Next( 4, 11 ) ) );
		if ( Items.SpaceRocks is not null && Random.Shared.Float() < 0.4f ) drops.Add( new ItemStack( Items.SpaceRocks, Random.Shared.Next( 2, 6 ) ) );
		if ( Items.MoonJuice is not null && Random.Shared.Float() < 0.1f ) drops.Add( new ItemStack( Items.MoonJuice, Random.Shared.Next( 1, 4 ) ) );
	}
}
