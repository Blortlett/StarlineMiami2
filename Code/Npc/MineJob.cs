using System;

namespace SpaceBox;

/// <summary>
/// Miners: claim the nearest asteroid no other miner has claimed, fly to a standoff point inside mining
/// laser range, stop there (<see cref="AIPilot.Hold"/>) and keep fire group 1 (the Mining Laser) on the
/// rock. The Rock goes into the ship's <see cref="ShipCargo"/>. When the rock is mined out, on to the next.
///
/// With the hold full it stays where it is with the beam on: the hold is capped. That's where the A-life
/// "fly to the station and sell" step plugs in later (report <see cref="NpcJob.IsDone"/> when full).
/// Fleeing when attacked comes in M6.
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

	public States State { get; private set; } = States.Searching;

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
		State = States.Searching;
		Target = null;
	}

	/// <summary>Boarded (a player aboard, or the captain away from the helm): the job waits, keeping its rock.</summary>
	public bool Paused => GetComponent<Boardable>() is Boardable b && b.HoldsControls;

	protected override void Tick()
	{
		// Normally the pilot is switched off while boarded, so this doesn't even tick; belt and braces.
		if ( Paused ) { Pilot.HoldFire(); Pilot.Idle(); return; }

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
