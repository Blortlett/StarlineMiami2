using System;

namespace SpaceBox;

/// <summary>The apps a computer can open.</summary>
public static class ComputerApps
{
	public sealed record Info( string Id, string Title, string Icon, float Width, float Height );

	public static readonly Info Terminal = new( "terminal", "Terminal", "terminal", 760, 460 );
	public static readonly Info Chat = new( "chat", "Station Relay Chat", "forum", 820, 520 );
	/// <summary>The system map: pick the ship's jump destination (ship computers only).</summary>
	public static readonly Info Starmap = new( "starmap", "Starmap", "public", 760, 800 );
	/// <summary>A station's mission board, the same as the mission broker's (ship computers: while docked).</summary>
	public static readonly Info Missions = new( "missions", "Missions", "assignment", 940, 600 );

	/// <summary>A house computer's door locks, on a holographic floor plan of the house (<see cref="HomeSecurityApp"/>).</summary>
	public static readonly Info HomeSecurity = new( "homesec", "Home Security", "shield", 900, 600 );

	public static readonly Info[] All = { Terminal, Chat, Starmap, Missions, HomeSecurity };

	/// <summary>Programs with one window: opening them again brings that window forward.</summary>
	public static bool SingleWindow( Info app ) => app == Chat || app == Starmap || app == Missions || app == HomeSecurity;

	public static Info Get( string id ) => All.FirstOrDefault( a => a.Id == id );
}

/// <summary>One terminal window's scrollback and prompt (client side; the host has its <see cref="ShellSession"/>).</summary>
public sealed class TerminalState
{
	public const int MaxLines = 400;

	public int Session { get; init; }
	public List<string> Lines { get; } = new();
	/// <summary>The folder as the prompt shows it.</summary>
	public string Cwd { get; set; } = "~";
	/// <summary>A command is on its way to the host.</summary>
	public bool Waiting { get; set; }
	public int Version { get; set; }

	public void Print( string text )
	{
		foreach ( var line in (text ?? "").Split( '\n' ) ) Lines.Add( line );
		if ( Lines.Count > MaxLines ) Lines.RemoveRange( 0, Lines.Count - MaxLines );
		Version++;
	}
}

/// <summary>A window on the desktop.</summary>
public sealed class DesktopWindow
{
	public int Id { get; init; }
	public ComputerApps.Info App { get; init; }
	public float X { get; set; }
	public float Y { get; set; }
	public float W { get; set; }
	public float H { get; set; }
	public bool Minimized { get; set; }
	public bool Maximized { get; set; }
	public int Z { get; set; }
	/// <summary>The terminal in this window (terminal windows only).</summary>
	public TerminalState Terminal { get; init; }
}

/// <summary>
/// The local player's desktop on one <see cref="Computer"/>: open windows, which is in front, and terminal
/// scrollback. Lives on the player's own machine; commands go to the host and come back through <see cref="ReceiveShell"/>.
/// </summary>
public sealed class ComputerDesktop
{
	public Computer Computer { get; }
	public List<DesktopWindow> Windows { get; } = new();
	public int Version { get; private set; }

	int _nextId = 1, _topZ = 1;

	public ComputerDesktop( Computer computer ) => Computer = computer;

	/// <summary>The window in front (not minimised), if any.</summary>
	public DesktopWindow Active => Windows.Where( w => !w.Minimized ).OrderByDescending( w => w.Z ).FirstOrDefault();

	/// <summary>Your Linux-style user name.</summary>
	public static string User => Shell.UserName( Connection.Local?.DisplayName ?? Sandbox.Utility.Steam.PersonaName );

	/// <summary>Size of the desktop area in UI units (the screen keeps it up to date), for placing new windows.</summary>
	public Vector2 Size { get; set; } = new( 1600, 860 );

	public DesktopWindow Open( string appId )
	{
		float desktopW = Size.x, desktopH = Size.y;
		var app = ComputerApps.Get( appId );
		if ( app is null || !Computer.Has( app ) ) return null;

		// Chat, the starmap and missions are one window each; bring it forward instead of opening another.
		if ( ComputerApps.SingleWindow( app ) && Windows.FirstOrDefault( w => w.App == app ) is DesktopWindow single )
		{
			Focus( single );
			return single;
		}

		int n = Windows.Count;
		float w = MathF.Min( app.Width, desktopW - 40 ), h = MathF.Min( app.Height, desktopH - 40 );
		var win = new DesktopWindow
		{
			Id = _nextId++, App = app, W = w, H = h,
			X = MathF.Max( 0, (desktopW - w) / 2 + (n % 6) * 28 - 70 ),
			Y = MathF.Max( 0, (desktopH - h) / 2 + (n % 6) * 28 - 70 ),
			Z = ++_topZ,
			Terminal = app == ComputerApps.Terminal ? new TerminalState { Session = _nextId - 1 } : null,
		};
		win.Terminal?.Print( $"[[dim]]StationOS 6.2.0-sbx (tty{win.Id}) - type [[/]][[cyan]]help[[/]][[dim]] for commands[[/]]" );
		Windows.Add( win );
		Version++;
		return win;
	}

	public void Close( DesktopWindow win )
	{
		Windows.Remove( win );
		Version++;
	}

	public void Focus( DesktopWindow win )
	{
		win.Minimized = false;
		if ( win.Z != _topZ ) win.Z = ++_topZ;
		Version++;
	}

	public void Minimize( DesktopWindow win )
	{
		win.Minimized = true;
		Version++;
	}

	public void Touch() => Version++;

	/// <summary>Send a command line from terminal <paramref name="term"/> to the host.</summary>
	public void Run( TerminalState term, string line )
	{
		term.Print( Prompt( term ) + Escape( line ) );
		if ( string.IsNullOrWhiteSpace( line ) ) return;
		if ( PlayerPilot.Local?.Inventory is not PlayerInventory inv ) { term.Print( "[[red]]sh: no connection[[/]]" ); return; }
		term.Waiting = true;
		inv.RequestShell( Computer.GameObject, term.Session, line );
	}

	public string Prompt( TerminalState term ) => $"[[green]][[bold]]{User}@{Computer.HostName}[[/]]:[[blue]][[bold]]{term.Cwd}[[/]]$ ";

	public void ReceiveShell( int session, ShellResult r )
	{
		var win = Windows.FirstOrDefault( w => w.Terminal?.Session == session );
		if ( win is null ) return;
		var term = win.Terminal;
		term.Waiting = false;
		term.Cwd = r.Cwd;
		if ( r.Clear ) term.Lines.Clear();
		if ( !string.IsNullOrEmpty( r.Output ) ) term.Print( r.Output );
		term.Version++;
		if ( r.Launch is not null ) Open( r.Launch );
		if ( r.Exit ) Close( win );
		Version++;
	}

	/// <summary>Make typed text show literally (no colour tags).</summary>
	static string Escape( string s ) => (s ?? "").Replace( "[[", "[ [" );
}
