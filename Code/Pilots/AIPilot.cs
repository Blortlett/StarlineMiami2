using System;

namespace SpaceBox;

/// <summary>
/// Flies a ship for an NPC. It produces exactly the same <see cref="ShipInput"/> a player would, so every
/// ship stat and flight-model change applies to AI for free.
///
/// The pilot has no opinions: it flies whatever <see cref="Order"/> it was last given (by an
/// <see cref="NpcJob"/>), and only shoots while it has been told to <see cref="Engage"/> something.
/// Every order runs through <see cref="AvoidShips"/> last, which pushes the AI away from anything it's
/// about to hit - with extra room around player ships so they never get bullied.
/// </summary>
[Title( "AI Pilot" ), Category( "SpaceBox" ), Icon( "smart_toy" )]
public class AIPilot : ShipPilot
{
	public enum Order
	{
		/// <summary>Cruise control: brake to a stop and sit there.</summary>
		Idle,
		/// <summary>Drive to a point.</summary>
		GoTo,
		/// <summary>Stop at a point with the nose on a heading.</summary>
		Hold,
		/// <summary>Circle a point.</summary>
		OrbitPoint,
		/// <summary>Tail a ship.</summary>
		Chase,
	}

	/// <summary>Distance behind a chased ship to sit.</summary>
	[Property] public float ChaseDistance { get; set; } = 2625f;

	/// <summary>Beyond this, GoTo/Chase hit the afterburner to catch up.</summary>
	[Property] public float BoostDistance { get; set; } = 6560f;

	// ── Avoidance

	/// <summary>Keep at least this many combined radii away from other ships.</summary>
	[Property, Group( "Avoidance" )] public float AvoidRadiusScale { get; set; } = 2.5f;
	/// <summary>Extra personal space multiplier around ships flown by players.</summary>
	[Property, Group( "Avoidance" )] public float PlayerSpaceScale { get; set; } = 2f;
	/// <summary>How far ahead (seconds) to predict where ships are going.</summary>
	[Property, Group( "Avoidance" )] public float LookAheadTime { get; set; } = 0.8f;
	[Property, Group( "Avoidance" )] public float AvoidStrength { get; set; } = 2.5f;
	/// <summary>Clear space (units) to keep between our hull and an asteroid's surface.</summary>
	[Property, Group( "Avoidance" )] public float RockClearance { get; set; } = 350f;
	/// <summary>How far ahead (seconds of travel) to look for asteroids in our path.</summary>
	[Property, Group( "Avoidance" )] public float RockLookAhead { get; set; } = 1.5f;

	// ── Combat: only while engaged (police chasing a Wanted player). Intermittent bursts from fire group 1, a bit
	// wobbly, softened damage: a threat you can run from, not a death sentence. Tuned in M6; balance in M7.

	[Property, Group( "Combat" )] public float FireRange { get; set; } = 6825f;
	/// <summary>Only shoot when the target is within this many degrees of the nose.</summary>
	[Property, Group( "Combat" )] public float FireCone { get; set; } = 18f;
	[Property, Group( "Combat" )] public RangedFloat BurstLength { get; set; } = new( 0.5f, 1.2f );
	[Property, Group( "Combat" )] public RangedFloat BurstPause { get; set; } = new( 1.5f, 3.5f );
	/// <summary>How far (units) the AI's aim wanders off the target.</summary>
	[Property, Group( "Combat" )] public float AimError { get; set; } = 300f;
	/// <summary>Multiplier on this AI's weapon damage.</summary>
	[Property, Group( "Combat" ), Range( 0, 1 )] public float EngageDamageScale { get; set; } = 0.4f;

	public override float DamageScale => EngageDamageScale;

	// ── Current order (set through the methods below)

	public Order CurrentOrder { get; private set; } = Order.Idle;
	public Vector3 OrderPoint { get; private set; }
	public float OrderYaw { get; private set; }
	public float OrderRadius { get; private set; }
	/// <summary>+1 = counter-clockwise orbit, -1 = clockwise.</summary>
	public float OrderDirection { get; private set; } = 1f;
	/// <summary>0..1 throttle cap for GoTo / OrbitPoint (cruising, not racing).</summary>
	public float OrderSpeed { get; private set; } = 1f;
	public Ship OrderShip { get; private set; }

	/// <summary>What we're shooting at. Null = guns cold.</summary>
	public Ship EngageTarget { get; private set; }

	/// <summary>A point fire group 1 is held on (a miner's beam on its asteroid). Null = off.</summary>
	public Vector3? FirePoint { get; private set; }

	public void Idle() => SetOrder( Order.Idle );

	public void GoTo( Vector3 point, float speed = 1f )
	{
		SetOrder( Order.GoTo );
		OrderPoint = point.WithZ( 0 );
		OrderSpeed = speed.Clamp( 0.1f, 1f );
	}

	public void Hold( Vector3 point, float facingYaw )
	{
		SetOrder( Order.Hold );
		OrderPoint = point.WithZ( 0 );
		OrderYaw = facingYaw;
	}

	public void OrbitPoint( Vector3 centre, float radius, float direction = 1f, float speed = 0.7f )
	{
		SetOrder( Order.OrbitPoint );
		OrderPoint = centre.WithZ( 0 );
		OrderRadius = MathF.Max( 100f, radius );
		OrderDirection = direction >= 0f ? 1f : -1f;
		OrderSpeed = speed.Clamp( 0.1f, 1f );
	}

	public void Chase( Ship ship )
	{
		SetOrder( Order.Chase );
		OrderShip = ship;
	}

	/// <summary>Turn on burst fire at <paramref name="target"/> (null turns it off).</summary>
	public void Engage( Ship target ) => EngageTarget = target;
	public void Disengage() => EngageTarget = null;

	/// <summary>Hold fire group 1 down, aimed at <paramref name="point"/> (mining). Not combat: no bursts, no target.</summary>
	public void FireAt( Vector3 point ) => FirePoint = point;
	public void HoldFire() => FirePoint = null;

	/// <summary>Within <paramref name="tolerance"/> of the GoTo / Hold point.</summary>
	public bool Arrived( float tolerance = 1000f ) =>
		Ship.IsValid() && Ship.WorldPosition.WithZ( 0 ).Distance( OrderPoint ) < tolerance;

	void SetOrder( Order order )
	{
		CurrentOrder = order;
		if ( order != Order.Chase ) OrderShip = null;
		// Hold aims the nose at a heading while thrusters hold position: strafe mode. Everything else drives.
		if ( Ship.IsValid() ) Ship.Mode = order == Order.Hold ? FlightMode.Strafe : FlightMode.Drive;
	}

	TimeUntil _burstEnds;
	TimeUntil _nextBurst = 1f;
	readonly float _wobbleSeed = Random.Shared.Float( 0f, 100f );

	/// <summary>
	/// An AI always flies the ship it sits on. If that ship has no pilot (e.g. it was disabled before the
	/// AI's first start and only enabled later), take the controls.
	/// </summary>
	protected override void OnFixedUpdate()
	{
		if ( IsProxy || Ship.IsValid() ) return;
		if ( GetComponent<Ship>( true ) is Ship own && !own.Pilot.IsValid() ) Possess( own );
	}

	protected override void OnPossessed( Ship ship )
	{
		if ( !ship.IsValid() ) return;
		ship.Mode = CurrentOrder == Order.Hold ? FlightMode.Strafe : FlightMode.Drive;
		ship.FlightAssist = true;
		// NPCs don't carry fuel, and they're gone for good when destroyed (the spawner replaces them).
		if ( ship.GetComponent<ShipLoadout>() is ShipLoadout loadout ) loadout.InfiniteFuel = true;
		ship.RespawnAfterDeath = false;
	}

	public override ShipInput BuildInput( Ship ship )
	{
		if ( OrderShip.IsValid() && OrderShip.IsDead ) OrderShip = null;
		if ( EngageTarget.IsValid() && EngageTarget.IsDead ) EngageTarget = null;

		var input = CurrentOrder switch
		{
			Order.GoTo => FlyTo( ship, OrderPoint, OrderSpeed ),
			Order.Hold => HoldAt( ship, OrderPoint, OrderYaw ),
			Order.OrbitPoint => Circle( ship ),
			Order.Chase when OrderShip.IsValid() && OrderShip != ship => ChaseShip( ship, OrderShip ),
			_ => Brake( ship ),
		};

		if ( EngageTarget.IsValid() && EngageTarget != ship )
			Shoot( ship, EngageTarget, ref input );
		else if ( FirePoint is Vector3 p )
		{
			input.FirePrimary = true;
			input.AimPoint = p;
		}

		input = AvoidRocks( ship, input );
		return AvoidShips( ship, input );
	}

	/// <summary>Bursts of fire group 1 when the target is roughly in front and in range.</summary>
	void Shoot( Ship ship, Ship target, ref ShipInput input )
	{
		var to = (target.WorldPosition - ship.WorldPosition).WithZ( 0 );
		float dist = to.Length;
		float yawTo = MathF.Atan2( to.y, to.x ).RadianToDegree();
		float offNose = MathF.Abs( MathX.DeltaDegrees( ship.WorldRotation.Angles().yaw, yawTo ) );
		bool canShoot = dist < FireRange && offNose < FireCone;

		if ( _burstEnds <= 0f && _nextBurst <= 0f && canShoot )
		{
			var r = Random.Shared;
			float burst = r.Float( BurstLength.Min, BurstLength.Max );
			_burstEnds = burst;
			_nextBurst = burst + r.Float( BurstPause.Min, BurstPause.Max );
		}

		input.FirePrimary = canShoot && _burstEnds > 0f;

		// Wobbly aim: the guns' gimbal converges on this point, so the AI hits some shots and misses others.
		if ( input.FirePrimary )
		{
			float t = Time.Now * 1.7f + _wobbleSeed;
			var wobble = new Vector3( MathF.Sin( t ), MathF.Cos( t * 1.3f ), 0 ) * AimError;
			input.AimPoint = target.WorldPosition + target.Velocity * (dist / 13125f) + wobble;
		}
	}

	/// <summary>Idle: retro thrust against our motion until we're stopped.</summary>
	static ShipInput Brake( Ship ship )
	{
		float vF = ship.Velocity.Dot( ship.Forward );
		return new ShipInput { Throttle = MathF.Abs( vF ) < 20f ? 0f : (-vF / 300f).Clamp( -1f, 1f ) };
	}

	/// <summary>GoTo: steer at the point, slowing down for the last stretch so we stop near it.</summary>
	ShipInput FlyTo( Ship ship, Vector3 point, float speed )
	{
		var input = SteerTowards( ship, point );
		float dist = ship.WorldPosition.WithZ( 0 ).Distance( point );

		// Wanted speed falls off near the point; throttle is a P controller on forward speed.
		float wanted = MathF.Min( ship.MaxSpeed * speed, dist * 0.8f );
		float vF = ship.Velocity.Dot( ship.Forward );
		input.Throttle = MathF.Min( input.Throttle, ((wanted - vF) / 600f).Clamp( -1f, 1f ) );
		input.Boost = speed >= 1f && dist > BoostDistance && MathF.Abs( input.Turn ) < 0.3f;
		return input;
	}

	/// <summary>Hold: strafe-mode position hold - nose on the heading, thrusters pull us onto the point.</summary>
	static ShipInput HoldAt( Ship ship, Vector3 point, float yaw )
	{
		var to = (point - ship.WorldPosition).WithZ( 0 );
		var v = ship.Velocity;

		// PD per ship axis: distance error pulls, velocity damps.
		float throttle = to.Dot( ship.Forward ) / 400f - v.Dot( ship.Forward ) / 500f;
		float strafe = to.Dot( ship.Right ) / 400f - v.Dot( ship.Right ) / 500f;

		return new ShipInput
		{
			AimPoint = ship.WorldPosition + Rotation.FromYaw( yaw ).Forward * 2000f,
			Throttle = throttle.Clamp( -1f, 1f ),
			Strafe = strafe.Clamp( -1f, 1f ),
		};
	}

	/// <summary>OrbitPoint: chase a carrot a little ahead of us on the circle.</summary>
	ShipInput Circle( Ship ship )
	{
		var from = (ship.WorldPosition - OrderPoint).WithZ( 0 );
		float angle = from.LengthSquared > 1f ? MathF.Atan2( from.y, from.x ) : 0f;

		// Lead by ~a fifth of the circle, or by enough arc to give a sane turn on small circles.
		float lead = MathF.Max( 0.35f, 1500f / OrderRadius ) * OrderDirection;
		var carrot = OrderPoint + new Vector3( MathF.Cos( angle + lead ), MathF.Sin( angle + lead ), 0 ) * OrderRadius;

		return FlyTo( ship, carrot, OrderSpeed ) with { Boost = false };
	}

	ShipInput ChaseShip( Ship ship, Ship target )
	{
		// Engaged and in gun range: a gun run. Nose on the target (the guns only fire within FireCone of it) and
		// throttle to hold about ChaseDistance off, backing away if we're closer.
		float range = ship.WorldPosition.WithZ( 0 ).Distance( target.WorldPosition.WithZ( 0 ) );
		if ( target == EngageTarget && range < FireRange )
		{
			var run = SteerTowards( ship, target.WorldPosition + target.Velocity * 0.3f );
			var toTarget = (target.WorldPosition - ship.WorldPosition).WithZ( 0 ).Normal;
			float closingNow = (ship.Velocity - target.Velocity).Dot( toTarget );
			float wantClosing = ((range - ChaseDistance) * 0.8f).Clamp( -ship.MaxReverseSpeed, ship.MaxSpeed );
			run.Throttle = ((wantClosing - closingNow) / 600f).Clamp( -1f, 1f );
			run.Boost = false;
			run.AimPoint = target.WorldPosition;
			return run;
		}

		// Tail a point behind the target rather than the target itself.
		var targetDir = target.Velocity.Length > 260f ? target.Velocity.Normal : target.Forward;
		var tailPoint = target.WorldPosition - targetDir * ChaseDistance;

		var input = SteerTowards( ship, tailPoint );

		var to = (tailPoint - ship.WorldPosition).WithZ( 0 );
		float dist = to.Length;
		var dir = dist > 1f ? to / dist : ship.Forward;

		// Match speed with the tail point: approach fast when far, settle when close.
		float closing = (ship.Velocity - target.Velocity).Dot( dir );
		float wantedClosing = MathF.Min( dist * 1.2f, ship.MaxSpeed );
		float throttle = (wantedClosing - closing) / 790f;

		// Never accelerate toward the target itself when we're already near it.
		float targetDist = ship.WorldPosition.WithZ( 0 ).Distance( target.WorldPosition.WithZ( 0 ) );
		if ( targetDist < ChaseDistance * 0.6f ) throttle = MathF.Min( throttle, -0.3f );

		input.Throttle = MathF.Min( input.Throttle, throttle ).Clamp( -1f, 1f );
		input.Boost = dist > BoostDistance && MathF.Abs( input.Turn ) < 0.3f;

		// While chasing, the nose is what we'd shoot along: point the guns' gimbal at the target itself.
		input.AimPoint = target.WorldPosition;
		return input;
	}

	/// <summary>Drive-mode steering: turn input from heading error, ease off the throttle in tight turns.</summary>
	static ShipInput SteerTowards( Ship ship, Vector3 point )
	{
		var to = (point - ship.WorldPosition).WithZ( 0 );
		float targetYaw = MathF.Atan2( to.y, to.x ).RadianToDegree();
		float error = MathX.DeltaDegrees( ship.WorldRotation.Angles().yaw, targetYaw ); // + = target is to our left

		// P on heading error, D on current yaw rate so it doesn't oscillate.
		float turn = (-error / 25f) + (ship.YawRate / ship.MaxTurnRate) * 0.5f;

		return new ShipInput
		{
			Turn = turn.Clamp( -1f, 1f ),
			Throttle = MathF.Abs( error ) > 100f ? 0.3f : 1f,
			AimPoint = point,
		};
	}

	/// <summary>
	/// Steer around asteroids (every solid rock on the flight plane is a <see cref="Mineable"/> with a
	/// static sphere collider). Ships don't bounce off rocks, so without this an NPC flying into one stays
	/// pinned against it at full throttle forever.
	///
	/// Looks along our motion for <see cref="RockLookAhead"/> seconds (at least our own length). A rock whose
	/// clearance circle (its radius + ours + <see cref="RockClearance"/>) that path crosses pushes us sideways,
	/// off the line, and eases the throttle the closer it is; one we're already inside pushes straight out.
	/// The rock we're firing at (a miner's own asteroid) is left alone: its standoff point is outside the
	/// circle anyway, and it must never be pushed off it.
	/// </summary>
	ShipInput AvoidRocks( Ship ship, ShipInput input )
	{
		var pos = ship.WorldPosition.WithZ( 0 );
		var vel = ship.Velocity;
		var heading = vel.Length > 50f ? vel.Normal : ship.Forward.WithZ( 0 ).Normal;
		float reach = MathF.Max( vel.Length * RockLookAhead, ship.Radius * 2f );
		var end = pos + heading * reach;

		var push = Vector3.Zero;
		float brake = 0f;

		foreach ( var rock in Scene.GetAllComponents<Mineable>() )
		{
			if ( rock.IsDepleted ) continue;
			var col = rock.GetComponent<SphereCollider>();
			if ( !col.IsValid() || !col.Enabled ) continue;

			var centre = rock.WorldTransform.PointToWorld( col.Center ).WithZ( 0 );
			float rockR = col.Radius * rock.WorldScale.x;
			if ( FirePoint is Vector3 fp && fp.WithZ( 0 ).Distance( centre ) < rockR + 200f ) continue;

			float clear = rockR + ship.Radius + RockClearance;
			var toRock = centre - pos;
			if ( toRock.Length > reach + clear ) continue;   // nowhere near

			float distNow = toRock.Length;
			if ( distNow < clear )
			{
				// Inside the circle: straight out, harder the deeper we are.
				var outDir = distNow > 1f ? -toRock / distNow : -heading;
				float depth = 1f - distNow / clear;
				push += outDir * (0.5f + depth);
				if ( toRock.Dot( heading ) > 0f ) brake = MathF.Max( brake, depth );
				continue;
			}

			// Closest approach of our path to the rock's centre.
			float along = toRock.Dot( heading );
			if ( along <= 0f || along > reach ) continue;   // behind us, or beyond the look-ahead
			var closest = pos + heading * along;
			var off = (closest - centre).WithZ( 0 );
			float miss = off.Length;
			if ( miss >= clear ) continue;

			// Sideways, off the line: away from the rock's centre (dead centre: pass on our right).
			var side = miss > 1f ? off / miss : new Vector3( -heading.y, heading.x, 0 ) * -1f;
			float strength = (1f - miss / clear) * (1f - along / (reach + 1f) * 0.5f);
			push += side * strength;
			brake = MathF.Max( brake, strength * (1f - along / (reach + 1f)) );
		}

		if ( push.LengthSquared < 0.0001f && brake <= 0f ) return input;

		push *= AvoidStrength;
		float pushFwd = push.Dot( ship.Forward );
		float pushRight = push.Dot( ship.Right );

		input.Strafe = (input.Strafe + pushRight).Clamp( -1f, 1f );
		input.Throttle = (input.Throttle + pushFwd).Clamp( -1f, 1f );
		// Ease off when a rock is close ahead, but keep a little way on so the strafe can carry us round it.
		if ( brake > 0f ) input.Throttle = MathF.Min( input.Throttle, MathF.Max( 0.15f, 1f - brake * 1.5f ) );
		if ( brake > 0.2f ) input.Boost = false;
		return input;
	}

	/// <summary>
	/// Push away from any ship we're near (now, or in <see cref="LookAheadTime"/> seconds), using the
	/// same thrusters a player has: throttle and strafe. Works in both flight modes.
	/// </summary>
	ShipInput AvoidShips( Ship ship, ShipInput input )
	{
		var push = Vector3.Zero;
		var myPos = ship.WorldPosition.WithZ( 0 );
		var myFuture = myPos + ship.Velocity * LookAheadTime;

		foreach ( var other in Scene.GetAllComponents<Ship>() )
		{
			if ( other == ship || other.IsDead ) continue;

			// Stations are huge: a bubble scaled from their radius would push patrols miles out. Just clear the hull.
			float radius = other.IsStatic
				? other.Radius + ship.Radius * AvoidRadiusScale
				: (ship.Radius + other.Radius) * AvoidRadiusScale;
			// Extra room around players - except the one we're chasing down, or we'd never get within gun range.
			if ( other.Pilot is PlayerPilot && other != EngageTarget ) radius *= PlayerSpaceScale;

			var otherPos = other.WorldPosition.WithZ( 0 );
			var otherFuture = otherPos + other.Velocity * LookAheadTime;

			var now = myPos - otherPos;
			var later = myFuture - otherFuture;
			var away = later.Length < now.Length ? later : now;
			float dist = away.Length;
			if ( dist >= radius ) continue;

			if ( dist < 1f ) away = ship.Right; // dead overlap: pick a side
			float strength = 1f - dist / radius;
			push += away.Normal * strength * strength;
		}

		if ( push.LengthSquared < 0.0001f ) return input;

		push *= AvoidStrength;
		float pushFwd = push.Dot( ship.Forward );
		float pushRight = push.Dot( ship.Right );

		// Avoidance overrides the order along whichever axis it needs.
		input.Throttle = (input.Throttle + pushFwd).Clamp( -1f, 1f );
		input.Strafe = (input.Strafe + pushRight).Clamp( -1f, 1f );
		if ( pushFwd < 0f ) input.Boost = false;
		return input;
	}
}
