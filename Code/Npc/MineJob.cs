using System;

namespace SpaceBox;

/// <summary>
/// Miners: claim the nearest asteroid no other miner has claimed, fly to a standoff point inside mining
/// laser range, stop there (<see cref="AIPilot.Hold"/>) and keep fire group 1 (the Mining Laser) on the
/// rock. The Rock goes into the ship's <see cref="ShipCargo"/>. When the rock is mined out, on to the next.
///
/// With the hold full it stays where it is with the beam on: the hold is capped. That's where the A-life
/// "fly to the station and sell" step plugs in later (report <see cref="NpcJob.IsDone"/> when full).
///
/// Damaged (<see cref="Ship.Damaged"/>), it drops everything and <see cref="States.Fleeing"/>: full speed away from
/// the attacker for <see cref="FleeTime"/> seconds (it's unarmed), then goes back to its rock. A fleeing miner can't be
/// boarded (<see cref="Boardable.CanBoard"/> wants <see cref="States.Mining"/>).
/// </summary>
[Title( "Mine Job" ), Category( "SpaceBox/NPC" ), Icon( "hardware" )]
public class MineJob : NpcJob
{
	public enum States
	{
		/// <summary>No free asteroid found yet.</summary>
		Searching,
		/// <summary>Flying to the standoff point of the claimed asteroid.</summary>
		Travelling,
		/// <summary>Stopped at the asteroid with the beam on (also when the hold is full).</summary>
		Mining,
		/// <summary>Shot at: running from the attacker, then back to the rock.</summary>
		Fleeing,
	}

	/// <summary>Gap (units) between the asteroid's surface and the laser's muzzle while mining.</summary>
	[Property] public float StandoffGap { get; set; } = 700f;

	/// <summary>Cruise throttle (0..1) on the way to an asteroid.</summary>
	[Property, Range( 0.1f, 1f )] public float CruiseSpeed { get; set; } = 0.7f;

	/// <summary>Switch from flying to holding station within this distance of the standoff point.</summary>
	[Property] public float ArriveDistance { get; set; } = 500f;

	/// <summary>Leave asteroids this close to a player's home ship alone (the stranded start needs them).</summary>
	[Property] public float PlayerClearance { get; set; } = 5000f;

	/// <summary>Give up on an asteroid we can't reach in this many seconds and claim another.</summary>
	[Property] public float TravelTimeout { get; set; } = 90f;

	/// <summary>Seconds to run after the last hit.</summary>
	[Property] public float FleeTime { get; set; } = 20f;

	/// <summary>How far (units) to run from the attacker.</summary>
	[Property] public float FleeDistance { get; set; } = 15000f;

	public States State { get; private set; } = States.Searching;

	/// <summary>Seconds of fleeing left.</summary>
	public float FleeingFor => State == States.Fleeing ? MathF.Max( 0f, _fleeUntil ) : 0f;

	TimeUntil _fleeUntil;
	Vector3 _fleeTo;
	Ship _subscribed;

	/// <summary>The claimed asteroid. No other miner picks it while we hold the claim.</summary>
	public Mineable Target { get; private set; }

	/// <summary>Where we park to mine <see cref="Target"/>.</summary>
	public Vector3 StandoffPoint { get; private set; }

	/// <summary>The hold has no room left for the rock's yield (we sit capped).</summary>
	public bool HoldFull => Cargo.IsValid() && !Cargo.CanAdd( Target?.Yield ?? Items.Rock, 1 );

	public ShipCargo Cargo => GetComponent<ShipCargo>();

	TimeSince _sinceSearch = 999f;
	TimeSince _sinceClaim;

	protected override void Begin()
	{
		if ( State == States.Fleeing && _fleeUntil > 0f ) return;   // a restart mid-flight keeps running
		State = States.Searching;
		Target = null;
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		_subscribed = Ship;
		if ( _subscribed.IsValid() ) _subscribed.Damaged += OnShipDamaged;
	}

	protected override void OnDisabled()
	{
		if ( _subscribed.IsValid() ) _subscribed.Damaged -= OnShipDamaged;
		_subscribed = null;
		base.OnDisabled();
	}

	/// <summary>Hit: run directly away from whoever did it (or from the hit if we can't tell), and keep running for
	/// <see cref="FleeTime"/> after the last hit. The claimed rock is kept for afterwards.</summary>
	void OnShipDamaged( Ship ship, float amount, GameObject attacker )
	{
		if ( IsProxy || !Ship.IsValid() || attacker == GameObject ) return;
		var here = Ship.WorldPosition.WithZ( 0 );
		var from = attacker.IsValid() ? attacker.WorldPosition.WithZ( 0 ) : here - Ship.Forward * 100f;
		var away = here - from;
		if ( away.LengthSquared < 1f ) away = -Ship.Forward;
		_fleeTo = here + away.Normal * FleeDistance;
		_fleeUntil = FleeTime;
		if ( State != States.Fleeing )
		{
			State = States.Fleeing;
			Pilot?.HoldFire();
			Pilot?.GoTo( _fleeTo, 1f );
		}
	}

	/// <summary>Make it flee as if shot by <paramref name="attacker"/> (test hook).</summary>
	public void Scare( GameObject attacker ) => OnShipDamaged( Ship, 0f, attacker );

	/// <summary>Boarded (a player aboard, or the captain away from the helm): the job waits, keeping its rock.</summary>
	public bool Paused => GetComponent<Boardable>() is Boardable b && b.HoldsControls;

	protected override void Tick()
	{
		// Normally the pilot is switched off while boarded, so this doesn't even tick; belt and braces.
		if ( Paused ) { Pilot.HoldFire(); Pilot.Idle(); return; }

		if ( State == States.Fleeing )
		{
			if ( _fleeUntil > 0f )
			{
				Pilot.HoldFire();
				Pilot.GoTo( _fleeTo, 1f );
				return;
			}
			// Safe again: back to the claimed rock (re-plan the standoff from here), or look for another.
			State = States.Searching;
			if ( Target.IsValid() && !Target.IsDepleted ) Claim( Target );
		}

		if ( !Target.IsValid() || Target.IsDepleted )
		{
			Target = null;
			Pilot.HoldFire();
			State = States.Searching;
			Pilot.Idle();

			// Searching scans every asteroid: not every tick.
			if ( _sinceSearch < 1f ) return;
			_sinceSearch = 0f;
			Claim( FindAsteroid() );
			if ( Target is null ) return;
		}

		var rockPos = Target.WorldPosition.WithZ( 0 );
		var here = Ship.WorldPosition.WithZ( 0 );

		if ( State == States.Travelling )
		{
			Pilot.HoldFire();
			Pilot.GoTo( StandoffPoint, CruiseSpeed );
			if ( here.Distance( StandoffPoint ) < ArriveDistance ) State = States.Mining;
			else if ( _sinceClaim > TravelTimeout ) { Target = null; return; }
		}

		if ( State == States.Mining )
		{
			// Nose on the rock, beam on. A full hold changes nothing here: the beam stays on, nothing is added.
			var to = rockPos - StandoffPoint;
			Pilot.Hold( StandoffPoint, MathF.Atan2( to.y, to.x ).RadianToDegree() );
			Pilot.FireAt( rockPos );
		}
	}

	protected override void End()
	{
		Pilot?.HoldFire();
		Target = null;
	}

	void Claim( Mineable rock )
	{
		Target = rock;
		if ( rock is null ) return;

		// Park on the line from the rock to us, far enough out for the hull, close enough for the beam.
		var rockPos = rock.WorldPosition.WithZ( 0 );
		var from = (Ship.WorldPosition.WithZ( 0 ) - rockPos);
		var dir = from.LengthSquared > 1f ? from.Normal : Vector3.Forward;
		StandoffPoint = rockPos + dir * (RockRadius( rock ) + MuzzleOffset + StandoffGap);
		State = States.Travelling;
		_sinceClaim = 0f;
	}

	Mineable FindAsteroid()
	{
		var here = Ship.WorldPosition.WithZ( 0 );
		var claimed = Scene.GetAllComponents<MineJob>()
			.Where( j => j != this && j.Target.IsValid() )
			.Select( j => j.Target )
			.ToHashSet();
		var homes = Scene.GetAllComponents<PlayerPilot>()
			.Where( p => p.HomeShip.IsValid() )
			.Select( p => p.HomeShip.WorldPosition.WithZ( 0 ) )
			.ToList();

		return Scene.GetAllComponents<Mineable>()
			.Where( m => m.Active && !m.IsDepleted && !claimed.Contains( m ) )
			.Where( m => homes.All( h => h.Distance( m.WorldPosition.WithZ( 0 ) ) > PlayerClearance ) )
			.OrderBy( m => m.WorldPosition.WithZ( 0 ).Distance( here ) )
			.FirstOrDefault();
	}

	/// <summary>How far ahead of the ship's centre the mining laser sits.</summary>
	float MuzzleOffset
	{
		get
		{
			var laser = Ship.Weapons.OfType<MiningLaser>().FirstOrDefault()
				?? (Weapon)GetComponentsInChildren<Hardpoint>( true ).FirstOrDefault( h => h.Group == FireGroup.Primary )?.Weapon;
			if ( laser is null ) return Ship.Radius;
			return MathF.Max( 0f, (laser.WorldPosition - Ship.WorldPosition).WithZ( 0 ).Dot( Ship.Forward ) );
		}
	}

	static float RockRadius( Mineable rock )
	{
		var col = rock.GetComponent<SphereCollider>();
		return col.IsValid() ? col.Radius * rock.WorldScale.x : 200f * rock.WorldScale.x;
	}
}
