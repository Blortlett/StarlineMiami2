using System;

namespace SpaceBox;

/// <summary>
/// Police: circle the nearest <see cref="PoliceStation"/> at its patrol radius, with a slow wobble in and
/// out so two patrols don't fly the same track. Pursuit of Wanted players (Chase + Engage) comes later;
/// until then police never fire.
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

	public States State { get; private set; } = States.Patrol;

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

		// (M6: Wanted player inside PoliceRange → Pursuit: Chase + Engage; Wanted clears → back to Patrol.)
		State = States.Patrol;
		Pilot.Disengage();
		float radius = Station.PatrolRadius + MathF.Sin( Time.Now * 0.15f + _seed ) * Jitter;
		Pilot.OrbitPoint( Station.WorldPosition, radius, _direction, PatrolSpeed );
	}

	protected override void End() => Pilot?.Disengage();
}
