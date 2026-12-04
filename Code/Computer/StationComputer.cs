using System;

namespace SpaceBox;

/// <summary>
/// A computer on a station. E opens its screen (PlayerHud draws <see cref="ComputerScreen"/>): a desktop with a taskbar,
/// a start menu and windowed apps (terminal, chat).
///
/// The host keeps the computer's disk (<see cref="Disk"/>) and runs every terminal command against it
/// (<see cref="PlayerInventory.RequestShell"/>), so later systems (door locks, hacking) can trust it. Each player's
/// machine keeps only its own view: open windows and terminal scrollback (<see cref="Desktop"/>).
/// </summary>
[Title( "Station Computer" ), Category( "SpaceBox/Building" ), Icon( "computer" )]
public class StationComputer : Interactable
{
	/// <summary>The computer's name, as its prompt shows it (lower-cased), e.g. "Apartment04".</summary>
	[Property] public string ComputerName { get; set; } = "Apartment04";

	public StationComputer()
	{
		Prompt = "Use computer";
		Range = 120f;
	}

	/// <summary>Linux-style host name: "apartment04".</summary>
	public string HostName => Shell.UserName( ComputerName );

	public override string GetPrompt( PlayerCharacter character ) => character?.OpenComputer == this ? "Log off" : "Use computer";

	public override void Interact( PlayerCharacter character )
	{
		character.OpenComputer = character.OpenComputer == this ? null : this;
		if ( character.OpenComputer != this ) return;
		character.CloseMenus( except: this );
		if ( character.Player?.Inventory is PlayerInventory inv ) inv.IsOpen = false;
	}

	/// <summary>The station this computer is on.</summary>
	public Ship Station => Ship;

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
	public VirtualFs Disk => _disk ??= VirtualFs.CreateDefault( HostName );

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
