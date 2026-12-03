using System;

namespace SpaceBox;

/// <summary>
/// Very simple AI so we can see ships being flown by something other than a keyboard.
/// It produces exactly the same <see cref="ShipInput"/> a player would, so every ship stat and
/// flight-model change applies to AI for free.
///
/// Every behaviour runs through <see cref="AvoidShips"/> last, which pushes the AI away from
/// anything it's about to hit - with extra room around player ships so they never get bullied.
/// </summary>
[Title( "AI Pilot" ), Category( "SpaceBox" ), Icon( "smart_toy" )]
public class AIPilot : ShipPilot
{
	public enum Behaviour
	{
		/// <summary>Strafe mode: keep the nose on the target and circle it at a distance.</summary>
		Orbit,
		/// <summary>Drive mode: steer with turn input to tail the target at a distance.</summary>
		Chase,
		/// <summary>Drive mode: cruise between random points.</summary>
		Wander,
	}

	[Property] public Behaviour Mode { get; set; } = Behaviour.Orbit;

	/// <summary>Who to follow. Empty = the local player's ship.</summary>
	[Property] public Ship Target { get; set; }

	[Property, ShowIf( nameof( Mode ), Behaviour.Orbit )] public float OrbitDistance { get; set; } = 2890f;
	[Property, ShowIf( nameof( Mode ), Behaviour.Orbit )] public float OrbitDirection { get; set; } = 1f;
	[Property, ShowIf( nameof( Mode ), Behaviour.Orbit ), Range( 0, 1 )] public float OrbitStrafe { get; set; } = 0.6f;
	[Property, ShowIf( nameof( Mode ), Behaviour.Chase )] public float ChaseDistance { get; set; } = 2625f;
	[Property, ShowIf( nameof( Mode ), Behaviour.Wander )] public float WanderRadius { get; set; } = 13125f;

	/// <summary>Beyond this, Orbit/Chase AI hit the afterburner to catch up.</summary>
	[Property] public float BoostDistance { get; set; } = 6560f;

	// ── Avoidance

	/// <summary>Keep at least this many combined radii away from other ships.</summary>
	[Property, Group( "Avoidance" )] public float AvoidRadiusScale { get; set; } = 2.5f;
	/// <summary>Extra personal space multiplier around ships flown by players.</summary>
	[Property, Group( "Avoidance" )] public float PlayerSpaceScale { get; set; } = 2f;
	/// <summary>How far ahead (seconds) to predict where ships are going.</summary>
	[Property, Group( "Avoidance" )] public float LookAheadTime { get; set; } = 0.8f;
	[Property, Group( "Avoidance" )] public float AvoidStrength { get; set; } = 2.5f;

	// ── Combat: "half aggro" - intermittent bursts from fire group 1, a bit wobbly, softened damage.
	// Enough on-screen action to feel alive without trying to kill you.

	[Property, Group( "Combat" )] public bool FireAtTarget { get; set; } = true;
	[Property, Group( "Combat" )] public float FireRange { get; set; } = 6825f;
	/// <summary>Only shoot when the target is within this many degrees of the nose.</summary>
	[Property, Group( "Combat" )] public float FireCone { get; set; } = 15f;
	[Property, Group( "Combat" )] public RangedFloat BurstLength { get; set; } = new( 0.4f, 1.0f );
	[Property, Group( "Combat" )] public RangedFloat BurstPause { get; set; } = new( 2f, 5f );
	/// <summary>How far (units) the AI's aim wanders off the target.</summary>
	[Property, Group( "Combat" )] public float AimError { get; set; } = 370f;
	/// <summary>Multiplier on this AI's weapon damage.</summary>
	[Property, Group( "Combat" ), Range( 0, 1 )] public float AggroDamageScale { get; set; } = 0.25f;

	public override float DamageScale => AggroDamageScale;

	TimeUntil _burstEnds;
	TimeUntil _nextBurst = 2f;
	float _wobbleSeed = Random.Shared.Float( 0f, 100f );

	Vector3 _wanderPoint;
	TimeSince _sinceWanderPick = 999f;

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
		ship.Mode = Mode == Behaviour.Orbit ? FlightMode.Strafe : FlightMode.Drive;
		ship.FlightAssist = true;
	}

	public override ShipInput BuildInput( Ship ship )
	{
		var target = Target.IsValid() ? Target : PlayerPilot.Local?.CurrentShip;

		if ( target.IsValid() && target.IsDead ) target = null;

		ShipInput input;
		if ( Mode == Behaviour.Wander || !target.IsValid() || target == ship )
			input = Wander( ship );
		else
			input = Mode == Behaviour.Orbit ? Orbit( ship, target ) : Chase( ship, target );

		if ( target.IsValid() && target != ship )
			Shoot( ship, target, ref input );

		return AvoidShips( ship, input );
	}

	/// <summary>Bursts of fire group 1 when the target is roughly in front and in range.</summary>
	void Shoot( Ship ship, Ship target, ref ShipInput input )
	{
		if ( !FireAtTarget ) return;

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

	ShipInput Orbit( Ship ship, Ship target )
	{
		var to = (target.WorldPosition - ship.WorldPosition).WithZ( 0 );
		float dist = to.Length;
		var dir = dist > 1f ? to / dist : ship.Forward;

		// PD on distance: error pulls in/out, closing speed damps it so we don't overshoot into them.
		float closing = (ship.Velocity - target.Velocity).Dot( dir );
		float throttle = (dist - OrbitDistance) / 1050f - closing / 1310f;

		return new ShipInput
		{
			AimPoint = target.WorldPosition,
			Throttle = throttle.Clamp( -1f, 1f ),
			Strafe = OrbitDirection.Clamp( -1f, 1f ) * OrbitStrafe,
			Boost = dist > BoostDistance,
		};
	}

	ShipInput Chase( Ship ship, Ship target )
	{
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
		return input;
	}

	ShipInput Wander( Ship ship )
	{
		if ( _sinceWanderPick > 15f || ship.WorldPosition.WithZ( 0 ).Distance( _wanderPoint ) < 1310f )
		{
			var r = Random.Shared;
			_wanderPoint = new Vector3( r.Float( -1f, 1f ), r.Float( -1f, 1f ), 0 ) * WanderRadius;
			_sinceWanderPick = 0f;
		}

		var input = SteerTowards( ship, _wanderPoint );
		input.Throttle *= 0.7f;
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
			if ( other == ship ) continue;

			float radius = (ship.Radius + other.Radius) * AvoidRadiusScale;
			if ( other.Pilot is PlayerPilot ) radius *= PlayerSpaceScale;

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

		// Avoidance overrides the behaviour along whichever axis it needs.
		input.Throttle = (input.Throttle + pushFwd).Clamp( -1f, 1f );
		input.Strafe = (input.Strafe + pushRight).Clamp( -1f, 1f );
		if ( pushFwd < 0f ) input.Boost = false;
		return input;
	}
}
