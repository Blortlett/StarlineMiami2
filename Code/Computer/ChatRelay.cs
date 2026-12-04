using System;
using System.Text;

namespace SpaceBox;

/// <summary>A chat message: when (UTC unix milliseconds), who, what.</summary>
public sealed record ChatMessage( long Time, string Name, string Text )
{
	public DateTime LocalTime => DateTimeOffset.FromUnixTimeMilliseconds( Time ).LocalDateTime;
}

/// <summary>
/// The global chat room you reach from station computers. The host keeps the last hour of messages (older ones are
/// dropped) and hands the backlog to anyone who opens the chat app, so late joiners see it too. New messages go to
/// everyone as they're sent (<see cref="PlayerInventory.RequestChatSend"/>).
/// </summary>
public static class ChatRelay
{
	public const int MaxLength = 240;
	public static readonly TimeSpan Keep = TimeSpan.FromHours( 1 );
	public const string Channel = "#station";

	// ── Host: the log

	static readonly List<ChatMessage> _log = new();
	static readonly Dictionary<Guid, RealTimeSince> _lastSent = new();
	static Scene _hostScene;

	/// <summary>Host: the last hour of messages (a fresh log for a fresh game).</summary>
	public static List<ChatMessage> HostLog( Scene scene )
	{
		if ( _hostScene != scene ) { _log.Clear(); _lastSent.Clear(); _hostScene = scene; }
		long cutoff = Now - (long)Keep.TotalMilliseconds;
		_log.RemoveAll( m => m.Time < cutoff );
		return _log;
	}

	/// <summary>Host: add a message. Returns it, or null if refused (with why).</summary>
	public static ChatMessage Post( Scene scene, Guid who, string name, string text, out string why )
	{
		why = null;
		text = Clean( text );
		if ( text.Length == 0 ) return null;
		if ( _lastSent.TryGetValue( who, out var since ) && since < 0.6f ) { why = "Slow down"; return null; }
		var log = HostLog( scene );
		_lastSent[who] = 0;
		var msg = new ChatMessage( Now, string.IsNullOrWhiteSpace( name ) ? "anon" : name.Trim(), text );
		log.Add( msg );
		if ( log.Count > 2000 ) log.RemoveRange( 0, log.Count - 2000 );
		return msg;
	}

	static string Clean( string text )
	{
		var sb = new StringBuilder();
		foreach ( var ch in text ?? "" ) if ( !char.IsControl( ch ) ) sb.Append( ch );
		var s = sb.ToString().Trim();
		return s.Length > MaxLength ? s[..MaxLength] : s;
	}

	public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

	// ── Wire format: one string, messages split by \u001e, fields by \u001f

	public static string Encode( IEnumerable<ChatMessage> msgs ) =>
		string.Join( "\u001e", msgs.Select( m => $"{m.Time}\u001f{m.Name.Replace( "\u001f", "" ).Replace( "\u001e", "" )}\u001f{m.Text}" ) );

	public static List<ChatMessage> Decode( string s )
	{
		var list = new List<ChatMessage>();
		if ( string.IsNullOrEmpty( s ) ) return list;
		foreach ( var rec in s.Split( '\u001e' ) )
		{
			var f = rec.Split( '\u001f' );
			if ( f.Length == 3 && long.TryParse( f[0], out var t ) ) list.Add( new ChatMessage( t, f[1], f[2] ) );
		}
		return list;
	}

	// ── Client: what this machine has seen

	/// <summary>Messages this machine has, oldest first.</summary>
	public static List<ChatMessage> Messages { get; } = new();
	public static int Version { get; private set; }
	/// <summary>Messages that arrived since you last looked at the chat window.</summary>
	public static int Unread { get; set; }
	/// <summary>The chat window is open and in front, so new messages count as read.</summary>
	public static bool Watching { get; set; }
	/// <summary>The host's backlog has arrived (this game).</summary>
	public static bool HistoryLoaded { get; private set; }

	static Scene _clientScene;

	static void ClientCheckScene()
	{
		if ( _clientScene == Game.ActiveScene ) return;
		_clientScene = Game.ActiveScene;
		Messages.Clear();
		Unread = 0;
		HistoryLoaded = false;
		Version++;
	}

	/// <summary>The host's backlog arrived: replace what we had.</summary>
	public static void ReceiveHistory( List<ChatMessage> msgs )
	{
		ClientCheckScene();
		Messages.Clear();
		Messages.AddRange( msgs );
		HistoryLoaded = true;
		Version++;
	}

	public static void Receive( ChatMessage msg )
	{
		ClientCheckScene();
		Messages.Add( msg );
		if ( Messages.Count > 2000 ) Messages.RemoveRange( 0, Messages.Count - 2000 );
		if ( !Watching ) Unread++;
		Version++;
	}

	/// <summary>Drop messages over an hour old from the local view.</summary>
	public static void PruneLocal()
	{
		long cutoff = Now - (long)Keep.TotalMilliseconds;
		if ( Messages.RemoveAll( m => m.Time < cutoff ) > 0 ) Version++;
	}
}
