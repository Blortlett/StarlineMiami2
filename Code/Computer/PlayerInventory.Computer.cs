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
		else r = pc.RunCommand( Network.OwnerId, session, line );

		ReceiveShell( computer, session, r.Output ?? "", r.Cwd ?? "~", r.Clear, r.Launch ?? "", r.Exit, r.User ?? "", r.Host ?? "" );

		// The command may have changed this account's desktop (installed/removed a .exe): refresh the icons.
		if ( pc.AccountFor( Network.OwnerId ) is string acc )
			ReceiveDesktop( computer, string.Join( ",", pc.DesktopApps( acc ) ) );
	}

	[Rpc.Owner]
	void ReceiveShell( GameObject computer, int session, string output, string cwd, bool clear, string launch, bool exit, string user, string host )
	{
		computer?.GetComponent<Computer>()?.ReceiveShell( session, new ShellResult
		{
			Output = output, Cwd = cwd, Clear = clear, Launch = string.IsNullOrEmpty( launch ) ? null : launch, Exit = exit,
			User = user, Host = host,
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

/// <summary>Computer logins: the login screen asks the host which accounts a machine has and whether the player may
/// enter, and the host remembers who is logged in where (<see cref="Computer.SetLogin"/>).</summary>
public partial class PlayerInventory
{
	/// <summary>Ask the host for a computer's accounts. The host auto-logs you in if you own the machine, and marks each
	/// account you can enter without a password (yours, or one you've cracked).</summary>
	[Rpc.Host]
	public void RequestAccounts( GameObject computer )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var pc = computer?.GetComponent<Computer>();
		if ( !pc.IsValid() || !Near( Body, pc ) ) return;

		var who = Network.OwnerId;
		var net = StationNet.Of( Scene );
		var profile = pc.Profile;
		string key = net?.PlayerKeyOf( who ) ?? "";
		bool cracked = net?.Knows( key, profile.Ip ) ?? false;

		string autoUser = "";
		if ( pc.AutoLoginOwner( key ) && profile.Owner() is Account owner )
		{
			pc.ClaimForPlayer( key, Net.CallerName );
			pc.SetLogin( who, owner.User );
			autoUser = owner.User;
		}

		var lines = profile.Accounts.Select( a =>
		{
			bool known = a.IsGuest || (a.IsOwner && (pc.AutoLoginOwner( key ) || cracked));
			return $"{a.User}|{a.Persona}|{(a.IsOwner ? 1 : 0)}|{(a.IsGuest ? 1 : 0)}|{(known ? 1 : 0)}";
		} );
		string icons = autoUser.Length > 0 ? string.Join( ",", pc.DesktopApps( autoUser ) ) : "";
		ReceiveAccounts( computer, string.Join( "\n", lines ), autoUser, pc.HostName, profile.Ip, icons );
	}

	[Rpc.Owner]
	void ReceiveAccounts( GameObject computer, string encoded, string autoUser, string host, string ip, string icons )
	{
		computer?.GetComponent<Computer>()?.Desktop.ReceiveAccounts( encoded, autoUser, host, ip, icons );
	}

	/// <summary>Try to log into <paramref name="user"/> on a computer. Guest is open; the owner needs the password, which
	/// you'll have if you own the machine or have cracked it.</summary>
	[Rpc.Host]
	public void RequestLogin( GameObject computer, string user, string password )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var pc = computer?.GetComponent<Computer>();
		if ( !pc.IsValid() || !Near( Body, pc ) ) return;

		var who = Network.OwnerId;
		var net = StationNet.Of( Scene );
		var profile = pc.Profile;
		string key = net?.PlayerKeyOf( who ) ?? "";
		bool auto = pc.AutoLoginOwner( key );

		var acct = profile.Find( user );
		bool ok = acct is not null && (acct.IsGuest || auto || (net?.Knows( key, profile.Ip ) ?? false) || acct.Password == password);
		if ( ok && acct.IsOwner ) pc.ClaimForPlayer( key, Net.CallerName );
		if ( ok && acct.IsOwner && !auto ) MailServer.Fire( net?.PilotOf( who ), "hack_login" );
		if ( ok ) pc.SetLogin( who, acct.User );

		string icons = ok ? string.Join( ",", pc.DesktopApps( acct.User ) ) : "";
		ReceiveLogin( computer, ok, ok ? acct.User : "", pc.HostName, profile.Ip, icons );
	}

	[Rpc.Owner]
	void ReceiveLogin( GameObject computer, bool ok, string user, string host, string ip, string icons )
	{
		computer?.GetComponent<Computer>()?.Desktop.ReceiveLogin( ok, user, host, ip, icons );
	}

	/// <summary>Log out of a computer (closing its screen).</summary>
	[Rpc.Host]
	public void RequestLogoff( GameObject computer )
	{
		if ( !Net.CallerOwns( this ) ) return;
		computer?.GetComponent<Computer>()?.Logoff( Network.OwnerId );
	}

	[Rpc.Owner]
	void ReceiveDesktop( GameObject computer, string icons )
	{
		computer?.GetComponent<Computer>()?.Desktop.ReceiveDesktop( icons );
	}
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
		// Authorised if you own the house, or you're logged into its computer as the owner account (your own, or one you
		// cracked) - the same session check the terminal's `door` command uses.
		bool asOwner = pc.AccountFor( Network.OwnerId ) is string a && a == pc.Profile.Owner()?.User;
		if ( !asOwner && !locks.IsOwnedBy( house, body ) ) { Notify( "Access denied: only the owner can change the locks", true ); return; }
		locks.SetDoorLock( house, door, locked );
	}
}
