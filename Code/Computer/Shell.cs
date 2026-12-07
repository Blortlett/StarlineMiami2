using System;
using System.Text;

namespace SpaceBox;

/// <summary>One hop of a terminal: a computer you're logged into and where you are on it. The first (base) hop is the
/// machine you're physically at; each <c>ssh</c> pushes another.</summary>
public sealed class ShellHop
{
	public Computer Computer;
	public string User;
	public string Cwd = "/";
}

/// <summary>One terminal window's state on the host: the stack of machines it is logged into (base + any ssh hops).</summary>
public sealed class ShellSession
{
	public readonly List<ShellHop> Hops = new();
	public ShellHop Top => Hops.Count > 0 ? Hops[^1] : null;
	public bool AtBase => Hops.Count <= 1;

	/// <summary>Make sure the base hop exists (the machine you're physically at, logged in as <paramref name="user"/>).</summary>
	public void EnsureBase( Computer physical, string user )
	{
		if ( Hops.Count == 0 ) Hops.Add( new ShellHop { Computer = physical, User = user } );
		else Hops[0].Computer = physical;   // same window, same machine
	}
}

/// <summary>What running a command line did, sent back to the terminal that ran it.</summary>
public sealed class ShellResult
{
	/// <summary>Text to print (lines separated by \n), with <see cref="Shell"/> colour tags. Empty prints nothing.</summary>
	public string Output = "";
	/// <summary>Wipe the terminal first (<c>clear</c>).</summary>
	public bool Clear;
	/// <summary>An app to open on the desktop ("terminal", "chat"), or null.</summary>
	public string Launch;
	/// <summary>Close this terminal window (<c>exit</c> at the base hop).</summary>
	public bool Exit;
	/// <summary>The terminal's folder afterwards, as the prompt shows it ("~", "~/apps").</summary>
	public string Cwd = "~";
	/// <summary>The account the prompt should show (follows ssh hops).</summary>
	public string User = "";
	/// <summary>The host the prompt should show (follows ssh hops).</summary>
	public string Host = "";
}

/// <summary>
/// The computer's command interpreter. It runs on the host against the current hop's <see cref="VirtualFs"/> as the
/// logged-in account, so what a command can do — read a file, open another machine, reveal a password — is decided
/// here, not by the player's machine. Output can colour text with tags the terminal draws: <c>[[blue]]text[[/]]</c>
/// (blue, green, cyan, magenta, yellow, red, dim, bold).
/// </summary>
public static class Shell
{
	public const int MaxLine = 512;

	static readonly (string Name, string Usage, string Help)[] Commands =
	{
		("help", "help", "show this list"),
		("ls", "ls [path]", "list a folder"),
		("cd", "cd [path]", "change folder (no path: home)"),
		("pwd", "pwd", "print the current folder"),
		("cat", "cat <file>...", "print files"),
		("echo", "echo [text]", "print text (> file writes it, >> appends)"),
		("touch", "touch <file>...", "make empty files"),
		("mkdir", "mkdir <folder>...", "make folders"),
		("rm", "rm [-r] <path>...", "delete files (-r: folders too)"),
		("mv", "mv <from> <to>", "move or rename"),
		("scan", "scan", "list machines on this subnet"),
		("ssh", "ssh [user@]<ip>", "log into another machine"),
		("door", "door [n] [lock|unlock]", "list or control this home's doors"),
		("ifconfig", "ifconfig", "print this machine's address"),
		("clear", "clear", "clear the screen"),
		("whoami", "whoami", "print your user name"),
		("hostname", "hostname", "print this computer's name"),
		("logout", "logout", "end this ssh session (or close the terminal)"),
		("exit", "exit", "same as logout"),
		("neofetch", "neofetch", "show off this machine"),
	};

	/// <summary>Run <paramref name="line"/> in <paramref name="session"/>: a terminal on <paramref name="physical"/>
	/// (the machine the player is at), logged in as <paramref name="account"/>, for connection <paramref name="who"/>.</summary>
	public static ShellResult Run( Computer physical, ShellSession session, string account, Guid who, string line )
	{
		session.EnsureBase( physical, account );

		var r = new ShellResult();
		var output = new StringBuilder();
		line = (line ?? "").Trim();
		if ( line.Length > MaxLine ) line = line[..MaxLine];

		// The hop the command runs on, resolved before it runs (ssh/logout may change the stack).
		var active = session.Top;
		var fs = active.Computer.Disk;
		var home = fs.HomeOf( active.User );
		var cwd = fs.Resolve( active.Cwd, fs.Root, home );
		if ( cwd is null || !cwd.IsDir ) cwd = home;

		if ( line.Length > 0 )
		{
			var args = Tokenize( line, out var tokenError );
			if ( tokenError is not null ) output.Append( Err( "sh", tokenError ) );
			else
			{
				var ctx = new Ctx( physical, session, who, active.Computer, active.User, fs, home );
				Execute( ctx, ref cwd, args, r, output );
			}
		}

		active.Cwd = cwd.Path;
		r.Output = output.ToString().TrimEnd( '\n' );

		// Report the prompt from wherever we are now (ssh/logout may have moved us).
		var top = session.Top;
		if ( top is not null )
		{
			var tfs = top.Computer.Disk;
			var thome = tfs.HomeOf( top.User );
			var tcwd = tfs.Resolve( top.Cwd, tfs.Root, thome );
			if ( tcwd is null || !tcwd.IsDir ) tcwd = thome;
			r.Cwd = tfs.Display( tcwd, thome );
			r.User = top.User;
			r.Host = top.Computer.HostName;
		}
		return r;
	}

	/// <summary>What a command needs to know: the machine it runs on and who's running it.</summary>
	readonly record struct Ctx( Computer Physical, ShellSession Session, Guid Who, Computer Here, string User, VirtualFs Fs, FsNode Home )
	{
		public Scene Scene => Physical?.Scene;
	}

	static void Execute( Ctx ctx, ref FsNode cwd, List<string> args, ShellResult r, StringBuilder o )
	{
		var fs = ctx.Fs;
		var home = ctx.Home;

		// Output redirection: "cmd ... > file" or ">> file", for any command.
		string redirect = null;
		bool append = false;
		int ri = args.FindIndex( a => a is ">" or ">>" );
		if ( ri >= 0 )
		{
			if ( ri != args.Count - 2 ) { o.Append( Err( "sh", "syntax error near redirection" ) ); return; }
			append = args[ri] == ">>";
			redirect = args[ri + 1];
			args = args.Take( ri ).ToList();
			if ( args.Count == 0 ) { o.Append( Err( "sh", "nothing to redirect" ) ); return; }
		}

		var cmd = args[0];
		var rest = args.Skip( 1 ).ToList();
		var outBuf = new StringBuilder();

		switch ( cmd )
		{
			case "help":
				outBuf.Append( "[[bold]]Commands[[/]]\n" );
				foreach ( var c in Commands ) outBuf.Append( $"  [[cyan]]{c.Usage,-18}[[/]] {c.Help}\n" );
				outBuf.Append( "\nPrograms in [[blue]]/apps[[/]] run by name (e.g. [[green]]chat[[/]]).\n" );
				break;

			case "ls": Ls( ctx, cwd, rest, outBuf ); break;

			case "cd":
			{
				var target = rest.Count == 0 ? home : fs.Resolve( rest[0], cwd, home );
				if ( target is null ) outBuf.Append( Err( "cd", $"{rest[0]}: No such file or directory" ) );
				else if ( !target.IsDir ) outBuf.Append( Err( "cd", $"{rest[0]}: Not a directory" ) );
				else if ( !VirtualFs.CanRead( target, ctx.User ) ) outBuf.Append( Err( "cd", $"{rest[0]}: Permission denied" ) );
				else cwd = target;
				break;
			}

			case "pwd": outBuf.Append( cwd.Path ).Append( '\n' ); break;

			case "cat":
				if ( rest.Count == 0 ) { outBuf.Append( Err( "cat", "missing file operand" ) ); break; }
				foreach ( var p in rest )
				{
					var n = fs.Resolve( p, cwd, home );
					if ( n is null ) outBuf.Append( Err( "cat", $"{p}: No such file or directory" ) );
					else if ( !VirtualFs.CanRead( n, ctx.User ) ) outBuf.Append( Err( "cat", $"{p}: Permission denied" ) );
					else if ( n.IsDir ) outBuf.Append( Err( "cat", $"{p}: Is a directory" ) );
					else if ( n.IsExecutable ) outBuf.Append( Err( "cat", $"{p}: binary file" ) );
					else if ( n.Content.Length > 0 ) outBuf.Append( n.Content ).Append( '\n' );
				}
				break;

			case "echo": outBuf.Append( string.Join( " ", rest ) ).Append( '\n' ); break;

			case "touch":
				if ( rest.Count == 0 ) { outBuf.Append( Err( "touch", "missing file operand" ) ); break; }
				foreach ( var p in rest )
					if ( fs.Resolve( p, cwd, home ) is null ) MakeNode( ctx, cwd, p, false, "touch", outBuf );
				break;

			case "mkdir":
				if ( rest.Count == 0 ) { outBuf.Append( Err( "mkdir", "missing operand" ) ); break; }
				foreach ( var p in rest )
				{
					if ( fs.Resolve( p, cwd, home ) is not null ) { outBuf.Append( Err( "mkdir", $"cannot create directory '{p}': File exists" ) ); continue; }
					MakeNode( ctx, cwd, p, true, "mkdir", outBuf );
				}
				break;

			case "rm": Rm( ctx, cwd, rest, outBuf ); break;
			case "mv": Mv( ctx, cwd, rest, outBuf ); break;

			case "scan": Scan( ctx, outBuf ); break;
			case "ssh": Ssh( ctx, rest, outBuf ); break;
			case "door": Door( ctx, rest, outBuf ); break;
			case "ifconfig":
			case "ip":
				outBuf.Append( $"[[cyan]]inet[[/]] {ctx.Here.Profile.Ip}  [[dim]]subnet {ctx.Here.Profile.Subnet}.0.0/16[[/]]\n" );
				break;

			case "clear": r.Clear = true; break;
			case "whoami": outBuf.Append( ctx.User ).Append( '\n' ); break;
			case "hostname":
				outBuf.Append( rest.Contains( "-i" ) ? ctx.Here.Profile.Ip : ctx.Here.HostName ).Append( '\n' );
				break;
			case "date": outBuf.Append( DateTime.Now.ToString( "ddd MMM d HH:mm:ss yyyy" ) ).Append( '\n' ); break;
			case "uname":
				outBuf.Append( rest.Contains( "-a" ) ? $"StationOS {ctx.Here.HostName} 6.2.0-sbx #1 SMP x86_64 GNU/Linux" : "StationOS" ).Append( '\n' );
				break;
			case "neofetch": Neofetch( ctx, outBuf ); break;

			case "logout":
			case "exit":
				if ( ctx.Session.AtBase ) r.Exit = true;
				else ctx.Session.Hops.RemoveAt( ctx.Session.Hops.Count - 1 );
				break;

			default:
			{
				// A program: by name from /apps, or by path.
				var apps = fs.Resolve( "/apps", fs.Root, home );
				var prog = cmd.Contains( '/' ) ? fs.Resolve( cmd, cwd, home )
					: apps?.IsDir == true && apps.Children.TryGetValue( cmd, out var a ) ? a : null;
				if ( prog is null ) outBuf.Append( Err( "sh", $"{cmd}: command not found" ) );
				else if ( !VirtualFs.CanRead( prog, ctx.User ) ) outBuf.Append( Err( "sh", $"{cmd}: Permission denied" ) );
				else if ( prog.IsDir ) outBuf.Append( Err( "sh", $"{cmd}: Is a directory" ) );
				else if ( !prog.IsExecutable ) outBuf.Append( Err( "sh", $"{cmd}: Permission denied" ) );
				else if ( prog.App == ComputerApps.Hacktool.Id ) Hacktool( ctx, rest, outBuf );
				else r.Launch = prog.App;
				break;
			}
		}

		if ( redirect is null ) { o.Append( outBuf ); return; }

		// Errors still go to the screen; everything else goes into the file (colour tags stripped).
		var text = StripTags( outBuf.ToString() );
		var file = fs.Resolve( redirect, cwd, home );
		if ( file is null )
		{
			file = MakeNode( ctx, cwd, redirect, false, "sh", o );
			if ( file is null ) return;
		}
		else if ( file.IsDir ) { o.Append( Err( "sh", $"{redirect}: Is a directory" ) ); return; }
		else if ( file.IsExecutable || !VirtualFs.CanRead( file, ctx.User ) || file.Owner != ctx.User && ctx.User != VirtualFs.Root_ )
		{
			o.Append( Err( "sh", $"{redirect}: Permission denied" ) ); return;
		}
		var content = append ? file.Content + text : text;
		if ( content.Length > VirtualFs.MaxFileLength ) { o.Append( Err( "sh", $"{redirect}: File too large" ) ); return; }
		file.Content = content;
	}

	// ───────────────────────────── Listing ─────────────────────────────

	static void Ls( Ctx ctx, FsNode cwd, List<string> rest, StringBuilder o )
	{
		var fs = ctx.Fs;
		var paths = rest.Where( a => !a.StartsWith( '-' ) ).ToList();
		bool all = rest.Any( a => a.StartsWith( '-' ) && a.Contains( 'a' ) );
		bool longForm = rest.Any( a => a.StartsWith( '-' ) && a.Contains( 'l' ) );
		if ( paths.Count == 0 ) paths.Add( "." );

		foreach ( var p in paths )
		{
			var n = fs.Resolve( p, cwd, ctx.Home );
			if ( n is null ) { o.Append( Err( "ls", $"cannot access '{p}': No such file or directory" ) ); continue; }
			if ( !VirtualFs.CanRead( n, ctx.User ) ) { o.Append( Err( "ls", $"cannot open '{p}': Permission denied" ) ); continue; }
			if ( paths.Count > 1 ) o.Append( $"{p}:\n" );
			var items = n.IsDir ? n.Children.Values.ToList() : new List<FsNode> { n };
			if ( longForm )
			{
				o.Append( $"total {items.Count}\n" );
				foreach ( var c in items )
					o.Append( $"{(c.IsDir ? "drwxr-xr-x" : c.IsExecutable ? "-rwxr-xr-x" : "-rw-r--r--")}  {c.Owner,-6}  {c.Size,6}  {Colour( c )}\n" );
			}
			else
			{
				var names = items.Select( Colour ).ToList();
				if ( all && n.IsDir ) names.InsertRange( 0, new[] { "[[blue]].[[/]]", "[[blue]]..[[/]]" } );
				if ( names.Count > 0 ) o.Append( string.Join( "  ", names ) ).Append( '\n' );
			}
		}
	}

	static string Colour( FsNode n ) => n.IsDir ? $"[[blue]][[bold]]{n.Name}[[/]]" : n.IsExecutable ? $"[[green]][[bold]]{n.Name}[[/]]" : n.Name;

	// ───────────────────────────── File changes ─────────────────────────────

	static void Rm( Ctx ctx, FsNode cwd, List<string> rest, StringBuilder o )
	{
		var fs = ctx.Fs;
		bool recursive = rest.Any( a => a.StartsWith( '-' ) && (a.Contains( 'r' ) || a.Contains( 'R' )) );
		var paths = rest.Where( a => !a.StartsWith( '-' ) ).ToList();
		if ( paths.Count == 0 ) { o.Append( Err( "rm", "missing operand" ) ); return; }
		foreach ( var p in paths )
		{
			var n = fs.Resolve( p, cwd, ctx.Home );
			if ( n is null ) { o.Append( Err( "rm", $"cannot remove '{p}': No such file or directory" ) ); continue; }
			if ( n.Parent is null ) { o.Append( Err( "rm", $"refusing to remove '{p}'" ) ); continue; }
			if ( !VirtualFs.CanDelete( n, ctx.User ) ) { o.Append( Err( "rm", $"cannot remove '{p}': Permission denied" ) ); continue; }
			if ( n.IsDir && !recursive ) { o.Append( Err( "rm", $"cannot remove '{p}': Is a directory" ) ); continue; }
			if ( IsInside( cwd, n ) ) { o.Append( Err( "rm", $"cannot remove '{p}': you are inside it" ) ); continue; }
			fs.Remove( n );
		}
	}

	static void Mv( Ctx ctx, FsNode cwd, List<string> rest, StringBuilder o )
	{
		var fs = ctx.Fs;
		if ( rest.Count != 2 ) { o.Append( Err( "mv", "usage: mv <from> <to>" ) ); return; }
		var src = fs.Resolve( rest[0], cwd, ctx.Home );
		if ( src is null ) { o.Append( Err( "mv", $"cannot stat '{rest[0]}': No such file or directory" ) ); return; }
		if ( src.Parent is null ) { o.Append( Err( "mv", $"cannot move '{rest[0]}'" ) ); return; }
		if ( !VirtualFs.CanDelete( src, ctx.User ) ) { o.Append( Err( "mv", $"cannot move '{rest[0]}': Permission denied" ) ); return; }

		FsNode dir; string name;
		var dest = fs.Resolve( rest[1], cwd, ctx.Home );
		if ( dest is not null && dest.IsDir ) { dir = dest; name = src.Name; }
		else (dir, name) = fs.ResolveParent( rest[1], cwd, ctx.Home );

		if ( dir is null || !dir.IsDir ) { o.Append( Err( "mv", $"cannot move to '{rest[1]}': No such file or directory" ) ); return; }
		if ( !VirtualFs.CanWriteInto( dir, ctx.User ) ) { o.Append( Err( "mv", $"cannot move to '{rest[1]}': Permission denied" ) ); return; }
		if ( VirtualFs.BadName( name ) is string bad ) { o.Append( Err( "mv", $"'{name}': {bad}" ) ); return; }
		if ( src.IsDir && IsInside( dir, src ) ) { o.Append( Err( "mv", "cannot move a folder into itself" ) ); return; }
		if ( dir.Children.TryGetValue( name, out var existing ) )
		{
			if ( existing == src ) return;
			if ( existing.IsDir ) { o.Append( Err( "mv", $"cannot overwrite directory '{rest[1]}'" ) ); return; }
			fs.Remove( existing );
		}
		fs.Remove( src );
		src.Name = name;
		src.Owner = ctx.User;
		fs.Add( dir, src );
	}

	/// <summary>Is <paramref name="node"/> the folder <paramref name="dir"/> or inside it?</summary>
	static bool IsInside( FsNode node, FsNode dir )
	{
		for ( var n = node; n is not null; n = n.Parent ) if ( n == dir ) return true;
		return false;
	}

	static FsNode MakeNode( Ctx ctx, FsNode cwd, string path, bool dir, string cmd, StringBuilder o )
	{
		var fs = ctx.Fs;
		var (parent, name) = fs.ResolveParent( path, cwd, ctx.Home );
		if ( parent is null || !parent.IsDir ) { o.Append( Err( cmd, $"cannot create '{path}': No such file or directory" ) ); return null; }
		if ( !VirtualFs.CanWriteInto( parent, ctx.User ) ) { o.Append( Err( cmd, $"cannot create '{path}': Permission denied" ) ); return null; }
		if ( VirtualFs.BadName( name ) is string bad ) { o.Append( Err( cmd, $"cannot create '{path}': {bad}" ) ); return null; }
		if ( fs.Full ) { o.Append( Err( cmd, $"cannot create '{path}': No space left on device" ) ); return null; }
		return fs.Add( parent, new FsNode { Name = name, IsDir = dir, Owner = ctx.User } );
	}

	// ───────────────────────────── Network ─────────────────────────────

	static void Scan( Ctx ctx, StringBuilder o )
	{
		var net = StationNet.Of( ctx.Scene );
		if ( net is null ) { o.Append( Err( "scan", "no network" ) ); return; }
		string ip = ctx.Here.Profile.Ip;
		string key = net.PlayerKeyOf( ctx.Who );
		o.Append( $"[[dim]]scanning {ctx.Here.Profile.Subnet}.0.0/16 from {ip} ...[[/]]\n" );
		int n = 0;
		foreach ( var (hit, host, known) in net.Scan( ip, key ).OrderBy( x => x.Ip ) )
		{
			n++;
			o.Append( $"  [[cyan]]{hit,-12}[[/]] {host,-18} {(known ? "[[green]][cracked][[/]]" : "[[dim]][locked][[/]]")}\n" );
		}
		o.Append( $"[[dim]]{n} host(s) up.[[/]]\n" );
	}

	static void Ssh( Ctx ctx, List<string> rest, StringBuilder o )
	{
		if ( rest.Count == 0 ) { o.Append( Err( "ssh", "usage: ssh [user@]<ip>" ) ); return; }
		var net = StationNet.Of( ctx.Scene );
		if ( net is null ) { o.Append( Err( "ssh", "no network" ) ); return; }

		string arg = rest[0];
		string wantUser = null, ip = arg;
		int at = arg.IndexOf( '@' );
		if ( at >= 0 ) { wantUser = arg[..at]; ip = arg[(at + 1)..]; }

		var target = net.ComputerAt( ip );
		if ( target is null || target == ctx.Here ) { o.Append( Err( "ssh", $"could not resolve host: {ip}" ) ); return; }

		var profile = target.Profile;
		var acct = wantUser is null ? profile.Owner()
			: profile.Find( wantUser ) ?? (wantUser == "guest" ? profile.Guest : null);
		if ( acct is null ) { o.Append( Err( "ssh", $"{wantUser}@{ip}: no such account" ) ); return; }

		string key = net.PlayerKeyOf( ctx.Who );
		bool owns = Owns( ctx, target, key );
		bool direct = ctx.Session.AtBase;              // this ssh starts from the machine you're physically at
		bool authorised = acct.IsGuest || owns || net.Knows( key, ip );
		// An intrusion (into a real account you don't own) straight from your own machine is traced. Logging into the
		// open guest account, or going through a proxy hop, is not.
		bool traced = direct && !owns && !acct.IsGuest;
		string sourceIp = ctx.Here.Profile.Ip;

		if ( !authorised )
		{
			profile.Record( sourceIp, acct.User, false );
			if ( traced ) net.Trace( ctx.Who, target );
			o.Append( Err( "ssh", $"{acct.User}@{ip}: Permission denied (no credentials)" ) );
			if ( traced ) o.Append( "[[red]]the attempt was logged to this machine.[[/]]\n" );
			return;
		}

		profile.Record( sourceIp, acct.User, true );
		if ( traced ) net.Trace( ctx.Who, target );
		ctx.Session.Hops.Add( new ShellHop { Computer = target, User = acct.User } );
		if ( !acct.IsGuest && !owns ) MailServer.Fire( net.PilotOf( ctx.Who ), "hack_login" );
		o.Append( $"[[green]]connected to {target.HostName} ({ip}) as {acct.User}[[/]]\n" );
		if ( traced ) o.Append( "[[yellow]]no proxy: this connection was traced to you.[[/]]\n" );
	}

	/// <summary>
	/// Control the doors of the house this machine belongs to. The machine is only a client of the always-running lock
	/// service (<see cref="HouseLocks"/>, which owns every house's locks whether or not anyone has touched its computer);
	/// this sends it a command. Only the owner account may change a lock, so logging in as the resident — your own, or
	/// one you've cracked and ssh'd into — is what lets you open their doors.
	/// </summary>
	static void Door( Ctx ctx, List<string> rest, StringBuilder o )
	{
		var house = (ctx.Here as StationComputer)?.House;
		if ( !house.IsValid() ) { o.Append( Err( "door", "no home automation on this machine" ) ); return; }
		var locks = HouseLocks.Of( ctx.Scene );
		if ( locks is null ) { o.Append( Err( "door", "lock service offline" ) ); return; }

		bool isOwner = ctx.User == ctx.Here.Profile.Owner()?.User || ctx.User == VirtualFs.Root_;
		var outs = Enumerable.Range( 0, house.Doors.Count ).Where( house.IsOutsideDoor ).ToList();

		if ( rest.Count == 0 )
		{
			o.Append( $"[[bold]]home automation[[/]] [[dim]]// {house.DisplayName}[[/]]\n" );
			foreach ( var i in outs )
				o.Append( $"  [[cyan]]door {i + 1,-2}[[/]] {house.DoorName( i ),-16} {(locks.IsDoorLocked( house, i ) ? "[[red]]LOCKED[[/]]" : "[[green]]OPEN[[/]]")}\n" );
			o.Append( isOwner ? "[[dim]]use: door <n> unlock | lock[[/]]\n" : "[[dim]]you are not the owner: lock control denied.[[/]]\n" );
			return;
		}

		if ( rest.Count < 2 || !int.TryParse( rest[0], out int n ) ) { o.Append( Err( "door", "usage: door <n> lock|unlock" ) ); return; }
		int idx = n - 1;
		if ( idx < 0 || idx >= house.Doors.Count || !house.IsOutsideDoor( idx ) ) { o.Append( Err( "door", $"no outside door {n}" ) ); return; }

		string verb = rest[1].ToLowerInvariant();
		bool locked;
		if ( verb is "unlock" or "open" ) locked = false;
		else if ( verb is "lock" or "close" ) locked = true;
		else { o.Append( Err( "door", $"unknown action '{verb}' (lock|unlock)" ) ); return; }

		if ( !isOwner ) { o.Append( Err( "door", "Permission denied (owner only)" ) ); return; }
		locks.SetDoorLock( house, idx, locked );
		if ( !locked && !Owns( ctx, ctx.Here, StationNet.Of( ctx.Scene )?.PlayerKeyOf( ctx.Who ) ) )
			MailServer.Fire( StationNet.Of( ctx.Scene )?.PilotOf( ctx.Who ), "hack_door" );
		o.Append( $"[[green]]door {n} ({house.DoorName( idx )}) {(locked ? "locked" : "unlocked")}.[[/]]\n" );
	}

	static bool Owns( Ctx ctx, Computer target, string playerKey )
	{
		if ( string.IsNullOrEmpty( playerKey ) || target is not StationComputer sc || !sc.House.IsValid() ) return false;
		return HouseLocks.Of( ctx.Scene )?.OwnerOf( sc.House ) == playerKey;
	}

	static void Hacktool( Ctx ctx, List<string> rest, StringBuilder o )
	{
		var net = StationNet.Of( ctx.Scene );
		if ( net is null ) { o.Append( Err( "hacktool", "no network" ) ); return; }
		o.Append( "[[magenta]][[bold]]hacktool[[/]] [[dim]]// dev skeleton key[[/]]\n" );
		if ( rest.Count == 0 ) { o.Append( "usage: hacktool <ip>   (cracks any machine on this subnet)\n" ); return; }

		string ip = rest[0];
		var target = net.ComputerAt( ip );
		if ( target is null ) { o.Append( Err( "hacktool", $"no machine at {ip}" ) ); return; }
		if ( !StationNet.SameSubnet( ctx.Here.Profile.Ip, ip ) ) { o.Append( Err( "hacktool", $"{ip} is on another subnet - get a foothold there first" ) ); return; }

		var owner = target.Profile.Owner();
		string key = net.PlayerKeyOf( ctx.Who );
		o.Append( $"[[dim]]cracking {target.HostName} ({ip}) ...[[/]]\n" );
		net.Reveal( key, ip );
		o.Append( $"account [[cyan]]{owner?.User}[[/]] password: [[green]][[bold]]{owner?.Password}[[/]]\n" );
		o.Append( $"[[dim]]saved. you can now 'ssh {ip}'.[[/]]\n" );
	}

	// ───────────────────────────── Flavour ─────────────────────────────

	static void Neofetch( Ctx ctx, StringBuilder o )
	{
		var computer = ctx.Here;
		string[] logo =
		{
			"[[magenta]]      /\\      [[/]]",
			"[[magenta]]     /  \\     [[/]]",
			"[[magenta]]    /\\   \\    [[/]]",
			"[[cyan]]   /  __  \\   [[/]]",
			"[[cyan]]  /  (  )  \\  [[/]]",
			"[[blue]] / __|  |__ \\ [[/]]",
			"[[blue]]/.`        `.\\[[/]]",
		};
		var title = $"[[green]][[bold]]{ctx.User}[[/]]@[[green]][[bold]]{computer.HostName}[[/]]";
		string[] info =
		{
			title,
			new string( '-', ctx.User.Length + computer.HostName.Length + 1 ),
			$"[[blue]][[bold]]OS[[/]]: StationOS x86_64",
			$"[[blue]][[bold]]Host[[/]]: {computer.HostDescription}",
			$"[[blue]][[bold]]Addr[[/]]: {computer.Profile.Ip}",
			$"[[blue]][[bold]]Kernel[[/]]: 6.2.0-sbx",
			$"[[blue]][[bold]]Shell[[/]]: sh",
			"",
			"[[red]]███[[/]][[yellow]]███[[/]][[green]]███[[/]][[cyan]]███[[/]][[blue]]███[[/]][[magenta]]███[[/]]",
		};
		for ( int i = 0; i < Math.Max( logo.Length, info.Length ); i++ )
			o.Append( i < logo.Length ? logo[i] : new string( ' ', 14 ) ).Append( "   " ).Append( i < info.Length ? info[i] : "" ).Append( '\n' );
	}

	static string Err( string cmd, string msg ) => $"[[red]]{cmd}: {msg}[[/]]\n";

	/// <summary>Remove colour tags.</summary>
	public static string StripTags( string s ) => System.Text.RegularExpressions.Regex.Replace( s ?? "", @"\[\[[a-z/]*\]\]", "" );

	/// <summary>Split a command line into words; quotes ('' or "") keep spaces; &gt; and &gt;&gt; are words of their own.</summary>
	static List<string> Tokenize( string line, out string error )
	{
		error = null;
		var list = new List<string>();
		var cur = new StringBuilder();
		bool any = false;
		char quote = '\0';
		for ( int i = 0; i < line.Length; i++ )
		{
			char ch = line[i];
			if ( quote != '\0' )
			{
				if ( ch == quote ) quote = '\0';
				else cur.Append( ch );
				continue;
			}
			if ( ch is '"' or '\'' ) { quote = ch; any = true; continue; }
			if ( char.IsWhiteSpace( ch ) ) { Flush(); continue; }
			if ( ch == '>' )
			{
				Flush();
				if ( i + 1 < line.Length && line[i + 1] == '>' ) { list.Add( ">>" ); i++; }
				else list.Add( ">" );
				continue;
			}
			cur.Append( ch );
			any = true;
		}
		if ( quote != '\0' ) error = "unexpected end of line (unclosed quote)";
		Flush();
		return list;

		void Flush()
		{
			if ( any ) list.Add( cur.ToString() );
			cur.Clear();
			any = false;
		}
	}

	/// <summary>A Linux-style user name from a display name: lower case letters, digits, '_' and '-'.</summary>
	public static string UserName( string displayName )
	{
		var sb = new StringBuilder();
		foreach ( var ch in (displayName ?? "").ToLowerInvariant() )
			if ( ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-' ) sb.Append( ch );
		var s = sb.ToString();
		if ( s.Length > 24 ) s = s[..24];
		return s.Length == 0 ? "user" : s;
	}
}
