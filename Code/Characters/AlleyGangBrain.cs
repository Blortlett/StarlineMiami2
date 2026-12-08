using System;

namespace SpaceBox;

/// <summary>
/// One alley's gang (<see cref="CivilianSpawner.GangHalls"/>): 4-5 members hanging about together. They mind their own
/// business - nobody gets attacked on sight - but hurt one and the whole crew (this alley's only) turns on you at once.
/// </summary>
public sealed class AlleyCrew
{
	public string Name;
	/// <summary>Middle of the alley (ship-local), where they hang about.</summary>
	public Vector2 Center;
	public readonly List<NpcCharacter> Members = new();

	/// <summary>Everyone still standing goes for <paramref name="p"/>.</summary>
	public void Aggro( PlayerCharacter p )
	{
		Members.RemoveAll( m => !m.IsValid() );
		foreach ( var m in Members )
			if ( !m.IsDead ) m.CrewFight( p );
	}
}

/// <summary>
/// The alley gang member's brain (see <see cref="AlleyCrew"/>). Works in ship-local 2D like the other brains.
///
/// | State | What it does |
/// |-------|--------------|
/// | Hang  | Stands at its spot in the alley facing the group, now and then turning or shuffling a step. Asleep with no
///           player near (like civilians). |
/// | Fight | The crew was attacked: bat members take a spot round the player and swing (<see cref="MeleeApproach"/>); the pistol member strafes and fires bursts
///           (the captain's <c>Fight</c>). Once it or the player is past <see cref="CrewLeash"/> from the alley, it hasn't
///           seen them for <see cref="GiveUpTime"/>, or they're dead or gone → retraces its steps back to its spot and
///           hangs out again. |
/// Damage is scaled by <see cref="GangDamageScale"/> like the quest gangs; they never run dry and never flee, and drop
/// their weapon (and the pistol's rounds) when killed. Hurting a calm one is a crime; one that's fighting is fair game.
/// </summary>
public partial class NpcCharacter
{
	/// <summary>The alley gang it belongs to (null: not an alley gang member).</summary>
	public AlleyCrew Crew { get; private set; }

	public bool IsCrew => Crew is not null;

	/// <summary>Fighting with its crew (fair game, like <see cref="IsAggressive"/>).</summary>
	public bool IsCrewFighting => Crew is not null && _crewTarget is not null;

	/// <summary>Black market kind (<see cref="BlackMarket.Weapons"/> / <see cref="BlackMarket.Drugs"/>) if this crew member
	/// deals, else empty. Synced so every machine adds its own <see cref="BlackMarketDealer"/>.</summary>
	[Sync( SyncFlags.FromHost )] public string NetDealer { get; set; }

	/// <summary>Its crew is fighting (the dealer won't trade). Synced for the clients' Use prompt.</summary>
	[Sync( SyncFlags.FromHost )] public bool NetCrewFighting { get; set; }

	BlackMarketDealer _dealer;

	/// <summary>Every machine: give a dealer its (local, unnetworked) shop counter.</summary>
	void UpdateDealer()
	{
		if ( string.IsNullOrEmpty( NetDealer ) || _dealer.IsValid() ) return;
		_dealer = GetComponent<BlackMarketDealer>() ?? Components.Create<BlackMarketDealer>();
	}

	/// <summary>How far from its alley it will chase (units; ~30 m).</summary>
	[Property, Group( "Alley Gang" )] public float CrewLeash { get; set; } = 1200f;

	PlayerCharacter _crewTarget;
	Vector2 _crewSpot;
	bool _crewReturning;

	/// <summary>Turn this (freshly spawned) NPC into a member of <paramref name="crew"/>, hanging out at <paramref name="spot"/>.</summary>
	public void MakeAlleyGang( AlleyCrew crew, Vector2 spot, ItemDefinition weapon, CivStreet street, string dealer = null )
	{
		Crew = crew;
		NetDealer = dealer;
		crew.Members.Add( this );
		Street = street;
		_crewSpot = spot;
		Weapon = weapon ?? Items.BaseballBat;
		bool gun = Weapon.IsHandWeapon;
		Rounds = gun ? 8 : 0;             // what it drops
		MaxHealth = DefaultMaxHealth;
		Health = MaxHealth;
		GameObject.Name = !string.IsNullOrEmpty( dealer ) ? $"Alley Gang (Dealer, {dealer})" : gun ? "Alley Gang (Pistol)" : "Alley Gang (Bat)";
		Tint = Color.White;
		Wear( Outfits.Gang, Random.Shared.Next() );

		// The pistol's fight is the captain's (strafing bursts), tuned like a quest gang's pistol.
		ShotInterval = 0.45f;
		BurstShots = new RangedFloat( 2f, 3f );
		BurstPause = new RangedFloat( 0.8f, 1.6f );
		AimError = 40f;
		ReactionTime = 0.5f;
		CaptainPace = 0.6f;

		FaceGroup();
		_civWait = Random.Shared.Float( 2f, 8f );
		_nextAwakeCheck = Random.Shared.Float( 0f, 1f );
	}

	/// <summary>The crew turns on <paramref name="p"/> (see <see cref="AlleyCrew.Aggro"/>).</summary>
	internal void CrewFight( PlayerCharacter p )
	{
		if ( _crewTarget == p ) return;
		bool fresh = _crewTarget is null;
		_crewTarget = p;
		_crewReturning = false;
		_awake = true;
		_civRoute = null;
		_burstLeft = 0;
		_nextBurst = ReactionTime;
		_lastPos = Me2;
		_sinceMoved = 0f;
		_sinceSeen = 0f;
		if ( fresh ) { _crumbs.Clear(); _crumbs.Add( Me2 ); }
	}

	/// <summary>Hurt by a player: the whole crew goes for them.</summary>
	void CrewHurt( GameObject attacker )
	{
		if ( attacker?.GetComponent<PlayerCharacter>() is PlayerCharacter p && p.Ship == Ship ) Crew.Aggro( p );
	}

	void CrewUpdate( float dt )
	{
		NetCrewFighting = Crew.Members.Any( m => m.IsValid() && m._crewTarget is not null );
		if ( _crewTarget is not null ) { CrewFightUpdate( dt ); return; }

		// Hanging out: asleep with nobody around, checked about once a second.
		if ( _nextAwakeCheck <= 0f )
		{
			_nextAwakeCheck = 1f;
			_awake = _crewReturning || CivilianSpawner.PlayerNear( Ship, WorldPosition );
		}
		if ( !_awake ) { Stand( dt ); return; }

		if ( _crewReturning )
		{
			if ( _civRoute is not null && _civRouteAt < _civRoute.Count ) { FollowCivRoute( dt, 0.45f, false ); return; }
			_crewReturning = false;
			FaceGroup();
		}

		Stand( dt );
		if ( _civWait > 0f ) return;
		_civWait = Random.Shared.Float( 3f, 9f );
		if ( Random.Shared.Float() < 0.25f && (Me2 - _crewSpot).Length < 80f )
		{
			// Shuffle a step.
			_civRoute = new List<Vector2> { _crewSpot + new Vector2( Random.Shared.Float( -40f, 40f ), Random.Shared.Float( -40f, 40f ) ) };
			_civRouteAt = 0;
			_crewReturning = true;
			return;
		}
		// Look at the group (or off somewhere for a bit).
		var toGroup = Crew.Center - Me2;
		var yaw = MathF.Atan2( toGroup.y, toGroup.x ).RadianToDegree() + Random.Shared.Float( -60f, 60f );
		LocalRotation = Rotation.FromYaw( yaw );
	}

	void FaceGroup()
	{
		var toGroup = Crew.Center - Me2;
		if ( toGroup.LengthSquared < 1f ) toGroup = new Vector2( 1, 0 );
		LocalRotation = Rotation.FromYaw( MathF.Atan2( toGroup.y, toGroup.x ).RadianToDegree() + Random.Shared.Float( -25f, 25f ) );
	}

	void CrewFightUpdate( float dt )
	{
		var t = _crewTarget;
		var me = Me2;
		var them = new Vector2( t.IsValid() ? t.LocalPosition.x : 0f, t.IsValid() ? t.LocalPosition.y : 0f );
		bool los = t.IsValid() && !Interior.ClipSegment( me, them ).Hit;
		if ( los ) _sinceSeen = 0f;
		if ( !t.IsValid() || t.Health <= 0f || t.Ship != Ship || t.IsEva || !t.IsOnFoot || _sinceSeen > GiveUpTime
			|| (me - Crew.Center).Length > CrewLeash || (them - Crew.Center).Length > CrewLeash )
		{
			CrewCalmDown();
			return;
		}
		if ( _crumbs.Count == 0 || (me - _crumbs[^1]).LengthSquared > 60f * 60f ) { if ( _crumbs.Count < 400 ) _crumbs.Add( me ); }

		if ( Weapon is not null && Weapon.IsHandWeapon ) { Fight( t, dt ); return; }   // the pistol: strafe and shoot

		// Bats: take a spot round them and swing (or wait for one).
		if ( los ) { MeleeApproach( t, dt ); return; }
		// No line of sight: head their way, sliding along whatever's in between (the captain's trick).
		var to = them - me;
		var dir = to.LengthSquared > 0.01f ? to.Normal : Vector2.Zero;
		var side = new Vector2( -dir.y, dir.x );
		Face( dir, dt, 10f );
		Walk( dir * 0.8f + side * _slideSign * 0.8f, dt );
		if ( _sinceMoved > 0.6f ) { _slideSign = -_slideSign; _sinceMoved = 0f; }
	}

	/// <summary>Done fighting: back the way it came to its spot.</summary>
	void CrewCalmDown()
	{
		_crewTarget = null;
		MeleeDisengage();
		_crewReturning = true;
		_civRoute = Enumerable.Reverse( _crumbs ).ToList();
		_civRoute.Add( _crewSpot );
		_civRouteAt = 0;
		_sinceMoved = 0f;
		_crumbs.Clear();
		_civWait = Random.Shared.Float( 2f, 6f );
	}
}
