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

	// ───────────────────────────── Host side: the disk and terminal sessions ─────────────────────────────

	VirtualFs _disk;
	readonly Dictionary<(Guid, int), ShellSession> _sessions = new();

	/// <summary>Host: the computer's disk (made on first use, wiped with the server).</summary>
	public VirtualFs Disk => _disk ??= VirtualFs.CreateDefault( HostName, Apps );

	/// <summary>Host: run <paramref name="line"/> in terminal <paramref name="session"/> of connection <paramref name="who"/>.</summary>
	public ShellResult RunCommand( Guid who, int session, string user, string line )
	{
		if ( !_sessions.TryGetValue( (who, session), out var s ) )
		{
			if ( _sessions.Count > 256 ) _sessions.Clear();   // old windows; folders just reset to ~
			_sessions[(who, session)] = s = new ShellSession();
		}
		return Shell.Run( this, s, user, line );
	}
}

/// <summary>A computer on a station: terminal, the global chat and the station's missions (<see cref="MissionsApp"/>).</summary>
[Title( "Station Computer" ), Category( "SpaceBox/Building" ), Icon( "computer" )]
public class StationComputer : Computer
{
	static readonly ComputerApps.Info[] _apps = { ComputerApps.Terminal, ComputerApps.Chat, ComputerApps.Missions };
	static readonly ComputerApps.Info[] _homeApps = { ComputerApps.Terminal, ComputerApps.Chat, ComputerApps.Missions, ComputerApps.HomeSecurity };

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
		: _house = StationHouse.In( Ship ).FirstOrDefault( h => h.Hall == Hall && h.Number == HouseNumber && h.Lockable );

	public override Ship MissionStation => Station;
}

/// <summary>
/// A ship's built-in computer: terminal, chat and the starmap, where you pick the jump destination (the jump itself is
/// K at the helm), and Missions while the ship is parked in a station's dock. The way to work with your ship beyond
/// flying it; more ship programs go here.
/// </summary>
[Title( "Ship Computer" ), Category( "SpaceBox/Building" ), Icon( "dns" )]
public class ShipComputer : Computer
{
	static readonly ComputerApps.Info[] _apps = { ComputerApps.Terminal, ComputerApps.Chat, ComputerApps.Starmap, ComputerApps.Missions };
	public override IReadOnlyList<ComputerApps.Info> Apps => _apps;

	public ShipComputer() => ComputerName = "";

	/// <summary>The ship's own name ("fighter") unless <see cref="Computer.ComputerName"/> is set.</summary>
	public override string HostName => Shell.UserName( string.IsNullOrWhiteSpace( ComputerName ) ? Ship?.DisplayName ?? "ship" : ComputerName );

	public override string HostDescription => $"{Ship?.DisplayName ?? "Ship"} flight computer";

	/// <summary>The station whose dock this ship is parked in, or null in open space.</summary>
	public override Ship MissionStation =>
		Ship.IsValid() && DockZone.Find( Scene, Ship.WorldPosition ) is DockZone d && d.Station != Ship ? d.Station : null;
}
