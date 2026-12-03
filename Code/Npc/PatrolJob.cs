using System;

namespace SpaceBox;

/// <summary>
/// Police: circle the nearest <see cref="PoliceStation"/> at its patrol radius, with a slow wobble in and
/// out so two patrols don't fly the same track.
///
/// When a <see cref="Wanted"/> player is inside the station's <see cref="PoliceStation.PoliceRange"/>, switch to
/// <see cref="States.Pursuit"/>: chase their ship and shoot (<see cref="AIPilot.Chase"/> + <see cref="AIPilot.Engage"/>).
/// Back to patrol when Wanted clears, or when they get <see cref="GiveUpRangeScale"/> × the range away. These are the
/// only NPCs that ever shoot the player.
/// </summary>
[Title( "Patrol Job" ), Category( "SpaceBox/NPC" ), Icon( "local_police" )]
public class PatrolJob : NpcJob
{
	public enum States { Patrol, Pursuit }

	/// <summary>The station to patrol. Empty = the nearest one.</summary>
	[Property] public PoliceStation Station { get; set; }

	/// <summary>How far (units) the patrol drifts in and out of the patrol radius.</summary>
	[Property] public float Jitter { get; set; } = 700f;

	/// <summary>Patrol throttle (0..1).</summary>
	[Property, Range( 0.1f, 1f )] public float PatrolSpeed { get; set; } = 0.6f;

	/// <summary>A pursuit is dropped once the player is this many PoliceRanges from the station (so the edge isn't a
	/// hard line you can hover on).</summary>
	[Property] public float GiveUpRangeScale { get; set; } = 1.3f;

	public States State { get; private set; } = States.Patrol;

	/// <summary>Whose Wanted we're chasing (null on patrol).</summary>
	public Wanted Suspect { get; private set; }

	float _seed, _direction;

	protected override void Begin()
	{
		_seed = Random.Shared.Float( 0f, 100f );
		_direction = Random.Shared.Float() < 0.5f ? -1f : 1f;
		State = States.Patrol;
	}

	protected override void Tick()
	{
		if ( !Station.IsValid() ) Station = PoliceStation.Nearest( Scene, WorldPosition );
		if ( !Station.IsValid() ) { Pilot.Idle(); return; }

		Suspect = FindSuspect();
		var target = Suspect?.PursuitTarget;
		if ( target.IsValid() )
		{
			State = States.Pursuit;
			if ( Pilot.CurrentOrder != AIPilot.Order.Chase || Pilot.OrderShip != target ) Pilot.Chase( target );
			Pilot.Engage( target );
			return;
		}

		State = States.Patrol;
		Suspect = null;
		Pilot.Disengage();
		float radius = Station.PatrolRadius + MathF.Sin( Time.Now * 0.15f + _seed ) * Jitter;
		Pilot.OrbitPoint( Station.WorldPosition, radius, _direction, PatrolSpeed );
	}

	protected override void End() => Pilot?.Disengage();

	/// <summary>A Wanted player inside police range (the one we're already after, if still valid; else the nearest).</summary>
	Wanted FindSuspect()
	{
		var centre = Station.WorldPosition.WithZ( 0 );
		Wanted best = null; float bestDist = float.MaxValue;
		foreach ( var w in Scene.GetAllComponents<Wanted>() )
		{
			if ( !w.IsWanted || w.PlayerPosition is not Vector3 at ) continue;
			float d = at.WithZ( 0 ).Distance( centre );
			// Keep chasing a bit past the range; only start inside it.
			float limit = Station.PoliceRange * (w == Suspect ? GiveUpRangeScale : 1f);
			if ( d > limit ) continue;
			if ( w == Suspect ) return w;
			if ( d < bestDist ) { bestDist = d; best = w; }
		}
		return best;
	}
}
