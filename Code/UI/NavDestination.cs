namespace SpaceBox;

/// <summary>
/// The waypoint the local player set on the station map (right click in <see cref="StationMap"/>). Client-only: nobody
/// else sees it. PlayerHud points an arrow at it while you're on foot in that station and clears it when you get there.
/// </summary>
public static class NavDestination
{
	/// <summary>The station (its interior) the waypoint is in; null = no waypoint.</summary>
	public static ShipInterior Interior { get; private set; }

	/// <summary>The waypoint, ship-local XY.</summary>
	public static Vector2 Point { get; private set; }

	/// <summary>Bumped on every change (for UI hashes).</summary>
	public static int Version { get; private set; }

	public static bool IsSet => Interior.IsValid();

	/// <summary>Close enough to count as there (units).</summary>
	public const float ArriveRadius = 140f;

	public static void Set( ShipInterior interior, Vector2 point )
	{
		Interior = interior;
		Point = point;
		Version++;
	}

	public static void Clear()
	{
		if ( Interior is null ) return;
		Interior = null;
		Version++;
	}

	/// <summary>The waypoint in world space, at the station's floor height, or null.</summary>
	public static Vector3? World => IsSet ? Interior.WorldTransform.PointToWorld( new Vector3( Point.x, Point.y, Interior.FloorHeight ) ) : null;
}
