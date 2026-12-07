using System;

namespace SpaceBox;

/// <summary>
/// A computer you can walk up to. E opens its screen (PlayerHud draws <see cref="ComputerScreen"/>): a desktop with a
/// taskbar, a start menu and windowed programs. Each kind of computer says which programs it has (<see cref="Apps"/>):
/// <see cref="StationComputer"/> (terminal, chat, missions) and <see cref="ShipComputer"/> (terminal, chat, starmap,
/// missions).
///
/// The host keeps the computer's disk (<see cref="Disk"/>) and runs every terminal command against it
/// (<see cref="PlayerInventory.RequestShell"/>), so later systems (door locks, hacking) can trust it. Each player's
/// machine keeps only its own view: open windows and terminal scrollback (<see cref="Desktop"/>).
/// </summary>
public abstract class Computer : Interactable
{
	/// <summary>The computer's name, as its prompt shows it (lower-cased), e.g. "Apartment04".</summary>
	[Property] public string ComputerName { get; set; } = "Apartment04";

	protected Computer()
	{
		Prompt = "Use computer";
		Range = 120f;
	}

	/// <summary>The programs on this computer, in desktop and start-menu order. Each gets a file in /apps.</summary>
	public abstract IReadOnlyList<ComputerApps.Info> Apps { get; }

	/// <summary>What neofetch calls the machine, e.g. "Haven Station terminal".</summary>
	public virtual string HostDescription => $"{Ship?.DisplayName ?? "Station"} terminal";

	/// <summary>Linux-style host name: "apartment04".</summary>
	public virtual string HostName => Shell.UserName( ComputerName );

	public bool Has( ComputerApps.Info app ) => app is not null && Apps.Contains( app );

	/// <summary>The station whose contracts the Missions program lists (<see cref="MissionsApp"/>), or null when there's
	/// none to reach from here.</summary>
	public virtual Ship MissionStation => null;

	public override string GetPrompt( PlayerCharacter character ) => character?.OpenComputer == this ? "Log off" : "Use computer";

	public override void Interact( PlayerCharacter character )
	{
		character.OpenComputer = character.OpenComputer == this ? null : this;
		if ( character.OpenComputer != this ) return;
		character.CloseMenus( except: this );
		if ( character.Player?.Inventory is PlayerInventory inv ) inv.IsOpen = false;
	}

	// ───────────────────────────── Client side: this machine's view ─────────────────────────────

	ComputerDesktop _desktop;

	/// <summary>The local player's desktop on this computer (windows, terminals). Kept while you walk away.</summary>
	public ComputerDesktop Desktop => _desktop ??= new ComputerDesktop( this );

	/// <summary>A reply to a command (<see cref="PlayerInventory.ReceiveShell"/>).</summary>
	public void ReceiveShell( int session, ShellResult result ) => Desktop.ReceiveShell( session, result );

	// ───────────────────────────── Host side: identity, logins and terminal sessions ─────────────────────────────

	MachineProfile _profile;
	readonly Dictionary<(Guid, int), ShellSession> _sessions = new();
	readonly Dictionary<Guid, string> _loggedIn = new();   // connection -> account user

	/// <summary>Host: the machine's seeded identity (accounts, address, disk, logs). Built on first use.</summary>
	public MachineProfile Profile => _profile ??= MachineProfile.Build( this );

	/// <summary>Host: the computer's disk.</summary>
	public VirtualFs Disk => Profile.Disk;

	/// <summary>Host: the account connection <paramref name="who"/> is logged in as here, or null.</summary>
	public string AccountFor( Guid who ) => _loggedIn.TryGetValue( who, out var u ) ? u : null;

	/// <summary>Should the player with key <paramref name="key"/> be logged straight in as the owner (skipping the login
	/// screen)? A house computer of a house they own, or any ship computer (your own ship).</summary>
	public virtual bool AutoLoginOwner( string key ) => false;

	/// <summary>Make this the player's machine when they own-login (persona + the dev hacktool). Only house computers do
	/// this; the base does nothing.</summary>
	public virtual void ClaimForPlayer( string key, string displayName ) { }

	/// <summary>The app ids whose <c>.exe</c> shortcut sits on <paramref name="user"/>'s desktop (drives the icon grid).</summary>
	public List<string> DesktopApps( string user )
	{
		var fs = Disk;
		var home = fs.HomeOf( user );
		var desk = fs.Resolve( home.Path + "/Desktop", fs.Root, home );
		if ( desk is not { IsDir: true } ) return new();
		return desk.Children.Values
			.Where( n => n.IsExecutable && VirtualFs.CanRead( n, user ) && ComputerApps.Get( n.App ) is not null )
			.Select( n => n.App ).ToList();
	}

	/// <summary>Host: log connection <paramref name="who"/> in as <paramref name="user"/> and start its terminals fresh.</summary>
	public void SetLogin( Guid who, string user )
	{
		_loggedIn[who] = user;
		ClearSessions( who );
	}

	/// <summary>Host: log connection <paramref name="who"/> out.</summary>
	public void Logoff( Guid who )
	{
		_loggedIn.Remove( who );
		ClearSessions( who );
	}

	void ClearSessions( Guid who )
	{
		foreach ( var key in _sessions.Keys.Where( k => k.Item1 == who ).ToList() ) _sessions.Remove( key );
	}

	/// <summary>Host: run <paramref name="line"/> in terminal <paramref name="session"/> of connection <paramref name="who"/>,
	/// as the account they're logged in as.</summary>
	public ShellResult RunCommand( Guid who, int session, string line )
	{
		var account = AccountFor( who );
		if ( account is null ) return new ShellResult { Output = "[[red]]not logged in[[/]]", Cwd = "~" };
		if ( !_sessions.TryGetValue( (who, session), out var s ) )
		{
			if ( _sessions.Count > 256 ) _sessions.Clear();   // old windows; folders just reset to ~
			_sessions[(who, session)] = s = new ShellSession();
		}
		return Shell.Run( this, s, account, who, line );
	}
}

/// <summary>A computer on a station: terminal, the global chat and the station's missions (<see cref="MissionsApp"/>).</summary>
[Title( "Station Computer" ), Category( "SpaceBox/Building" ), Icon( "computer" )]
public class StationComputer : Computer
{
	static readonly ComputerApps.Info[] _apps = { ComputerApps.Terminal, ComputerApps.Mail, ComputerApps.Chat, ComputerApps.Missions };
	static readonly ComputerApps.Info[] _homeApps = { ComputerApps.Terminal, ComputerApps.Mail, ComputerApps.Chat, ComputerApps.Missions, ComputerApps.HomeSecurity };

	/// <summary>A house's computer also has Home Security (its door locks).</summary>
	public override IReadOnlyList<ComputerApps.Info> Apps => House.IsValid() ? _homeApps : _apps;

	/// <summary>The station this computer is on.</summary>
	public Ship Station => Ship;

	/// <summary>A house computer's house: its ring hall and number (written by Tools/setup_station.py; empty = not in a house).</summary>
	[Property] public string Hall { get; set; }
	[Property] public int HouseNumber { get; set; }

	StationHouse _house;

	/// <summary>The lived-in house this is the computer of, or null (the hub's computer).</summary>
	public StationHouse House => _house.IsValid() || string.IsNullOrEmpty( Hall ) ? _house
		: _house = StationHouse.In( Ship ).FirstOrDefault( h => h.Hall == Hall && h.Number == HouseNumber && h.IsLived );

	public override Ship MissionStation => Station;

	/// <summary>Does the player with key <paramref name="key"/> own this house?</summary>
	public bool OwnsHouse( string key ) =>
		!string.IsNullOrEmpty( key ) && House.IsValid() && HouseLocks.Of( Scene )?.OwnerOf( House ) == key;

	public override bool AutoLoginOwner( string key ) => OwnsHouse( key );

	public override void ClaimForPlayer( string key, string displayName )
	{
		if ( OwnsHouse( key ) ) Profile.Claim( key, displayName );
	}
}

/// <summary>
/// A ship's built-in computer: terminal, chat and the starmap, where you pick the jump destination (the jump itself is
/// K at the helm), and Missions while the ship is parked in a station's dock. The way to work with your ship beyond
/// flying it; more ship programs go here.
/// </summary>
[Title( "Ship Computer" ), Category( "SpaceBox/Building" ), Icon( "dns" )]
public class ShipComputer : Computer
{
	static readonly ComputerApps.Info[] _apps = { ComputerApps.Terminal, ComputerApps.Mail, ComputerApps.Chat, ComputerApps.Starmap, ComputerApps.Missions };
	public override IReadOnlyList<ComputerApps.Info> Apps => _apps;

	public ShipComputer() => ComputerName = "";

	/// <summary>The ship's own name ("fighter") unless <see cref="Computer.ComputerName"/> is set.</summary>
	public override string HostName => Shell.UserName( string.IsNullOrWhiteSpace( ComputerName ) ? Ship?.DisplayName ?? "ship" : ComputerName );

	public override string HostDescription => $"{Ship?.DisplayName ?? "Ship"} flight computer";

	/// <summary>The station whose dock this ship is parked in, or null in open space.</summary>
	public override Ship MissionStation =>
		Ship.IsValid() && DockZone.Find( Scene, Ship.WorldPosition ) is DockZone d && d.Station != Ship ? d.Station : null;

	/// <summary>Your ship's own computer: whoever opens it is logged straight in (ships aren't hackable yet).</summary>
	public override bool AutoLoginOwner( string key ) => true;
}
