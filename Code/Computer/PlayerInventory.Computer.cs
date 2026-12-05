namespace SpaceBox;

/// <summary>Station computers: terminal commands and the global chat go to the host, which answers the caller (or, for chat,
/// everyone).</summary>
public partial class PlayerInventory
{
	/// <summary>Run a command line in terminal <paramref name="session"/> of a computer you're standing at.</summary>
	[Rpc.Host]
	public void RequestShell( GameObject computer, int session, string line )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var pc = computer?.GetComponent<Computer>();
		if ( !pc.IsValid() ) return;

		ShellResult r;
		if ( !Near( Body, pc ) ) r = new ShellResult { Output = "[[red]]connection lost: walk up to the computer[[/]]", Cwd = "~" };
		else r = pc.RunCommand( Network.OwnerId, session, Shell.UserName( Net.CallerName ), line );

		ReceiveShell( computer, session, r.Output ?? "", r.Cwd ?? "~", r.Clear, r.Launch ?? "", r.Exit );
	}

	[Rpc.Owner]
	void ReceiveShell( GameObject computer, int session, string output, string cwd, bool clear, string launch, bool exit )
	{
		computer?.GetComponent<Computer>()?.ReceiveShell( session, new ShellResult
		{
			Output = output, Cwd = cwd, Clear = clear, Launch = string.IsNullOrEmpty( launch ) ? null : launch, Exit = exit,
		} );
	}

	/// <summary>Ask the host for the last hour of chat (when the chat app opens).</summary>
	[Rpc.Host]
	public void RequestChatHistory()
	{
		if ( !Net.CallerOwns( this ) ) return;
		ReceiveChatHistory( ChatRelay.Encode( ChatRelay.HostLog( Scene ) ) );
	}

	[Rpc.Owner]
	void ReceiveChatHistory( string encoded ) => ChatRelay.ReceiveHistory( ChatRelay.Decode( encoded ) );

	/// <summary>Say something in the global chat (from a computer).</summary>
	[Rpc.Host]
	public void RequestChatSend( string text )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var body = Body;
		if ( !Scene.GetAllComponents<Computer>().Any( c => Near( body, c ) ) ) { Notify( "Chat needs a computer", true ); return; }

		var msg = ChatRelay.Post( Scene, Network.OwnerId, Net.CallerName, text, out var why );
		if ( msg is null ) { if ( why is not null ) Notify( why, true ); return; }
		foreach ( var inv in Scene.GetAllComponents<PlayerInventory>() )
			inv.ReceiveChat( msg.Time, msg.Name, msg.Text );
	}

	[Rpc.Owner]
	void ReceiveChat( long time, string name, string text ) => ChatRelay.Receive( new ChatMessage( time, name, text ) );
}

/// <summary>Home security: a house computer's door locks.</summary>
public partial class PlayerInventory
{
	/// <summary>Lock or unlock outside doorway <paramref name="door"/> of the house <paramref name="computer"/> is in.
	/// Only the house's owner, standing at its computer.</summary>
	[Rpc.Host]
	public void RequestDoorLock( GameObject computer, int door, bool locked )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var pc = computer?.GetComponent<StationComputer>();
		var house = pc?.House;
		var locks = HouseLocks.Of( Scene );
		if ( !pc.IsValid() || !house.IsValid() || locks is null || !house.IsOutsideDoor( door ) ) return;
		var body = Body;
		if ( !Near( body, pc ) ) { Notify( "Walk up to the computer", true ); return; }
		if ( !locks.IsOwnedBy( house, body ) ) { Notify( "Access denied: only the owner can change the locks", true ); return; }
		locks.SetDoorLock( house, door, locked );
	}
}
