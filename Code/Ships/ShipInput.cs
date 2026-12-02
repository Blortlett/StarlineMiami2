namespace SpaceBox;

/// <summary>
/// How the ship's heading is controlled.
/// </summary>
public enum FlightMode
{
	/// <summary>The ship turns itself to face <see cref="ShipInput.AimPoint"/>. A/D strafe.</summary>
	Strafe,

	/// <summary>A/D yaw the ship. Q/E strafe.</summary>
	Drive,
}

/// <summary>
/// One tick of intent from whoever is flying a ship (a player, an AI, a replay...).
/// Pilots fill this in; <see cref="Ship"/> turns it into physics. Keeping this a plain
/// struct makes it trivial to send over the network or record later.
/// </summary>
public struct ShipInput
{
	/// <summary>+1 full forward thrust, -1 full reverse.</summary>
	public float Throttle;

	/// <summary>+1 strafe right, -1 strafe left (relative to the ship's heading).</summary>
	public float Strafe;

	/// <summary>+1 turn right, -1 turn left. Only used in <see cref="FlightMode.Drive"/>.</summary>
	public float Turn;

	/// <summary>World point to face. Only used in <see cref="FlightMode.Strafe"/>.</summary>
	public Vector3? AimPoint;

	/// <summary>Afterburner held.</summary>
	public bool Boost;

	/// <summary>Fire group 1 (left click) held.</summary>
	public bool FirePrimary;

	/// <summary>Fire group 2 (right click) held.</summary>
	public bool FireSecondary;

	public static ShipInput None => default;
}
