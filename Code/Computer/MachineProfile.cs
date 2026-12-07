using System;

namespace SpaceBox;

/// <summary>A login account on a computer. The <b>owner</b> is the resident (an NPC persona, or the player on a house
/// they own); <b>guest</b> is the open, limited account anyone gets. The password is what a hacker must obtain.</summary>
public sealed class Account
{
	/// <summary>Linux-style user name, e.g. "kowalski" or "guest".</summary>
	public string User;
	/// <summary>Display name shown on the login screen, e.g. "Jan Kowalski".</summary>
	public string Persona;
	/// <summary>The login password (guest has none).</summary>
	public string Password = "";
	public bool IsOwner;
	public bool IsGuest;

	/// <summary>This account's home folder path (<c>/home/&lt;user&gt;</c>).</summary>
	public string Home => "/home/" + User;
}

/// <summary>One line in a computer's access log: who logged in (or tried), from where, and when.</summary>
public readonly record struct AccessEntry( DateTime When, string SourceIp, string User, bool Ok );

/// <summary>
/// A computer's identity on the host: its network address, its login accounts and its disk, all generated
/// deterministically from a stable seed (a house's hall and number, else the machine's name) so the machine looks the
/// same every time the server starts. Built lazily beside the disk and kept in host memory; edits during a session are
/// lost on restart, but regeneration makes them reappear identical. Also keeps the access log that lets the police
/// trace an intrusion.
/// </summary>
public sealed class MachineProfile
{
	public Computer Computer { get; }
	/// <summary>This machine's address, e.g. "10.2.0.14".</summary>
	public string Ip { get; private set; }
	/// <summary>The subnet label, e.g. "10.2" (a district). Two machines share a subnet when these match.</summary>
	public string Subnet { get; private set; }
	public List<Account> Accounts { get; } = new();
	public VirtualFs Disk { get; private set; }
	public List<AccessEntry> Log { get; } = new();

	/// <summary>The disk node the log is written to (<c>/var/log/auth.log</c>): the resident owns it, so a hacker logged
	/// in as the owner can read it — or delete it to cover their tracks.</summary>
	FsNode _authLog;

	/// <summary>The player key (<see cref="HouseLocks.PlayerKey"/>) whose home this machine is, once claimed; "" for an
	/// NPC machine.</summary>
	public string ClaimedBy { get; private set; } = "";

	/// <summary>The resident account (an NPC persona, or the player on a claimed machine).</summary>
	public Account Owner() => Accounts.FirstOrDefault( a => a.IsOwner );
	public Account Guest => Accounts.FirstOrDefault( a => a.IsGuest );
	public Account Find( string user ) => Accounts.FirstOrDefault( a => a.User == user );

	// ───────────────────────────── Names (seeded) ─────────────────────────────

	static readonly string[] First =
	{
		"Jan", "Mara", "Ivo", "Lena", "Oskar", "Nadia", "Piotr", "Yuki", "Dmitri", "Suki",
		"Rafe", "Bela", "Kato", "Mina", "Gus", "Tari", "Viktor", "Esme", "Hale", "Zuri",
	};
	static readonly string[] Last =
	{
		"Kowalski", "Vance", "Okafor", "Reyes", "Novak", "Haines", "Sato", "Petrov", "Adeyemi", "Brandt",
		"Cole", "Mazur", "Dubois", "Khan", "Serrano", "Falk", "Ortega", "Lindqvist", "Nair", "Voss",
	};
	const string PwChars = "abcdefghjkmnpqrstuvwxyz23456789";   // no lookalikes

	// ───────────────────────────── Build ─────────────────────────────

	MachineProfile( Computer computer ) => Computer = computer;

	/// <summary>Build a machine's profile from its seed. Deterministic: same machine, same result.</summary>
	public static MachineProfile Build( Computer computer )
	{
		var p = new MachineProfile( computer );
		var rng = new Random( Seed( computer ) );

		// Address: district decides the subnet; the house number (or seed) the host part.
		(string sub, int host) = Address( computer, rng );
		p.Subnet = sub;
		p.Ip = $"{sub}.0.{host}";

		// Accounts: a seeded owner persona and the open guest.
		string first = First[rng.Next( First.Length )];
		string last = Last[rng.Next( Last.Length )];
		string user = Shell.UserName( first + last[..1] );
		p.Accounts.Add( new Account { User = user, Persona = $"{first} {last}", IsOwner = true, Password = Password( rng ) } );
		p.Accounts.Add( new Account { User = "guest", Persona = "Guest", IsGuest = true } );

		p.Disk = BuildDisk( p );
		return p;
	}

	static int Seed( Computer c )
	{
		string key = c is StationComputer { Hall: { Length: > 0 } sc } s ? $"{sc}#{s.HouseNumber}"
			: !string.IsNullOrWhiteSpace( c.ComputerName ) ? c.ComputerName
			: c.HostName;
		int h = 17;
		foreach ( var ch in key ) h = h * 31 + ch;
		return h;
	}

	static (string Subnet, int Host) Address( Computer c, Random rng )
	{
		string hall = (c as StationComputer)?.Hall ?? "";
		string sub = hall switch
		{
			"Ring NW" => "10.1",
			"Ring SE" => "10.2",
			"Ring NE" => "10.3",
			"Ring SW" => "10.4",
			_ => "10.9",
		};
		int host = c is StationComputer { Hall: { Length: > 0 }, HouseNumber: var n } && n is > 0 and < 254
			? n : rng.Next( 2, 250 );
		return (sub, host);
	}

	static string Password( Random rng )
	{
		Span<char> cs = stackalloc char[8];
		for ( int i = 0; i < cs.Length; i++ ) cs[i] = PwChars[rng.Next( PwChars.Length )];
		return new string( cs );
	}

	/// <summary>The disk: root, /apps with the machine's programs, /home with a folder per account, and each account's
	/// Desktop of <c>.exe</c> shortcuts. System nodes are owned by root and public; a home belongs to its account.</summary>
	static VirtualFs BuildDisk( MachineProfile p )
	{
		var fs = new VirtualFs();
		var r = fs.Root;

		var apps = fs.Add( r, Dir( "apps", VirtualFs.Root_, pub: true ) );
		foreach ( var app in p.Computer.Apps )
			fs.Add( apps, new FsNode { Name = app.Id, App = app.Id, Owner = VirtualFs.Root_, Public = true, Content = $"ELF {app.Title.ToLowerInvariant()}" } );

		var home = fs.Add( r, Dir( "home", VirtualFs.Root_, pub: true ) );
		foreach ( var acct in p.Accounts )
		{
			var h = fs.Add( home, Dir( acct.User, acct.User, pub: false ) );
			var desktop = fs.Add( h, Dir( "Desktop", acct.User, pub: false ) );
			foreach ( var app in p.Computer.Apps )
				fs.Add( desktop, Shortcut( app, acct.User ) );
			if ( acct.IsOwner )
				fs.Add( h, new FsNode { Name = "notes.txt", Owner = acct.User, Content = $"// {acct.Persona}'s machine\nremember to change the password one of these days." } );
		}

		fs.Add( r, new FsNode
		{
			Name = "readme.txt", Owner = VirtualFs.Root_, Public = true,
			Content = $"StationOS on {p.Computer.HostName} ({p.Ip}).\n\nType 'help' for commands. Programs live in /apps; your desktop shortcuts are in ~/Desktop.\nGuests can look around but can't open another user's files.",
		} );

		// The access log, owned by the resident (the owner account), under /var/log.
		var var_ = fs.Add( r, Dir( "var", VirtualFs.Root_, pub: true ) );
		var log = fs.Add( var_, Dir( "log", VirtualFs.Root_, pub: true ) );
		var ownerUser = p.Owner()?.User ?? VirtualFs.Root_;
		p._authLog = fs.Add( log, new FsNode { Name = "auth.log", Owner = ownerUser, Content = "" } );
		return fs;
	}

	static FsNode Dir( string name, string owner, bool pub ) => new() { Name = name, IsDir = true, Owner = owner, Public = pub };

	static FsNode Shortcut( ComputerApps.Info app, string owner ) =>
		new() { Name = app.Id + ".exe", App = app.Id, Owner = owner, Content = $"shortcut -> /apps/{app.Id}" };

	// ───────────────────────────── Ownership ─────────────────────────────

	/// <summary>Make this the home machine of the player <paramref name="playerKey"/>: the owner account becomes theirs
	/// and the dev <c>hacktool.exe</c> is installed on its desktop. Idempotent.</summary>
	public void Claim( string playerKey, string displayName )
	{
		if ( ClaimedBy == playerKey || Owner() is not Account owner ) return;
		ClaimedBy = playerKey;
		owner.Persona = string.IsNullOrWhiteSpace( displayName ) ? owner.Persona : displayName;

		// A visible, deletable skeleton-key tool, owned by the player: /apps/hacktool + a desktop shortcut.
		var fs = Disk;
		if ( fs.Resolve( "/apps/hacktool", fs.Root ) is null && fs.Resolve( "/apps", fs.Root ) is { IsDir: true } apps )
			fs.Add( apps, new FsNode { Name = "hacktool", App = ComputerApps.Hacktool.Id, Owner = owner.User, Public = true, Content = "ELF hacktool" } );
		if ( fs.Resolve( owner.Home + "/Desktop", fs.Root ) is { IsDir: true } desktop && !desktop.Children.ContainsKey( "hacktool.exe" ) )
			fs.Add( desktop, Shortcut( ComputerApps.Hacktool, owner.User ) );
	}

	// ───────────────────────────── Logging ─────────────────────────────

	const int MaxLog = 64;

	/// <summary>Record a login (or attempt) from <paramref name="sourceIp"/>. This is what a sysadmin — or the police —
	/// would read to find who got in.</summary>
	public void Record( string sourceIp, string user, bool ok )
	{
		Log.Add( new AccessEntry( DateTime.Now, sourceIp, user, ok ) );
		if ( Log.Count > MaxLog ) Log.RemoveRange( 0, Log.Count - MaxLog );
		if ( _authLog is { Parent: not null } ) _authLog.Content = LogText();   // null once the player rm'd it
	}

	/// <summary>The access log as text (newest last), for <c>cat /var/log/auth.log</c>.</summary>
	public string LogText() => Log.Count == 0 ? "(empty)"
		: string.Join( "\n", Log.Select( e => $"{e.When:MMM dd HH:mm:ss} login {(e.Ok ? "accepted" : "FAILED")} user={e.User} from={e.SourceIp}" ) );
}
