namespace SpaceBox;

/// <summary>Short on-screen messages ("Inventory full - make room"). Shown by the player HUD.</summary>
public static class Toast
{
	public record Message( string Text, bool Warning, RealTimeSince Age );

	static readonly List<Message> _messages = new();
	public static int Version { get; private set; }

	public static void Show( string text, bool warning = false )
	{
		_messages.RemoveAll( m => m.Text == text );
		_messages.Add( new Message( text, warning, 0 ) );
		if ( _messages.Count > 4 ) _messages.RemoveAt( 0 );
		Version++;
	}

	public static void Warn( string text ) => Show( text, true );

	/// <summary>Current messages (expired ones are dropped).</summary>
	public static IReadOnlyList<Message> Current
	{
		get
		{
			if ( _messages.RemoveAll( m => m.Age > 3.5f ) > 0 ) Version++;
			return _messages;
		}
	}
}
