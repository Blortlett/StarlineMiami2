using System;

namespace SpaceBox;

/// <summary>The apps a computer can open.</summary>
public static class ComputerApps
{
	public sealed record Info( string Id, string Title, string Icon, float Width, float Height )
	{
		/// <summary>A command-line program with no window of its own: opening its icon opens a terminal instead
		/// (e.g. <see cref="Hacktool"/>).</summary>
		public bool Shell { get; init; }
	}

	public static readonly Info Terminal = new( "terminal", "Terminal", "terminal", 760, 460 );
	public static readonly Info Chat = new( "chat", "Station Relay Chat", "forum", 820, 520 );
	/// <summary>The system map: pick the ship's jump destination (ship computers only).</summary>
	public static readonly Info Starmap = new( "starmap", "Starmap", "public", 760, 800 );
	/// <summary>A station's mission board, the same as the mission broker's (ship computers: while docked).</summary>
	public static readonly Info Missions = new( "missions", "Missions", "assignment", 940, 600 );

	/// <summary>A house computer's door locks, on a holographic floor plan of the house (<see cref="HomeSecurityApp"/>).</summary>
	/// <summary>Email (<see cref="MailApp"/>): every computer has it. Shows your own qmail inbox, or the resident's when
	/// you're logged in as them.</summary>
	public static readonly Info Mail = new( "mail", "Mail", "mail", 980, 620 );

	public static readonly Info HomeSecurity = new( "homesec", "Home Security", "shield", 900, 600 );

	/// <summary>The dev skeleton key, installed only on the player's own machine: a terminal program (<c>hacktool &lt;ip&gt;</c>)
	/// that reveals a same-subnet machine's password.</summary>
	public static readonly Info Hacktool = new( "hacktool", "HackTool", "vpn_key", 0, 0 ) { Shell = true };

	public static readonly Info[] All = { Terminal, Chat, Mail, Starmap, Missions, HomeSecurity, Hacktool };

	/// <summary>Programs with one window: opening them again brings that window forward.</summary>
	public static bool SingleWindow( Info app ) => app == Chat || app == Mail || app == Starmap || app == Missions || app == HomeSecurity;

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
	/// <summary>The account and host the prompt shows; follow ssh hops (set from each <see cref="ShellResult"/>).</summary>
	public string User { get; set; } = "";
	public string Host { get; set; } = "";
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

	public ComputerDesktop( Computer computer )
	{
		Computer = computer;
		Mail = new MailView( this );
	}

	/// <summary>The Mail program's inbox view.</summary>
	public MailView Mail { get; }

	// ───────────────────────────── Login state (this machine's view) ─────────────────────────────

	/// <summary>One account on the login screen.</summary>
	public sealed record AccountView( string User, string Persona, bool IsOwner, bool IsGuest, bool Known );

	/// <summary>Accounts the host told us this machine has (the login screen draws them).</summary>
	public List<AccountView> Accounts { get; private set; } = new();
	/// <summary>Are we logged in (desktop shown) rather than at the login screen?</summary>
	public bool Authed { get; private set; }
	/// <summary>The account we're logged in as.</summary>
	public string AuthUser { get; private set; } = "";
	/// <summary>The host/address the login screen shows (from the host).</summary>
	public string Host { get; private set; } = "";
	public string Ip { get; private set; } = "";
	/// <summary>App ids of the logged-in account's desktop shortcuts (drives the icon grid).</summary>
	public List<string> Icons { get; private set; } = new();
	/// <summary>A failed login just happened (the login screen shows a wrong-password note).</summary>
	public bool LoginFailed { get; set; }

	bool _requested;

	/// <summary>Ask the host for this machine's accounts (once per time the screen opens).</summary>
	public void EnsureAccounts()
	{
		if ( _requested || PlayerPilot.Local?.Inventory is not PlayerInventory inv ) return;
		_requested = true;
		inv.RequestAccounts( Computer.GameObject );
	}

	/// <summary>Host reply: the account list, plus an auto-login account when we own the machine.</summary>
	public void ReceiveAccounts( string encoded, string autoUser, string host, string ip, string icons )
	{
		Accounts = (encoded ?? "").Split( '\n', StringSplitOptions.RemoveEmptyEntries ).Select( line =>
		{
			var f = line.Split( '|' );
			return new AccountView( f[0], f.Length > 1 ? f[1] : f[0], f.Length > 2 && f[2] == "1", f.Length > 3 && f[3] == "1", f.Length > 4 && f[4] == "1" );
		} ).ToList();
		Host = host ?? "";
		Ip = ip ?? "";
		if ( !string.IsNullOrEmpty( autoUser ) ) EnterDesktop( autoUser, icons );
		Version++;
	}

	/// <summary>Try to log in as <paramref name="user"/> (guest, or an owner you've cracked / know).</summary>
	public void Login( string user, string password = "" )
	{
		if ( PlayerPilot.Local?.Inventory is PlayerInventory inv )
			inv.RequestLogin( Computer.GameObject, user, password ?? "" );
	}

	/// <summary>Host reply to a login attempt.</summary>
	public void ReceiveLogin( bool ok, string user, string host, string ip, string icons )
	{
		if ( !ok ) { LoginFailed = true; Version++; return; }
		Host = host ?? Host;
		Ip = ip ?? Ip;
		EnterDesktop( user, icons );
		Version++;
	}

	void EnterDesktop( string user, string icons )
	{
		Authed = true;
		AuthUser = user;
		LoginFailed = false;
		Icons = (icons ?? "").Split( ',', StringSplitOptions.RemoveEmptyEntries ).ToList();
	}

	/// <summary>Host push: the logged-in account's desktop shortcuts changed.</summary>
	public void ReceiveDesktop( string icons )
	{
		if ( !Authed ) return;
		Icons = (icons ?? "").Split( ',', StringSplitOptions.RemoveEmptyEntries ).ToList();
		Version++;
	}

	/// <summary>Log off and reset to the login screen (the screen was closed). Tells the host to drop our session.</summary>
	public void Logoff()
	{
		if ( PlayerPilot.Local?.Inventory is PlayerInventory inv ) inv.RequestLogoff( Computer.GameObject );
		Authed = false;
		AuthUser = "";
		Windows.Clear();
		Mail.Reset();
		_requested = false;
		LoginFailed = false;
		Version++;
	}

	/// <summary>The window in front (not minimised), if any.</summary>
	public DesktopWindow Active => Windows.Where( w => !w.Minimized ).OrderByDescending( w => w.Z ).FirstOrDefault();

	/// <summary>Your Linux-style user name.</summary>
	public static string User => Shell.UserName( Connection.Local?.DisplayName ?? Sandbox.Utility.Steam.PersonaName );

	/// <summary>Size of the desktop area in UI units (the screen keeps it up to date), for placing new windows.</summary>
	public Vector2 Size { get; set; } = new( 1600, 860 );

	public DesktopWindow Open( string appId )
	{
		if ( !Authed ) return null;
		float desktopW = Size.x, desktopH = Size.y;
		var app = ComputerApps.Get( appId );
		if ( app is null ) return null;
		// Only programs on this account's desktop (plus the terminal) may open.
		if ( app != ComputerApps.Terminal && !Icons.Contains( appId ) ) return null;

		// A command-line program (hacktool) has no window of its own: open a terminal to run it in.
		bool shellApp = app.Shell;
		if ( shellApp ) app = ComputerApps.Terminal;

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
			Terminal = app == ComputerApps.Terminal ? new TerminalState { Session = _nextId - 1, User = AuthUser, Host = Computer.HostName } : null,
		};
		win.Terminal?.Print( $"[[dim]]StationOS 6.2.0-sbx (tty{win.Id}) - type [[/]][[cyan]]help[[/]][[dim]] for commands[[/]]" );
		if ( shellApp ) win.Terminal?.Print( "[[dim]]run [[/]][[magenta]]hacktool <ip>[[/]][[dim]] to crack a machine on this subnet.[[/]]" );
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

	public string Prompt( TerminalState term )
	{
		var u = string.IsNullOrEmpty( term.User ) ? AuthUser : term.User;
		var h = string.IsNullOrEmpty( term.Host ) ? Computer.HostName : term.Host;
		return $"[[green]][[bold]]{u}@{h}[[/]]:[[blue]][[bold]]{term.Cwd}[[/]]$ ";
	}

	public void ReceiveShell( int session, ShellResult r )
	{
		var win = Windows.FirstOrDefault( w => w.Terminal?.Session == session );
		if ( win is null ) return;
		var term = win.Terminal;
		term.Waiting = false;
		term.Cwd = r.Cwd;
		if ( !string.IsNullOrEmpty( r.User ) ) term.User = r.User;
		if ( !string.IsNullOrEmpty( r.Host ) ) term.Host = r.Host;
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
