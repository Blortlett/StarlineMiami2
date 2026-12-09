using System;

namespace SpaceBox;

/// <summary>
/// The player's quests: one active at a time (accept another only after finishing or abandoning it), repeatable.
/// Lives on the player's pilot object, made on first use (<see cref="For"/>). Owner side, like the inventory.
///
/// Take Out Local Gang: picks a random free <see cref="StationHouse"/> in the poor district (the Ring SE slums) of the
/// station you took it at and puts 3-4 gang
/// members in it (one rifle, the rest pistols). Progress = how many are still alive; the moment the last one dies you're
/// paid. Dying doesn't fail it: the survivors stay put until you come back (or abandon it at the board).
///
/// Evict the Homeless: picks a random wrecked house on that station with homeless squatters in it
/// (<see cref="NpcCharacter.IsHomeless"/>) and marks every one of them as a target (same list and payout rule as the gang;
/// they keep their usual behaviour). The quest owns them, so they stay even when the hall empties; abandoning it despawns
/// the survivors, like the gang.
///
/// <b>Host-run:</b> the gang are host NPCs and the payout is credits, so accepting and abandoning are requests
/// (<see cref="RequestAccept"/>, <see cref="RequestAbandon"/>) and the host runs the quest on its copy of your log. What
/// the HUD shows (<see cref="Current"/>, <see cref="House"/>, <see cref="Total"/>, <see cref="Remaining"/>) is synced from it.
/// The component is added to the player prefab before it's network-spawned (<see cref="SpaceGameManager"/>).
/// </summary>
[Title( "Quest Log" ), Category( "SpaceBox/Quests" ), Icon( "assignment" )]
public class QuestLog : Component
{
	/// <summary>The local player's quest log, if they have one yet.</summary>
	public static QuestLog Local => PlayerPilot.Local is PlayerPilot p && p.IsValid() ? p.GetComponent<QuestLog>() : null;

	/// <summary>The local player's quest log, made if missing.</summary>
	public static QuestLog For( PlayerPilot pilot ) => pilot.IsValid() ? pilot.GetOrAddComponent<QuestLog>() : null;

	/// <summary>Index of the current quest in <see cref="QuestCatalog.Listings"/> (-1 = none), kept by the host.</summary>
	[Sync( SyncFlags.FromHost )] public int CurrentIndex { get; private set; } = -1;
	[Sync( SyncFlags.FromHost )] string HouseId { get; set; }
	[Sync( SyncFlags.FromHost )] int SyncedTotal { get; set; }
	[Sync( SyncFlags.FromHost )] int SyncedRemaining { get; set; }
	/// <summary>Pirate raid: the taxi's object id.</summary>
	[Sync( SyncFlags.FromHost )] string TaxiId { get; set; }
	/// <summary>Pirate raid: pirates killed on the station so far (stops at <see cref="RaidKillTarget"/>).</summary>
	[Sync( SyncFlags.FromHost )] public int RaidKills { get; private set; }

	/// <summary>Pirates to kill on the raid.</summary>
	public const int RaidKillTarget = 12;

	/// <summary>Pirate raid: the ride (<see cref="RaidTaxi"/>).</summary>
	public RaidTaxi Taxi
	{
		get => Net.IsAuthority ? _taxi : (Guid.TryParse( TaxiId, out var id ) ? Scene.Directory.FindByGuid( id )?.GetComponent<RaidTaxi>() : null);
		private set { _taxi = value; TaxiId = value?.GameObject.Id.ToString(); }
	}
	RaidTaxi _taxi;

	/// <summary>Object ids of the living targets, comma separated (the HUD's markers over their heads).</summary>
	[Sync( SyncFlags.FromHost )] string TargetIds { get; set; }

	public QuestListing Current => CurrentIndex >= 0 && CurrentIndex < QuestCatalog.Listings.Length ? QuestCatalog.Listings[CurrentIndex] : null;

	/// <summary>Kill quests: the house they're in.</summary>
	public StationHouse House
	{
		get => Net.IsAuthority ? _house : (Guid.TryParse( HouseId, out var id ) ? Scene.Directory.FindByGuid( id )?.GetComponent<StationHouse>() : null);
		private set { _house = value; HouseId = value?.GameObject.Id.ToString(); }
	}
	StationHouse _house;

	/// <summary>Kill quests: every target (the gang spawned for it, or the house's squatters); dead ones stay in the list
	/// until the quest ends. Host only.</summary>
	public List<NpcCharacter> Gang { get; } = new();

	public int Total => Net.IsAuthority ? Gang.Count : SyncedTotal;
	public int Remaining => Net.IsAuthority ? Gang.Count( n => n.IsValid() && !n.IsDead ) : SyncedRemaining;

	PlayerInventory Inventory => GetComponent<PlayerInventory>();
	void Tell( string text, bool warn = false ) { if ( Inventory is PlayerInventory inv ) inv.Notify( text, warn ); else if ( warn ) Toast.Warn( text ); else Toast.Show( text ); }

	/// <summary>Bumped on every change, for the HUD's rebuild hash.</summary>
	public int Version { get; private set; }

	/// <summary>Quests finished (for tests).</summary>
	[Sync( SyncFlags.FromHost )] public int Completed { get; private set; }

	/// <summary>Ask the host to take <paramref name="listing"/> at <paramref name="source"/>: the board you're standing at, or
	/// a computer with the Missions program (a station's, or your ship's while it's parked in a station's dock).</summary>
	[Rpc.Host]
	public void RequestAccept( GameObject source, int listing )
	{
		if ( !Net.CallerOwns( this ) || listing < 0 || listing >= QuestCatalog.Listings.Length ) return;
		Ship station = null, standingOn = null;
		if ( source?.GetComponent<QuestBoard>() is QuestBoard board && board.IsValid() ) (station, standingOn) = (board.Station, board.Ship);
		else if ( source?.GetComponent<Computer>() is Computer pc && pc.IsValid() && pc.Has( ComputerApps.Missions ) ) (station, standingOn) = (pc.MissionStation, pc.Ship);
		var ch = Net.CharacterOf( Scene, Network.OwnerId );
		if ( !station.IsValid() || !ch.IsValid() || ch.IsEva || ch.Ship != standingOn ) return;
		Accept( QuestCatalog.Listings[listing], station );
	}

	[Rpc.Host]
	public void RequestAbandon()
	{
		if ( Net.CallerOwns( this ) ) Abandon();
	}

	public bool CanAccept( QuestListing q ) => q is not null && q.Available && Current is null;

	/// <summary>Take a job at <paramref name="station"/>. Returns false (with a toast) if it can't start.</summary>
	/// <summary>Host side (<see cref="RequestAccept"/>): take a job at <paramref name="station"/>. Returns false (with a
	/// message) if it can't start.</summary>
	public bool Accept( QuestListing q, Ship station )
	{
		if ( !Net.IsAuthority || !CanAccept( q ) ) return false;
		switch ( q.Kind )
		{
			case QuestKind.LocalGang:
				if ( !StartGang( station ) ) { Tell( "No empty houses on this station", true ); return false; }
				break;
			case QuestKind.EvictHomeless:
				if ( !StartEviction( station ) ) { Tell( "No squatters to evict on this station", true ); return false; }
				break;
			case QuestKind.PirateRaid:
				if ( RaidTaxi.PirateSector is null ) { Tell( "Nobody knows where the pirates are", true ); return false; }
				if ( !StartRaid( station ) ) { Tell( "Every dock is full - no room for your ride", true ); return false; }
				break;
			default:
				return false;
		}
		CurrentIndex = Array.IndexOf( QuestCatalog.Listings, q );
		Version++;
		Tell( $"Quest accepted: {q.Title}" );
		return true;
	}

	/// <summary>Drop the active quest: the gang (or the squatters) pack up and leave (despawn).</summary>
	public void Abandon()
	{
		if ( Current is null ) return;
		if ( !Net.IsAuthority ) return;
		var title = Current.Title;
		Cleanup( despawn: true );
		Tell( $"Quest abandoned: {title}", true );
	}

	/// <summary>The poor district (the slums, SLUM_HALLS in Tools/setup_station.py): the only halls a gang moves into.</summary>
	static readonly string[] PoorHalls = { "Ring SE" };

	bool StartGang( Ship station )
	{
		var interior = station?.GetComponentInChildren<ShipInterior>();
		if ( !interior.IsValid() ) return false;
		// Houses with a few rooms make the best fights; fall back to any free one.
		var locks = HouseLocks.Of( Scene );
		var free = StationHouse.In( station ).Where( h => PoorHalls.Contains( h.Hall ) && !h.Occupied && !h.Evicting && h.Rooms.Count > 0 && locks?.IsOwned( h ) != true ).ToList();   // never a player's home
		var roomy = free.Where( h => h.Rooms.Count >= 3 ).ToList();
		var pick = roomy.Count > 0 ? roomy : free;
		if ( pick.Count == 0 ) return false;
		var house = pick[Random.Shared.Next( pick.Count )];

		House = house;
		house.Occupied = true;
		Gang.Clear();
		int count = Random.Shared.Next( 3, 5 );
		var rooms = Enumerable.Range( 0, house.Rooms.Count ).OrderBy( _ => Random.Shared.Next() ).ToList();
		for ( int i = 0; i < count; i++ )
		{
			int room = rooms[i % rooms.Count];
			// Two in one room stand apart.
			var jitter = i >= rooms.Count ? new Vector2( Random.Shared.Float( -60f, 60f ), Random.Shared.Float( -60f, 60f ) ) : Vector2.Zero;
			var p = house.RoomPoint( room ) + jitter;
			var npc = NpcCharacter.Spawn( interior, new Vector3( p.x, p.y, 0 ) );
			npc.MakeGangMember( house, i == 0 ? Items.RustyRifle : Items.RustyPistol );
			Gang.Add( npc );
		}
		return true;
	}

	/// <summary>A random wrecked slum house: its squatters (<see cref="CivilianSpawner.TakeSquatters"/>) are the targets.</summary>
	bool StartEviction( Ship station )
	{
		if ( CivilianSpawner.TakeSquatters( station ) is not { } taken ) return false;
		var (house, squatters) = taken;
		if ( squatters.Count == 0 ) { house.Evicting = false; return false; }
		House = house;
		Gang.Clear();
		Gang.AddRange( squatters );
		return true;
	}

	/// <summary>Park a taxi on the free dock pad nearest the player.</summary>
	bool StartRaid( Ship station )
	{
		var ch = Net.CharacterOf( Scene, Network.OwnerId );
		var pilot = GetComponent<PlayerPilot>() ?? Scene.GetAllComponents<PlayerPilot>().FirstOrDefault( p => p.Network.OwnerId == Network.OwnerId );
		var taxi = RaidTaxi.Spawn( station, ch.IsValid() ? ch.WorldPosition : station.WorldPosition, pilot?.ShipPrefabs, Network.OwnerId );
		if ( !taxi.IsValid() ) return false;
		taxi.Quest = this;
		Taxi = taxi;
		RaidKills = 0;
		return true;
	}

	protected override void OnEnabled() => NpcCharacter.PirateKilled += OnPirateKilled;
	protected override void OnDisabled() => NpcCharacter.PirateKilled -= OnPirateKilled;

	/// <summary>Host: a pirate died. Counts if it was on the station the taxi brought us to (anyone's kill: friends help).</summary>
	void OnPirateKilled( NpcCharacter npc, GameObject attacker )
	{
		if ( !Net.IsAuthority || Current?.Kind != QuestKind.PirateRaid || _taxi is not RaidTaxi taxi || !taxi.IsValid() ) return;
		if ( taxi.Cleared || !taxi.TargetStation.IsValid() || npc.Ship != taxi.TargetStation ) return;
		RaidKills = Math.Min( RaidKillTarget, RaidKills + 1 );
		Version++;
		if ( RaidKills < RaidKillTarget ) { Tell( $"Pirate down - {RaidKills} / {RaidKillTarget}" ); return; }
		taxi.Cleared = true;
		Tell( "That's twelve. Head back to the taxi when you're ready to leave" );
	}

	/// <summary>Host: the taxi is leaving the pirate station with the hirer aboard. Job done = paid; not done = failed.</summary>
	public void RaidLeft( RaidTaxi taxi )
	{
		if ( Current?.Kind != QuestKind.PirateRaid || taxi != _taxi ) return;
		if ( taxi.Cleared ) Complete();
		else
		{
			var title = Current.Title;
			Cleanup( despawn: false );
			Tell( $"Quest failed: {title} - you left before the job was done", true );
		}
	}

	void Cleanup( bool despawn )
	{
		if ( _taxi.IsValid() ) _taxi.Release();
		Taxi = null;
		RaidKills = 0;
		bool gang = Current?.Kind == QuestKind.LocalGang;
		if ( despawn )
			foreach ( var n in Gang )
				if ( n.IsValid() && !n.IsDead ) n.GameObject.Destroy();
		Gang.Clear();
		if ( House.IsValid() )
		{
			if ( gang ) House.Occupied = false;
			House.Evicting = false;
		}
		House = null;
		TargetIds = null;
		_lastRemaining = -1;
		CurrentIndex = -1;
		Version++;
	}

	int _lastRemaining = -1;

	int _seen;

	// ───────────────────────────── Personal quests and tracking ─────────────────────────────
	// Everything the player is doing, for the quest log panel (Tab → QUESTS), the tracker and the marker: the board contract
	// plus a "board your new ship" quest per ship waiting for them (ShipOrder). Built on the owner's machine each frame from
	// the synced state; which one is tracked is the owner's own choice and isn't networked.

	/// <summary>Active quests, newest last. Owner side.</summary>
	public List<PersonalQuest> ActiveQuests { get; } = new();

	/// <summary>Key of the tracked quest (the one the tracker and the marker follow), or null.</summary>
	public string TrackedKey { get; private set; }

	public PersonalQuest Tracked => ActiveQuests.FirstOrDefault( q => q.Key == TrackedKey );

	/// <summary>Make <paramref name="key"/> the tracked quest (null = track nothing).</summary>
	public void Track( string key )
	{
		if ( TrackedKey == key ) return;
		TrackedKey = key;
		Version++;
	}

	readonly HashSet<string> _keys = new();
	int _sig;
	bool _untracked;

	/// <summary>Stop tracking anything (until a new quest comes in).</summary>
	public void Untrack() { Track( null ); _untracked = true; }

	RealTimeSince _sinceRebuild = 1f;

	void RebuildActive()
	{
		ActiveQuests.Clear();
		if ( Current is QuestListing q ) ActiveQuests.Add( BoardQuest( q ) );
		foreach ( var order in ShipOrder.All( Scene, Network.OwnerId ) ) ActiveQuests.Add( ShipQuest( order ) );
		foreach ( var mail in MailClient.Quests ) ActiveQuests.Add( MailQuest( mail ) );
		int sig = ActiveQuests.Aggregate( 17, ( h, a ) => HashCode.Combine( h, a.Key, a.Step, string.Join( "|", a.Status ) ) );
		if ( sig != _sig ) { _sig = sig; Version++; }

		// A new quest gets tracked; if the tracked one ends, fall back to the newest one left.
		bool changed = ActiveQuests.Count != _keys.Count || ActiveQuests.Any( a => !_keys.Contains( a.Key ) );
		if ( !changed ) return;
		var fresh = ActiveQuests.LastOrDefault( a => !_keys.Contains( a.Key ) );
		_keys.Clear();
		foreach ( var a in ActiveQuests ) _keys.Add( a.Key );
		Version++;
		if ( fresh is not null ) { _untracked = false; Track( fresh.Key ); }
		else if ( Tracked is null && !_untracked ) Track( ActiveQuests.LastOrDefault()?.Key );
	}

	PersonalQuest BoardQuest( QuestListing q )
	{
		if ( q.Kind == QuestKind.PirateRaid ) return RaidQuest( q );
		var house = House;
		var status = new List<string>();
		if ( house.IsValid() ) status.Add( house.DisplayName );
		bool kill = q.Kind is QuestKind.LocalGang or QuestKind.EvictHomeless;
		if ( kill && Total > 0 ) status.Add( $"{(q.Kind == QuestKind.LocalGang ? "Gang members" : "Squatters")} left: {Remaining} / {Total}" );
		return new PersonalQuest
		{
			Key = $"board:{q.Kind}",
			Giver = "STATION SECURITY",
			Title = q.Title,
			Summary = q.Summary,
			Description = q.Description,
			Objectives = q.Objectives,
			Step = Total > 0 && Remaining < Total ? 1 : 0,
			Location = q.Location,
			Reward = $"{q.Payout:N0} CR",
			Status = status.ToArray(),
			Pips = kill && Total > 0 ? (Remaining, Total) : null,
			Targets = q.Kind == QuestKind.EvictHomeless ? TargetPositions : null,
			Target = () => House is StationHouse h && h.IsValid() && h.Ship.IsValid() ? h.Ship.WorldTransform.PointToWorld( h.Center ) : null,
			Arrived = me => House is StationHouse h && h.IsValid() && me.Ship == h.Ship && !me.IsEva && h.Contains( new Vector2( me.LocalPosition.x, me.LocalPosition.y ) ),
		};
	}

	/// <summary>The pirate raid, step by step from where the taxi is and who's aboard.</summary>
	PersonalQuest RaidQuest( QuestListing q )
	{
		var taxi = Taxi;
		var me = PlayerCharacter.Local;
		bool aboard = taxi.IsValid() && me.IsValid() && !me.IsEva && me.Ship == taxi.Ship;
		int step = !taxi.IsValid() ? 0
			: taxi.State == TaxiState.Waiting ? (aboard ? 1 : 0)
			: taxi.State == TaxiState.Outbound ? 2
			: !taxi.Cleared ? 3
			: aboard ? 5 : 4;
		var status = new List<string>();
		if ( taxi.IsValid() && !string.IsNullOrEmpty( taxi.Where ) ) status.Add( $"Taxi parked at {taxi.Where}" );
		else if ( taxi.IsValid() ) status.Add( "Taxi in flight" );
		if ( step >= 3 ) status.Add( $"Pirates killed: {RaidKills} / {RaidKillTarget}" );

		Vector3? TaxiAt() => Taxi is RaidTaxi t && t.IsValid() ? t.WorldPosition : null;
		Vector3? PilotAt() => Taxi?.Driver is NpcCharacter d && d.IsValid() ? d.WorldPosition : TaxiAt();
		bool OnTaxi( PlayerCharacter c ) => Taxi is RaidTaxi t && t.IsValid() && c.IsValid() && !c.IsEva && c.Ship == t.Ship;
		bool AtPilot( PlayerCharacter c ) => OnTaxi( c ) && Taxi.Driver is NpcCharacter d && d.IsValid()
			&& Net.Distance2D( c.WorldPosition, d.WorldPosition ) < 220f;

		return new PersonalQuest
		{
			Key = $"board:{q.Kind}",
			Giver = "STATION SECURITY",
			Title = q.Title,
			Summary = q.Summary,
			Description = q.Description,
			Objectives = q.Objectives,
			Step = step,
			Location = q.Location,
			Reward = $"{q.Payout:N0} CR",
			Status = status.ToArray(),
			Pips = step >= 3 ? (RaidKillTarget - RaidKills, RaidKillTarget) : null,
			Target = step switch { 0 or 4 => TaxiAt, 1 or 5 => PilotAt, _ => () => null },
			Arrived = step switch { 0 or 4 => OnTaxi, 1 or 5 => AtPilot, _ => _ => true },
		};
	}

	/// <summary>Where each living target is (world), from the synced ids.</summary>
	IEnumerable<Vector3> TargetPositions()
	{
		if ( string.IsNullOrEmpty( TargetIds ) ) yield break;
		foreach ( var s in TargetIds.Split( ',' ) )
			if ( Guid.TryParse( s, out var id ) && Scene.Directory.FindByGuid( id )?.GetComponent<NpcCharacter>() is NpcCharacter n && n.IsValid() && !n.IsDead )
				yield return n.WorldPosition;
	}

	/// <summary>A story chain handed out by email (<see cref="MailServer"/>): its objectives so far, the latest one live.</summary>
	static PersonalQuest MailQuest( MailClient.QuestView q )
	{
		if ( q.Id == MailServer.InboxQuest )
			return new PersonalQuest
			{
				Key = "mail:inbox",
				Giver = "EMAIL",
				Title = q.Title,
				Summary = $"New mail from {q.From}.",
				Description = $"Someone has sent you an email ({q.From}). Open Mail on any computer to read it.",
				Objectives = q.Objectives,
				Step = 0,
				Location = "Any computer",
				Status = new[] { $"From {q.From}" },
				Target = () => null,
				Arrived = _ => false,
			};

		var current = q.Step < q.Objectives.Length ? q.Objectives[q.Step] : "Check your mail";
		return new PersonalQuest
		{
			Key = $"mail:{q.Id}",
			Giver = "EMAIL",
			Title = q.Title,
			Summary = current,
			Description = $"Instructions from {q.From}. Read your Mail on any computer for the details.",
			Objectives = q.Step >= q.Objectives.Length ? q.Objectives.Append( "Check your mail" ).ToArray() : q.Objectives,
			Step = q.Step,
			Location = "Email",
			Reward = q.Reward > 0 ? $"{q.Reward:N0} CR" : null,
			Status = new[] { $"From {q.From}" },
			Target = () => null,
			Arrived = _ => false,
		};
	}

	static PersonalQuest ShipQuest( ShipOrder order )
	{
		var ship = order.Ship;
		var name = ship.DisplayName;
		var tradeIn = order.TradeIn?.GetComponent<Ship>();
		var me = PlayerCharacter.Local;
		bool atDock = me.IsValid() && !me.IsEva && DockZone.Find( order.Scene, me.WorldPosition ) is DockZone d && d.Contains( ship.WorldPosition );
		return new PersonalQuest
		{
			Key = $"ship:{order.GameObject.Id}",
			Giver = "SHIPYARD",
			Title = $"Board Your New {name}",
			Summary = $"Your {name} is waiting at {order.Where}.",
			Description = $"The shipyard parked your new {name} on a pad at {order.Where} of {order.StationName}, fuelled and fitted. "
				+ "Walk down to the dock and use its airlock to go aboard - the moment you step on, it's yours."
				+ (tradeIn.IsValid() ? $" Your {tradeIn.DisplayName} goes back to the shipyard then, with whatever's fitted to it - unfit anything you want to keep." : ""),
			Objectives = new[] { $"Go to {order.Where}", $"Board your {name} through the dock airlock" },
			Step = atDock ? 1 : 0,
			Location = $"{order.Where} · {order.StationName}",
			Reward = "New ship",
			Status = new[] { $"Parked at {order.Where}" },
			Target = () => order.IsValid() && order.Ship.IsValid() ? order.Ship.WorldPosition : null,
			Arrived = c => c.Ship == order.Ship,
		};
	}

	protected override void OnUpdate()
	{
		// Everyone: the HUD watches Version, so bump it when the host's synced state changes.
		int seen = HashCode.Combine( CurrentIndex, HouseId, SyncedTotal, SyncedRemaining, Completed, TaxiId, RaidKills );
		if ( seen != _seen ) { _seen = seen; Version++; _sinceRebuild = 1f; }   // (and rebuild the list now)
		// The quest list (board quest, ship orders, mail quests) is rebuilt from scratch, so not every frame.
		if ( !IsProxy && _sinceRebuild > 0.2f ) { _sinceRebuild = 0f; RebuildActive(); }

		if ( !Net.IsAuthority || Current is null ) return;
		if ( Current.Kind is not (QuestKind.LocalGang or QuestKind.EvictHomeless) ) return;

		int left = Remaining;
		SyncedTotal = Total;
		SyncedRemaining = left;
		if ( left != _lastRemaining )
		{
			if ( _lastRemaining > 0 && left > 0 && left < _lastRemaining ) Tell( $"{(Current.Kind == QuestKind.LocalGang ? "Gang member" : "Squatter")} down - {left} left" );
			TargetIds = string.Join( ",", Gang.Where( n => n.IsValid() && !n.IsDead ).Select( n => n.GameObject.Id ) );
			_lastRemaining = left;
			Version++;
		}
		if ( Total > 0 && left == 0 ) Complete();
	}

	void Complete()
	{
		var q = Current;
		Inventory?.AddCredits( q.Payout );
		Completed++;
		Cleanup( despawn: false );
		Tell( $"Quest complete: {q.Title}  +{q.Payout:N0} CR" );
	}

	protected override void OnDestroy()
	{
		if ( _taxi.IsValid() ) _taxi.Release();
		if ( House.IsValid() ) { if ( Current?.Kind == QuestKind.LocalGang ) House.Occupied = false; House.Evicting = false; }
	}
}
