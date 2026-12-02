namespace SpaceBox;

/// <summary>
/// Input helpers. The editor only reads ProjectSettings/Input.config at startup, so newly added actions
/// don't exist until a restart. These fall back to the raw key so controls work either way;
/// rebinding still goes through the action once it exists.
/// </summary>
public static class InputActions
{
	public static bool Exists( string action ) => Input.ActionNames.Contains( action );
	public static bool Down( string action, string key ) => Exists( action ) ? Input.Down( action ) : Input.Keyboard.Down( key );
	public static bool Pressed( string action, string key ) => Exists( action ) ? Input.Pressed( action ) : Input.Keyboard.Pressed( key );

	/// <summary>-1..1 from two actions.</summary>
	public static float Axis( string negative, string positive ) => (Input.Down( positive ) ? 1f : 0f) - (Input.Down( negative ) ? 1f : 0f);
}
