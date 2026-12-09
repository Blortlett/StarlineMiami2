namespace SpaceBox;

/// <summary>
/// Input helpers. The editor only reads ProjectSettings/Input.config at startup, so newly added actions
/// don't exist until a restart. These fall back to the raw key so controls work either way;
/// rebinding still goes through the action once it exists.
/// </summary>
public static class InputActions
{
	// Input.ActionNames is a fresh enumeration each read (it allocated on every key check, several times a frame); the
	// action list only changes on an editor restart, so look it up in a set.
	static HashSet<string> _names;
	public static bool Exists( string action )
	{
		if ( _names is null || _names.Count == 0 ) _names = new HashSet<string>( Input.ActionNames );
		return _names.Contains( action );
	}
	public static bool Down( string action, string key ) => Exists( action ) ? Input.Down( action ) : Input.Keyboard.Down( key );
	public static bool Pressed( string action, string key ) => Exists( action ) ? Input.Pressed( action ) : Input.Keyboard.Pressed( key );

	/// <summary>-1..1 from two actions.</summary>
	public static float Axis( string negative, string positive ) => (Input.Down( positive ) ? 1f : 0f) - (Input.Down( negative ) ? 1f : 0f);
}
