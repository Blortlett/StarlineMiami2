using System;
using System.Text;

namespace SpaceBox;

/// <summary>One terminal window's state on the host: where it is on the disk.</summary>
public sealed class ShellSession
{
	public string Cwd = "/";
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
	/// <summary>Close this terminal window (<c>exit</c>).</summary>
	public bool Exit;
	/// <summary>The terminal's folder afterwards, as the prompt shows it ("~", "~/apps").</summary>
	public string Cwd = "~";
}

/// <summary>
/// The computer's command interpreter. It runs on the host against the computer's <see cref="VirtualFs"/>, so what a
/// command can do is decided there, not by the player's machine (later: locks, other machines, passwords).
/// Output can colour text with tags the terminal draws: <c>[[blue]]text[[/]]</c> (blue, green, cyan, magenta, yellow, red,
/// dim, bold).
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
		("clear", "clear", "clear the screen"),
		("whoami", "whoami", "print your user name"),
		("hostname", "hostname", "print this computer's name"),
		("date", "date", "print the date and time"),
		("uname", "uname [-a]", "print system information"),
		("neofetch", "neofetch", "show off this machine"),
		("exit", "exit", "close this terminal"),
	};

	public static ShellResult Run( StationComputer computer, ShellSession session, string user, string line )
	{
		var fs = computer.Disk;
		var cwd = fs.Resolve( session.Cwd, fs.Root );
		if ( cwd is null || !cwd.IsDir ) cwd = fs.Home;

		var r = new ShellResult();
		var output = new StringBuilder();
		line = (line ?? "").Trim();
		if ( line.Length > MaxLine ) line = line[..MaxLine];

		if ( line.Length > 0 )
		{
			var args = Tokenize( line, out var tokenError );
			if ( tokenError is not null ) output.Append( Err( "sh", tokenError ) );
			else Execute( computer, fs, ref cwd, user, args, r, output );
		}

		session.Cwd = cwd.Path;
		r.Output = output.ToString().TrimEnd( '\n' );
		r.Cwd = fs.Display( cwd );
		return r;
	}

	static void Execute( StationComputer computer, VirtualFs fs, ref FsNode cwd, string user, List<string> args, ShellResult r, StringBuilder o )
	{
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
				foreach ( var c in Commands ) outBuf.Append( $"  [[cyan]]{c.Usage,-20}[[/]] {c.Help}\n" );
				outBuf.Append( "\nPrograms in /apps run by name (e.g. [[green]]chat[[/]]).\n" );
				break;

			case "ls": Ls( fs, cwd, rest, outBuf ); break;

			case "cd":
			{
				var target = rest.Count == 0 ? fs.Home : fs.Resolve( rest[0], cwd );
				if ( target is null ) outBuf.Append( Err( "cd", $"{rest[0]}: No such file or directory" ) );
				else if ( !target.IsDir ) outBuf.Append( Err( "cd", $"{rest[0]}: Not a directory" ) );
				else cwd = target;
				break;
			}

			case "pwd": outBuf.Append( cwd.Path ).Append( '\n' ); break;

			case "cat":
				if ( rest.Count == 0 ) { outBuf.Append( Err( "cat", "missing file operand" ) ); break; }
				foreach ( var p in rest )
				{
					var n = fs.Resolve( p, cwd );
					if ( n is null ) outBuf.Append( Err( "cat", $"{p}: No such file or directory" ) );
					else if ( n.IsDir ) outBuf.Append( Err( "cat", $"{p}: Is a directory" ) );
					else if ( n.IsExecutable ) outBuf.Append( Err( "cat", $"{p}: binary file" ) );
					else if ( n.Content.Length > 0 ) outBuf.Append( n.Content ).Append( '\n' );
				}
				break;

			case "echo": outBuf.Append( string.Join( " ", rest ) ).Append( '\n' ); break;

			case "touch":
				if ( rest.Count == 0 ) { outBuf.Append( Err( "touch", "missing file operand" ) ); break; }
				foreach ( var p in rest )
					if ( fs.Resolve( p, cwd ) is null ) MakeNode( fs, cwd, p, false, "touch", outBuf );
				break;

			case "mkdir":
				if ( rest.Count == 0 ) { outBuf.Append( Err( "mkdir", "missing operand" ) ); break; }
				foreach ( var p in rest )
				{
					if ( fs.Resolve( p, cwd ) is not null ) { outBuf.Append( Err( "mkdir", $"cannot create directory '{p}': File exists" ) ); continue; }
					MakeNode( fs, cwd, p, true, "mkdir", outBuf );
				}
				break;

			case "rm": Rm( fs, cwd, rest, outBuf ); break;
			case "mv": Mv( fs, cwd, rest, outBuf ); break;

			case "clear": r.Clear = true; break;
			case "whoami": outBuf.Append( user ).Append( '\n' ); break;
			case "hostname": outBuf.Append( computer.HostName ).Append( '\n' ); break;
			case "date": outBuf.Append( DateTime.Now.ToString( "ddd MMM d HH:mm:ss yyyy" ) ).Append( '\n' ); break;
			case "uname":
				outBuf.Append( rest.Contains( "-a" ) ? $"StationOS {computer.HostName} 6.2.0-sbx #1 SMP x86_64 GNU/Linux" : "StationOS" ).Append( '\n' );
				break;
			case "neofetch": Neofetch( computer, fs, user, outBuf ); break;
			case "exit": r.Exit = true; break;

			default:
			{
				// A program: by name from /apps, or by path.
				var apps = fs.Resolve( "/apps", fs.Root );
				var prog = cmd.Contains( '/' ) ? fs.Resolve( cmd, cwd ) : apps?.IsDir == true && apps.Children.TryGetValue( cmd, out var a ) ? a : null;
				if ( prog is null ) outBuf.Append( Err( "sh", $"{cmd}: command not found" ) );
				else if ( prog.IsDir ) outBuf.Append( Err( "sh", $"{cmd}: Is a directory" ) );
				else if ( !prog.IsExecutable ) outBuf.Append( Err( "sh", $"{cmd}: Permission denied" ) );
				else r.Launch = prog.App;
				break;
			}
		}

		if ( redirect is null ) { o.Append( outBuf ); return; }

		// Errors still go to the screen; everything else goes into the file (colour tags stripped).
		var text = StripTags( outBuf.ToString() );
		var file = fs.Resolve( redirect, cwd ) ?? MakeNode( fs, cwd, redirect, false, "sh", o );
		if ( file is null ) return;
		if ( file.IsDir ) { o.Append( Err( "sh", $"{redirect}: Is a directory" ) ); return; }
		if ( file.IsExecutable ) { o.Append( Err( "sh", $"{redirect}: Permission denied" ) ); return; }
		var content = append ? file.Content + text : text;
		if ( content.Length > VirtualFs.MaxFileLength ) { o.Append( Err( "sh", $"{redirect}: File too large" ) ); return; }
		file.Content = content;
	}

	static void Ls( VirtualFs fs, FsNode cwd, List<string> rest, StringBuilder o )
	{
		var paths = rest.Where( a => !a.StartsWith( '-' ) ).ToList();
		bool all = rest.Any( a => a.StartsWith( '-' ) && a.Contains( 'a' ) );
		bool longForm = rest.Any( a => a.StartsWith( '-' ) && a.Contains( 'l' ) );
		if ( paths.Count == 0 ) paths.Add( "." );

		foreach ( var p in paths )
		{
			var n = fs.Resolve( p, cwd );
			if ( n is null ) { o.Append( Err( "ls", $"cannot access '{p}': No such file or directory" ) ); continue; }
			if ( paths.Count > 1 ) o.Append( $"{p}:\n" );
			var items = n.IsDir ? n.Children.Values.ToList() : new List<FsNode> { n };
			if ( longForm )
			{
				o.Append( $"total {items.Count}\n" );
				foreach ( var c in items )
					o.Append( $"{(c.IsDir ? "drwxr-xr-x" : c.IsExecutable ? "-rwxr-xr-x" : "-rw-r--r--")}  {c.Size,6}  {Colour( c )}\n" );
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

	static void Rm( VirtualFs fs, FsNode cwd, List<string> rest, StringBuilder o )
	{
		bool recursive = rest.Any( a => a.StartsWith( '-' ) && (a.Contains( 'r' ) || a.Contains( 'R' )) );
		var paths = rest.Where( a => !a.StartsWith( '-' ) ).ToList();
		if ( paths.Count == 0 ) { o.Append( Err( "rm", "missing operand" ) ); return; }
		foreach ( var p in paths )
		{
			var n = fs.Resolve( p, cwd );
			if ( n is null ) { o.Append( Err( "rm", $"cannot remove '{p}': No such file or directory" ) ); continue; }
			if ( n.Parent is null || n == fs.Home ) { o.Append( Err( "rm", $"refusing to remove '{p}'" ) ); continue; }
			if ( n.IsDir && !recursive ) { o.Append( Err( "rm", $"cannot remove '{p}': Is a directory" ) ); continue; }
			if ( IsInside( cwd, n ) ) { o.Append( Err( "rm", $"cannot remove '{p}': you are inside it" ) ); continue; }
			fs.Remove( n );
		}
	}

	static void Mv( VirtualFs fs, FsNode cwd, List<string> rest, StringBuilder o )
	{
		if ( rest.Count != 2 ) { o.Append( Err( "mv", "usage: mv <from> <to>" ) ); return; }
		var src = fs.Resolve( rest[0], cwd );
		if ( src is null ) { o.Append( Err( "mv", $"cannot stat '{rest[0]}': No such file or directory" ) ); return; }
		if ( src.Parent is null || src == fs.Home ) { o.Append( Err( "mv", $"cannot move '{rest[0]}'" ) ); return; }

		FsNode dir; string name;
		var dest = fs.Resolve( rest[1], cwd );
		if ( dest is not null && dest.IsDir ) { dir = dest; name = src.Name; }
		else (dir, name) = fs.ResolveParent( rest[1], cwd );

		if ( dir is null || !dir.IsDir ) { o.Append( Err( "mv", $"cannot move to '{rest[1]}': No such file or directory" ) ); return; }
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
		fs.Add( dir, src );
	}

	/// <summary>Is <paramref name="node"/> the folder <paramref name="dir"/> or inside it?</summary>
	static bool IsInside( FsNode node, FsNode dir )
	{
		for ( var n = node; n is not null; n = n.Parent ) if ( n == dir ) return true;
		return false;
	}

	static FsNode MakeNode( VirtualFs fs, FsNode cwd, string path, bool dir, string cmd, StringBuilder o )
	{
		var (parent, name) = fs.ResolveParent( path, cwd );
		if ( parent is null || !parent.IsDir ) { o.Append( Err( cmd, $"cannot create '{path}': No such file or directory" ) ); return null; }
		if ( VirtualFs.BadName( name ) is string bad ) { o.Append( Err( cmd, $"cannot create '{path}': {bad}" ) ); return null; }
		if ( fs.Full ) { o.Append( Err( cmd, $"cannot create '{path}': No space left on device" ) ); return null; }
		return fs.Add( parent, new FsNode { Name = name, IsDir = dir } );
	}

	static void Neofetch( StationComputer computer, VirtualFs fs, string user, StringBuilder o )
	{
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
		var title = $"[[green]][[bold]]{user}[[/]]@[[green]][[bold]]{computer.HostName}[[/]]";
		string[] info =
		{
			title,
			new string( '-', user.Length + computer.HostName.Length + 1 ),
			$"[[blue]][[bold]]OS[[/]]: StationOS x86_64",
			$"[[blue]][[bold]]Host[[/]]: {computer.Station?.DisplayName ?? "Station"} terminal",
			$"[[blue]][[bold]]Kernel[[/]]: 6.2.0-sbx",
			$"[[blue]][[bold]]Shell[[/]]: sh",
			$"[[blue]][[bold]]Files[[/]]: {fs.Root.Children.Count} in ~",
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
