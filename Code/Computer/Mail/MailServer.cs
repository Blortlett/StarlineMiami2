using System;
using System.Text;

namespace SpaceBox;

/// <summary>One email in an inbox (host side).</summary>
public sealed class Mail
{
	public int Id;
	public string From;
	public string Subject;
	public string Body;
	public DateTime When;
	public bool Read;
	/// <summary>Sent by a story chain (the list marks it).</summary>
	public bool Quest;
}

/// <summary>An email account: an address and its inbox (host side).</summary>
public sealed class Mailbox
{
	public string Address;
	/// <summary>The reader's full name, for <c>{name}</c> in mail text.</summary>
	public string Name;
	public List<Mail> Inbox { get; } = new();
	int _next = 1;

	public Mail Add( string from, string subject, string body, DateTime when, bool quest )
	{
		var m = new Mail { Id = _next++, From = from ?? "", Subject = subject ?? "", Body = body ?? "", When = when, Quest = quest };
		Inbox.Add( m );
		return m;
	}

	public string Fill( string text ) => (text ?? "")
		.Replace( "{name}", Name ?? "" )
		.Replace( "{first}", (Name ?? "").Split( ' ' )[0] )
		.Replace( "{address}", Address ?? "" );
}

/// <summary>
/// The station's mail service, host side. Every player gets a <b>qmail</b> account the first time the host sees them,
/// named after their Steam name at that moment (<c>John@qmail.com</c>; never renamed later). Every NPC machine's resident
/// has an inbox too, dealt seeded filler from the <see cref="MailPack"/> filler pool, which a player reads by logging in
/// as that resident (cracking them). Story chains (<see cref="MailPackKind.Chain"/> packs) run per player: this system
/// sends each step's email, watches its <see cref="MailEntry.Done"/> condition, pays the reward and moves on.
///
/// Nothing is saved: like the rest of the computers, mail lives in host memory and resets when the server restarts.
/// Game code reports story events with <see cref="Fire"/>.
/// </summary>
public sealed class MailServer : GameObjectSystem
{
	public const string Domain = "qmail.com";

	public MailServer( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 30, Tick, "MailServer" );
	}

	public static MailServer Of( Scene scene ) => scene?.GetSystem<MailServer>();

	/// <summary>One player's mail: their account and where they are in each chain.</summary>
	sealed class PlayerMail
	{
		public Mailbox Box;
		public readonly Dictionary<string, ChainRun> Chains = new();
		public readonly HashSet<string> Finished = new();
	}

	sealed class ChainRun
	{
		public MailPack Pack;
		/// <summary>Index of the email that's out (its condition is being watched); -1 = first not sent yet.</summary>
		public int Step = -1;
		/// <summary>The id of the step's email in the inbox (for <c>read</c>).</summary>
		public int MailId;
		/// <summary>When the next email goes out (after a step is done).</summary>
		public float SendAt;
		/// <summary>The player has taken on the current step: they read its email (a step with no objective is taken on as
		/// soon as it arrives). Until then its condition isn't watched and it isn't in the quest log.</summary>
		public bool Accepted;
		/// <summary>Credits when the step was taken on (for <c>earn</c>).</summary>
		public int CreditsAtStart;
		/// <summary>Events fired since the step was taken on.</summary>
		public readonly HashSet<string> Events = new();
		public bool Waiting => Step < 0 || SendAt > 0;
	}

	readonly Dictionary<string, PlayerMail> _players = new();   // player key -> mail
	readonly Dictionary<string, Mailbox> _npc = new();          // machine ip -> resident's inbox
	readonly HashSet<string> _addresses = new( StringComparer.OrdinalIgnoreCase );

	// ───────────────────────────── Packs ─────────────────────────────

	static IEnumerable<MailPack> Packs => ResourceLibrary.GetAll<MailPack>().Where( p => p is not null );
	static IEnumerable<MailPack> Chains => Packs.Where( p => p.Kind == MailPackKind.Chain && p.Messages.Count > 0 );

	// ───────────────────────────── Accounts ─────────────────────────────

	/// <summary>Host: the player's mail account, made (and auto-start chains begun) the first time.</summary>
	Mailbox PlayerBox( PlayerPilot pilot ) => Player( pilot )?.Box;

	PlayerMail Player( PlayerPilot pilot )
	{
		var key = HouseLocks.PlayerKey( pilot );
		if ( string.IsNullOrEmpty( key ) ) return null;
		if ( _players.TryGetValue( key, out var pm ) ) return pm;

		string name = pilot.Network.Owner?.DisplayName;
		if ( string.IsNullOrWhiteSpace( name ) ) name = Sandbox.Utility.Steam.PersonaName ?? "player";
		pm = new PlayerMail { Box = new Mailbox { Name = name, Address = UniqueAddress( LocalPart( name ), Domain ) } };
		_players[key] = pm;
		foreach ( var chain in Chains.Where( c => c.AutoStart ) ) Start( pm, chain );
		return pm;
	}

	/// <summary>"John Smith!" → "JohnSmith" (keeps case, as Steam shows it).</summary>
	static string LocalPart( string name )
	{
		var sb = new StringBuilder();
		foreach ( var ch in name ?? "" )
			if ( char.IsAsciiLetterOrDigit( ch ) || ch is '.' or '_' or '-' ) sb.Append( ch );
		var s = sb.ToString().Trim( '.' );
		return s.Length == 0 ? "user" : s.Length > 24 ? s[..24] : s;
	}

	string UniqueAddress( string local, string domain )
	{
		string addr = $"{local}@{domain}";
		for ( int n = 2; _addresses.Contains( addr ); n++ ) addr = $"{local}{n}@{domain}";
		_addresses.Add( addr );
		return addr;
	}

	/// <summary>Host: the resident's inbox on an NPC machine, seeded from the machine so it's the same every run.</summary>
	Mailbox NpcBox( Computer pc )
	{
		var profile = pc.Profile;
		if ( _npc.TryGetValue( profile.Ip, out var box ) ) return box;
		var owner = profile.Owner();
		int seed = 7;
		foreach ( var ch in profile.Ip + owner?.User ) seed = seed * 31 + ch;
		var rng = new Random( seed );

		string[] domains = { "stationmail.net", "ringlink.org", "voidpost.io", "qmail.com", "habnet.co" };
		box = new Mailbox { Name = owner?.Persona ?? "Resident" };
		var parts = (owner?.Persona ?? "resident").ToLowerInvariant().Split( ' ' );
		box.Address = UniqueAddress( parts.Length > 1 ? $"{parts[0]}.{parts[^1]}" : parts[0], domains[rng.Next( domains.Length )] );
		_npc[profile.Ip] = box;

		// Deal 4-9 filler emails, weighted, no repeats, spread over the last few weeks.
		var pool = Packs.Where( p => p.Kind == MailPackKind.Filler ).SelectMany( p => p.Messages ).Where( m => m is not null ).ToList();
		int count = Math.Min( pool.Count, rng.Next( 4, 10 ) );
		var now = DateTime.Now;
		var picked = new List<MailEntry>();
		for ( int i = 0; i < count; i++ )
		{
			float total = pool.Sum( m => MathF.Max( 0.01f, m.Weight ) );
			float roll = (float)rng.NextDouble() * total;
			var pick = pool[^1];
			foreach ( var m in pool ) { roll -= MathF.Max( 0.01f, m.Weight ); if ( roll <= 0 ) { pick = m; break; } }
			pool.Remove( pick );
			picked.Add( pick );
		}
		var times = picked.Select( _ => now - TimeSpan.FromMinutes( rng.Next( 30, 60 * 24 * 21 ) ) ).OrderBy( t => t ).ToList();
		for ( int i = 0; i < picked.Count; i++ )
		{
			var m = box.Add( box.Fill( picked[i].From ), box.Fill( picked[i].Subject ), box.Fill( picked[i].Body ), times[i], false );
			m.Read = rng.NextDouble() < 0.6;   // residents read most of theirs
		}
		return box;
	}

	/// <summary>Host: the inbox the Mail program shows connection <paramref name="who"/> on <paramref name="pc"/>.
	/// Logged in as the resident of an NPC house (you cracked it) = their inbox; anything else = your own.</summary>
	public Mailbox BoxFor( Computer pc, Guid who, out bool own )
	{
		own = false;
		var account = pc.AccountFor( who );
		if ( account is null ) return null;
		var profile = pc.Profile;
		if ( pc is StationComputer sc && sc.House.IsValid() && string.IsNullOrEmpty( profile.ClaimedBy ) && account == profile.Owner()?.User )
			return NpcBox( pc );
		own = true;
		return PlayerBox( StationNet.Of( Scene )?.PilotOf( who ) );
	}

	// ───────────────────────────── Reading ─────────────────────────────

	/// <summary>Host: mark an email read (and complete a <c>read</c> step if it's the one being waited on).</summary>
	public void MarkRead( Computer pc, Guid who, int id )
	{
		var box = BoxFor( pc, who, out bool own );
		var mail = box?.Inbox.FirstOrDefault( m => m.Id == id );
		if ( mail is null || mail.Read ) return;
		mail.Read = true;
		if ( own && StationNet.Of( Scene )?.PilotOf( who ) is PlayerPilot pilot ) Tick( pilot, force: true );
	}

	/// <summary>Field separators for the wire format (never typed in mail).</summary>
	public const char FieldSep = '\u001f', RecordSep = '\u001e';

	/// <summary>The inbox as text for the client: first record = address, then one per email, newest first.</summary>
	public static string Encode( Mailbox box )
	{
		var sb = new StringBuilder( box.Address );
		foreach ( var m in box.Inbox.OrderByDescending( m => m.When ).ThenByDescending( m => m.Id ) )
		{
			sb.Append( RecordSep ).Append( m.Id ).Append( FieldSep ).Append( Clean( m.From ) ).Append( FieldSep ).Append( Clean( m.Subject ) )
				.Append( FieldSep ).Append( Clean( m.Body ) ).Append( FieldSep ).Append( m.When.Ticks ).Append( FieldSep )
				.Append( m.Read ? 1 : 0 ).Append( FieldSep ).Append( m.Quest ? 1 : 0 );
		}
		return sb.ToString();
	}

	static string Clean( string s ) => (s ?? "").Replace( FieldSep, ' ' ).Replace( RecordSep, ' ' );

	// ───────────────────────────── Chains ─────────────────────────────

	/// <summary>
	/// Report a story event for a player (e.g. "hack_login", "loot_house", or anything a chain's <c>event &lt;name&gt;</c>
	/// waits on). Only counts for chain steps whose email has already arrived. Host only; does nothing elsewhere.
	/// </summary>
	public static void Fire( PlayerPilot pilot, string name )
	{
		if ( !Net.IsAuthority || !pilot.IsValid() || string.IsNullOrWhiteSpace( name ) ) return;
		var server = Of( pilot.Scene );
		if ( server?.Player( pilot ) is not PlayerMail pm ) return;
		foreach ( var run in pm.Chains.Values.Where( r => r.Accepted && r.SendAt <= 0 ) ) run.Events.Add( name.Trim().ToLowerInvariant() );
		server.Tick( pilot );
	}

	/// <summary>Host: start chain <paramref name="chainId"/> for a player now (for code-started quest lines and tests).</summary>
	public bool StartChain( PlayerPilot pilot, string chainId )
	{
		var pack = Chains.FirstOrDefault( c => c.Id == chainId?.ToLowerInvariant() );
		if ( pack is null || Player( pilot ) is not PlayerMail pm ) return false;
		bool ok = Start( pm, pack );
		Tick( pilot );
		return ok;
	}

	static bool Start( PlayerMail pm, MailPack pack )
	{
		if ( pm.Chains.ContainsKey( pack.Id ) || pm.Finished.Contains( pack.Id ) ) return false;
		pm.Chains[pack.Id] = new ChainRun { Pack = pack, Step = -1, SendAt = Time.Now + MathF.Max( 0, pack.Messages[0].Delay ) };
		return true;
	}

	float _nextTick;

	void Tick()
	{
		if ( !Net.IsAuthority || Time.Now < _nextTick ) return;
		_nextTick = Time.Now + 0.5f;
		// Every player has an account from the moment the host first sees them (named after their Steam name then).
		foreach ( var pilot in Scene.GetAllComponents<PlayerPilot>().ToList() )
			if ( pilot.IsValid() ) Tick( pilot );
	}

	/// <summary>Host: advance this player's chains as far as their conditions allow.</summary>
	void Tick( PlayerPilot pilot, bool force = false )
	{
		if ( Player( pilot ) is not PlayerMail pm ) return;
		var inv = pilot.GetComponent<PlayerInventory>();
		bool changed = force, gotMail = false;

		foreach ( var run in pm.Chains.Values.ToList() )
		{
			for ( int guard = 0; guard < 32; guard++ )
			{
				var msgs = run.Pack.Messages;
				if ( run.Waiting )
				{
					if ( Time.Now < run.SendAt ) break;
					run.Step++;
					run.SendAt = 0;
					var e = msgs[run.Step];
					var mail = pm.Box.Add( pm.Box.Fill( e.From ), pm.Box.Fill( e.Subject ), pm.Box.Fill( e.Body ), DateTime.Now, true );
					run.MailId = mail.Id;
					run.Accepted = false;
					// No toast for a chain's opening mail (it lands at game start); later steps still announce.
					if ( run.Step > 0 ) inv?.Notify( $"New mail from {mail.From}: {mail.Subject}" );
					changed = gotMail = true;
				}

				var step = msgs[run.Step];

				// A step with an objective only starts once its email has been read.
				if ( !run.Accepted )
				{
					bool unread = !string.IsNullOrWhiteSpace( step.Objective ) && pm.Box.Inbox.FirstOrDefault( m => m.Id == run.MailId ) is { Read: false };
					if ( unread ) break;
					run.Accepted = true;
					run.CreditsAtStart = inv?.Credits ?? 0;
					run.Events.Clear();
					changed = true;
				}

				if ( !Met( step.Done, run, pm, inv ) ) break;

				if ( step.Reward != 0 && inv.IsValid() )
				{
					inv.AddCredits( step.Reward );
					inv.Notify( $"+{step.Reward:N0} CR" );
				}
				changed = true;
				if ( run.Step + 1 >= msgs.Count )
				{
					pm.Chains.Remove( run.Pack.Id );
					pm.Finished.Add( run.Pack.Id );
					if ( !string.IsNullOrWhiteSpace( run.Pack.Title ) ) inv?.Notify( $"Quest complete: {run.Pack.Title}" );
					foreach ( var next in Chains.Where( c => string.Equals( c.StartAfter?.Trim(), run.Pack.Id, StringComparison.OrdinalIgnoreCase ) ) )
						Start( pm, next );
					break;
				}
				run.SendAt = Time.Now + MathF.Max( 0.01f, msgs[run.Step + 1].Delay );
			}
		}

		// A chain started by another finishing may need its first email now.
		if ( changed && pm.Chains.Values.Any( r => r.Step < 0 && Time.Now >= r.SendAt ) ) { Tick( pilot ); return; }
		if ( changed && inv.IsValid() )
		{
			inv.SendMailQuests( QuestsText( pm ) );
			if ( gotMail ) inv.MailChanged();
		}
	}

	/// <summary>Is a step's <see cref="MailEntry.Done"/> condition met?</summary>
	static bool Met( string done, ChainRun run, PlayerMail pm, PlayerInventory inv )
	{
		var words = (done ?? "").Trim().Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( words.Length == 0 ) return true;
		string arg = words.Length > 1 ? words[1] : "";
		int num = words.Length > 1 && int.TryParse( words[^1], out var n ) ? n : 0;
		switch ( words[0].ToLowerInvariant() )
		{
			case "read": return pm.Box.Inbox.FirstOrDefault( m => m.Id == run.MailId )?.Read ?? true;
			case "credits": return (inv?.Credits ?? 0) >= num;
			case "earn": return (inv?.Credits ?? 0) - run.CreditsAtStart >= num;
			case "item":
				var item = ResourceLibrary.Get<ItemDefinition>( arg );
				return item is not null && inv.IsValid() && inv.Has( item, words.Length > 2 ? Math.Max( 1, num ) : 1 );
			case "event": return run.Events.Contains( arg.ToLowerInvariant() );
			default:
				Log.Warning( $"mail: unknown condition '{done}' in {run.Pack.Id}" );
				return false;
		}
	}

	/// <summary>The player's running chains for the quest log: one record per chain
	/// (id, sender, title, objectives so far joined by \n, current step, reward of the current step).</summary>
	static string QuestsText( PlayerMail pm )
	{
		var sb = new StringBuilder();

		// Unread story mail: a quest to go and read it (the chain's own objective only shows once it's read).
		if ( pm.Box.Inbox.FirstOrDefault( m => m.Quest && !m.Read ) is Mail unread )
			sb.Append( InboxQuest ).Append( FieldSep ).Append( Clean( unread.From ) ).Append( FieldSep ).Append( "New Mail" )
				.Append( FieldSep ).Append( "Check your mail on a computer" ).Append( FieldSep ).Append( 0 ).Append( FieldSep ).Append( 0 );

		foreach ( var run in pm.Chains.Values.Where( r => r.Step >= 0 && r.Accepted ) )
		{
			var msgs = run.Pack.Messages;
			var objectives = msgs.Take( run.Step + 1 ).Select( m => m.Objective ).Where( o => !string.IsNullOrWhiteSpace( o ) ).ToList();
			if ( objectives.Count == 0 ) continue;
			var cur = msgs[run.Step];
			bool waiting = run.SendAt > 0;   // current step is done, next email on its way
			int done = msgs.Take( run.Step ).Count( m => !string.IsNullOrWhiteSpace( m.Objective ) )
				+ (waiting && !string.IsNullOrWhiteSpace( cur.Objective ) ? 1 : 0);
			if ( done >= objectives.Count ) continue;   // all done: the next email (and the inbox quest) will follow
			if ( sb.Length > 0 ) sb.Append( RecordSep );
			sb.Append( run.Pack.Id ).Append( FieldSep ).Append( Clean( pm.Box.Fill( cur.From ) ) ).Append( FieldSep )
				.Append( Clean( run.Pack.Title ?? run.Pack.Id ) ).Append( FieldSep ).Append( Clean( string.Join( "\n", objectives ) ) )
				.Append( FieldSep ).Append( done ).Append( FieldSep ).Append( cur.Reward );
		}
		return sb.ToString();
	}

	/// <summary>Quest-log id of the "check your mail" quest shown while story mail is unread.</summary>
	public const string InboxQuest = "inbox";

	/// <summary>Host: has the player finished chain <paramref name="chainId"/>? (tests)</summary>
	public bool HasFinished( PlayerPilot pilot, string chainId ) => Player( pilot )?.Finished.Contains( chainId ) ?? false;

	/// <summary>Host: the player's inbox (tests, debugging).</summary>
	public Mailbox InboxOf( PlayerPilot pilot ) => PlayerBox( pilot );
}
