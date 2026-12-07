using System;

namespace SpaceBox;

/// <summary>Mail: the Mail program asks the host for the inbox of whoever it's logged in as (<see cref="MailServer"/>).</summary>
public partial class PlayerInventory
{
	/// <summary>Ask for the inbox the Mail program on <paramref name="computer"/> shows you.</summary>
	[Rpc.Host]
	public void RequestMail( GameObject computer )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var pc = computer?.GetComponent<Computer>();
		if ( !pc.IsValid() || !Near( Body, pc ) ) return;
		var box = MailServer.Of( Scene )?.BoxFor( pc, Network.OwnerId, out _ );
		ReceiveMail( computer, box is null ? "" : MailServer.Encode( box ) );
	}

	[Rpc.Owner]
	void ReceiveMail( GameObject computer, string encoded ) => computer?.GetComponent<Computer>()?.Desktop.Mail.Receive( encoded );

	/// <summary>You opened email <paramref name="id"/> in the Mail program on <paramref name="computer"/>.</summary>
	[Rpc.Host]
	public void RequestMailRead( GameObject computer, int id )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var pc = computer?.GetComponent<Computer>();
		if ( !pc.IsValid() || !Near( Body, pc ) ) return;
		MailServer.Of( Scene )?.MarkRead( pc, Network.OwnerId, id );
	}

	/// <summary>Host → owner: new mail arrived; any open Mail program refreshes.</summary>
	[Rpc.Owner]
	public void MailChanged() => MailClient.Stale++;

	/// <summary>Host → owner: your running mail quest chains, for the quest log.</summary>
	[Rpc.Owner]
	public void SendMailQuests( string encoded ) => MailClient.ReceiveQuests( encoded );
}

/// <summary>The local player's mail state that isn't tied to one computer: new-mail pings and mail quests.</summary>
public static class MailClient
{
	/// <summary>Bumped when the host says new mail came in (open Mail windows refetch).</summary>
	public static int Stale;

	public sealed record QuestView( string Id, string From, string Title, string[] Objectives, int Step, int Reward );

	/// <summary>Your running mail quests (from the host), shown in the quest log beside board contracts.</summary>
	public static List<QuestView> Quests { get; private set; } = new();

	/// <summary>Forget the last session's state (a new local player: statics outlive play sessions).</summary>
	public static void Reset()
	{
		Quests = new();
		Stale++;
	}

	public static void ReceiveQuests( string encoded )
	{
		Quests = (encoded ?? "").Split( MailServer.RecordSep, StringSplitOptions.RemoveEmptyEntries ).Select( r =>
		{
			var f = r.Split( MailServer.FieldSep );
			return new QuestView( f[0], f.ElementAtOrDefault( 1 ) ?? "", f.ElementAtOrDefault( 2 ) ?? "",
				(f.ElementAtOrDefault( 3 ) ?? "").Split( '\n' ),
				int.TryParse( f.ElementAtOrDefault( 4 ), out var s ) ? s : 0,
				int.TryParse( f.ElementAtOrDefault( 5 ), out var rw ) ? rw : 0 );
		} ).ToList();
	}
}

/// <summary>One email as the Mail program shows it.</summary>
public sealed record MailItem( int Id, string From, string Subject, string Body, DateTime When, bool Quest )
{
	public bool Read { get; set; }
}

/// <summary>The Mail program's view of one computer's inbox (client side; <see cref="ComputerDesktop.Mail"/>).</summary>
public sealed class MailView
{
	readonly ComputerDesktop _desktop;
	public MailView( ComputerDesktop desktop ) => _desktop = desktop;

	public string Address { get; private set; } = "";
	public List<MailItem> Items { get; private set; } = new();
	public int SelectedId { get; set; }
	public MailItem Selected => Items.FirstOrDefault( m => m.Id == SelectedId );
	/// <summary>Have we had an answer since the last request?</summary>
	public bool Loaded { get; private set; }
	public int Version { get; private set; }
	public int Unread => Items.Count( m => !m.Read );

	int _seenStale = -1;

	/// <summary>Ask the host for the inbox (on open, and whenever new mail is announced).</summary>
	public void Refresh( bool force = false )
	{
		if ( !force && _seenStale == MailClient.Stale ) return;
		_seenStale = MailClient.Stale;
		if ( PlayerPilot.Local?.Inventory is PlayerInventory inv ) inv.RequestMail( _desktop.Computer.GameObject );
	}

	public void Receive( string encoded )
	{
		var recs = (encoded ?? "").Split( MailServer.RecordSep );
		Address = recs.Length > 0 ? recs[0] : "";
		Items = recs.Skip( 1 ).Select( r =>
		{
			var f = r.Split( MailServer.FieldSep );
			if ( f.Length < 7 || !int.TryParse( f[0], out var id ) ) return null;
			var when = long.TryParse( f[4], out var t ) ? new DateTime( t ) : DateTime.Now;
			return new MailItem( id, f[1], f[2], f[3], when, f[6] == "1" ) { Read = f[5] == "1" };
		} ).Where( m => m is not null ).ToList();
		Loaded = true;
		Version++;
	}

	public void Open( MailItem m )
	{
		if ( m is null ) return;
		SelectedId = m.Id;
		if ( !m.Read )
		{
			m.Read = true;
			if ( PlayerPilot.Local?.Inventory is PlayerInventory inv ) inv.RequestMailRead( _desktop.Computer.GameObject, m.Id );
		}
		Version++;
	}

	/// <summary>Forget it all (logged off: next login may be a different account).</summary>
	public void Reset()
	{
		Items = new();
		Address = "";
		SelectedId = 0;
		Loaded = false;
		_seenStale = -1;
		Version++;
	}
}
