namespace SpaceBox;

/// <summary>
/// A pilot whose input is set from code (<see cref="Input"/>). Used by automated tests to fly ships
/// with exact, repeatable inputs - e.g. measuring acceleration, turn times or stopping distance.
/// Could later drive cutscenes, autopilots or replays.
/// </summary>
[Title( "Scripted Pilot" ), Category( "SpaceBox" ), Icon( "precision_manufacturing" )]
public class ScriptedPilot : ShipPilot
{
	/// <summary>Sent to the ship every physics tick until changed.</summary>
	public ShipInput Input { get; set; }

	public override ShipInput BuildInput( Ship ship ) => Input;
}
