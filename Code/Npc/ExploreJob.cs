using System;

namespace SpaceBox;

/// <summary>
/// Explorers: cruise between far-apart waypoints across the sector, now and then passing the station.
/// Each leg is the job; reaching the waypoint reports done (so a routine could chain something after it),
/// and on its own the job just picks the next one.
/// </summary>
[Title( "Explore Job" ), Category( "SpaceBox/NPC" ), Icon( "explore" )]
public class ExploreJob : NpcJob
{
	/// <summary>Waypoints are picked within this distance of the world origin. 0 = the asteroid field's radius.</summary>
	[Property] public float SectorRadius { get; set; } = 0f;

	/// <summary>Chance that a leg goes past a station instead of to a random point.</summary>
	[Property, Range( 0, 1 )] public float StationVisitChance { get; set; } = 0.25f;

	/// <summary>Cruise throttle (0..1).</summary>
	[Property, Range( 0.1f, 1f )] public float CruiseSpeed { get; set; } = 0.8f;

	/// <summary>A waypoint counts as reached within this distance.</summary>
	[Property] public float ArriveDistance { get; set; } = 1500f;

	/// <summary>Give up on a leg after this many seconds (blocked, circling) and pick another.</summary>
	[Property] public float LegTimeout { get; set; } = 90f;

	public Vector3 Waypoint { get; private set; }

	TimeSince _sinceLeg;

	float Radius
	{
		get
		{
			if ( SectorRadius > 0f ) return SectorRadius;
			var af = AsteroidField.Nearest( Scene, WorldPosition );
			return af.IsValid() ? af.Radius : 30000f;
		}
	}

	protected override void Begin()
	{
		Waypoint = PickWaypoint();
		_sinceLeg = 0f;
	}

	protected override void Tick()
	{
		Pilot.GoTo( Waypoint, CruiseSpeed );
		if ( Pilot.Arrived( ArriveDistance ) || _sinceLeg > LegTimeout ) IsDone = true;
	}

	Vector3 PickWaypoint()
	{
		var r = Random.Shared;
		var here = WorldPosition.WithZ( 0 );

		var centre = SectorStreamer.CentreAt( here );
		if ( r.Float() < StationVisitChance && Scene.GetAllComponents<PoliceStation>().Where( s => SectorStreamer.CentreAt( s.WorldPosition ) == centre )
			.OrderBy( _ => r.Next() ).FirstOrDefault() is PoliceStation st )
		{
			// Fly past it, outside its patrol ring.
			var side = Rotation.FromYaw( r.Float( 0f, 360f ) ).Forward;
			return (st.WorldPosition + side * (st.PatrolRadius + 2500f)).WithZ( 0 );
		}

		// A far point: at least a third of the sector away from where we are.
		Vector3 best = here;
		for ( int i = 0; i < 8; i++ )
		{
			var p = centre + Rotation.FromYaw( r.Float( 0f, 360f ) ).Forward * r.Float( 0.3f, 1.1f ) * Radius;
			best = p;
			if ( p.Distance( here ) > Radius * 0.66f ) break;
		}
		return best.WithZ( 0 );
	}
}
