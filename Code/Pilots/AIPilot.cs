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

	[Property, ShowIf( nameof( Mode ), Behaviour.Orbit )] public float OrbitDistance { get; set; } = 1100f;
	[Property, ShowIf( nameof( Mode ), Behaviour.Orbit )] public float OrbitDirection { get; set; } = 1f;
	[Property, ShowIf( nameof( Mode ), Behaviour.Orbit ), Range( 0, 1 )] public float OrbitStrafe { get; set; } = 0.6f;
	[Property, ShowIf( nameof( Mode ), Behaviour.Chase )] public float ChaseDistance { get; set; } = 1000f;
	[Property, ShowIf( nameof( Mode ), Behaviour.Wander )] public float WanderRadius { get; set; } = 5000f;

	/// <summary>Beyond this, Orbit/Chase AI hit the afterburner to catch up.</summary>
	[Property] public float BoostDistance { get; set; } = 2500f;

	// ── Avoidance

	/// <summary>Keep at least this many combined radii away from other ships.</summary>
	[Property, Group( "Avoidance" )] public float AvoidRadiusScale { get; set; } = 2.5f;
	/// <summary>Extra personal space multiplier around ships flown by players.</summary>
	[Property, Group( "Avoidance" )] public float PlayerSpaceScale { get; set; } = 2f;
	/// <summary>How far ahead (seconds) to predict where ships are going.</summary>
	[Property, Group( "Avoidance" )] public float LookAheadTime { get; set; } = 0.8f;
	[Property, Group( "Avoidance" )] public float AvoidStrength { get; set; } = 2.5f;

	Vector3 _wanderPoint;
	TimeSince _sinceWanderPick = 999f;

	protected override void OnPossessed( Ship ship )
	{
		if ( !ship.IsValid() ) return;
		ship.Mode = Mode == Behaviour.Orbit ? FlightMode.Strafe : FlightMode.Drive;
		ship.FlightAssist = true;
	}

	public override ShipInput BuildInput( Ship ship )
	{
		var target = Target.IsValid() ? Target : PlayerPilot.Local?.Ship;

		ShipInput input;
		if ( Mode == Behaviour.Wander || !target.IsValid() || target == ship )
			input = Wander( ship );
		else
			input = Mode == Behaviour.Orbit ? Orbit( ship, target ) : Chase( ship, target );

		return AvoidShips( ship, input );
	}

	ShipInput Orbit( Ship ship, Ship target )
	{
		var to = (target.WorldPosition - ship.WorldPosition).WithZ( 0 );
		float dist = to.Length;
		var dir = dist > 1f ? to / dist : ship.Forward;

		// PD on distance: error pulls in/out, closing speed damps it so we don't overshoot into them.
		float closing = (ship.Velocity - target.Velocity).Dot( dir );
		float throttle = (dist - OrbitDistance) / 400f - closing / 500f;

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
		var targetDir = target.Velocity.Length > 100f ? target.Velocity.Normal : target.Forward;
		var tailPoint = target.WorldPosition - targetDir * ChaseDistance;

		var input = SteerTowards( ship, tailPoint );

		var to = (tailPoint - ship.WorldPosition).WithZ( 0 );
		float dist = to.Length;
		var dir = dist > 1f ? to / dist : ship.Forward;

		// Match speed with the tail point: approach fast when far, settle when close.
		float closing = (ship.Velocity - target.Velocity).Dot( dir );
		float wantedClosing = MathF.Min( dist * 1.2f, ship.MaxSpeed );
		float throttle = (wantedClosing - closing) / 300f;

		// Never accelerate toward the target itself when we're already near it.
		float targetDist = ship.WorldPosition.WithZ( 0 ).Distance( target.WorldPosition.WithZ( 0 ) );
		if ( targetDist < ChaseDistance * 0.6f ) throttle = MathF.Min( throttle, -0.3f );

		input.Throttle = MathF.Min( input.Throttle, throttle ).Clamp( -1f, 1f );
		input.Boost = dist > BoostDistance && MathF.Abs( input.Turn ) < 0.3f;
		return input;
	}

	ShipInput Wander( Ship ship )
	{
		if ( _sinceWanderPick > 15f || ship.WorldPosition.WithZ( 0 ).Distance( _wanderPoint ) < 500f )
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
