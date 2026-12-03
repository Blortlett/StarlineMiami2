using System;

namespace SpaceBox;

/// <summary>
/// The player's quests: one active at a time (accept another only after finishing or abandoning it), repeatable.
/// Lives on the player's pilot object, made on first use (<see cref="For"/>). Owner side, like the inventory.
///
/// Take Out Local Gang: picks a random free <see cref="StationHouse"/> on the station you took it at and puts 3-4 gang
/// members in it (one rifle, the rest pistols). Progress = how many are still alive; the moment the last one dies you're
/// paid. Dying doesn't fail it: the survivors stay put until you come back (or abandon it at the board).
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

	public QuestListing Current => CurrentIndex >= 0 && CurrentIndex < QuestCatalog.Listings.Length ? QuestCatalog.Listings[CurrentIndex] : null;

	/// <summary>Gang quest: the house they're in.</summary>
	public StationHouse House
	{
		get => Net.IsAuthority ? _house : (Guid.TryParse( HouseId, out var id ) ? Scene.Directory.FindByGuid( id )?.GetComponent<StationHouse>() : null);
		private set { _house = value; HouseId = value?.GameObject.Id.ToString(); }
	}
	StationHouse _house;

	/// <summary>Gang quest: everyone spawned for it (dead ones stay in the list until the quest ends). Host only.</summary>
	public List<NpcCharacter> Gang { get; } = new();

	public int Total => Net.IsAuthority ? Gang.Count : SyncedTotal;
	public int Remaining => Net.IsAuthority ? Gang.Count( n => n.IsValid() && !n.IsDead ) : SyncedRemaining;

	PlayerInventory Inventory => GetComponent<PlayerInventory>();
	void Tell( string text, bool warn = false ) { if ( Inventory is PlayerInventory inv ) inv.Notify( text, warn ); else if ( warn ) Toast.Warn( text ); else Toast.Show( text ); }

	/// <summary>Bumped on every change, for the HUD's rebuild hash.</summary>
	public int Version { get; private set; }

	/// <summary>Quests finished (for tests).</summary>
	[Sync( SyncFlags.FromHost )] public int Completed { get; private set; }

	/// <summary>Ask the host to take <paramref name="listing"/> at the board <paramref name="boardObject"/> you're standing at.</summary>
	[Rpc.Host]
	public void RequestAccept( GameObject boardObject, int listing )
	{
		if ( !Net.CallerOwns( this ) || listing < 0 || listing >= QuestCatalog.Listings.Length ) return;
		var board = boardObject?.GetComponent<QuestBoard>();
		var ch = Net.CharacterOf( Scene, Network.OwnerId );
		if ( !board.IsValid() || !ch.IsValid() || ch.IsEva || ch.Ship != board.Ship ) return;
		Accept( QuestCatalog.Listings[listing], board.Station );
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
			default:
				return false;
		}
		CurrentIndex = Array.IndexOf( QuestCatalog.Listings, q );
		Version++;
		Tell( $"Quest accepted: {q.Title}" );
		return true;
	}

	/// <summary>Drop the active quest: the gang packs up and leaves (despawns).</summary>
	public void Abandon()
	{
		if ( Current is null ) return;
		if ( !Net.IsAuthority ) return;
		var title = Current.Title;
		Cleanup( despawn: true );
		Tell( $"Quest abandoned: {title}", true );
	}

	bool StartGang( Ship station )
	{
		var interior = station?.GetComponentInChildren<ShipInterior>();
		if ( !interior.IsValid() ) return false;
		// Houses with a few rooms make the best fights; fall back to any free one.
		var free = StationHouse.In( station ).Where( h => !h.Occupied && h.Rooms.Count > 0 ).ToList();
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
			npc.MakeGangMember( house, i == 0 ? Items.Rifle : Items.Pistol );
			Gang.Add( npc );
		}
		return true;
	}

	void Cleanup( bool despawn )
	{
		if ( despawn )
			foreach ( var n in Gang )
				if ( n.IsValid() && !n.IsDead ) n.GameObject.Destroy();
		Gang.Clear();
		if ( House.IsValid() ) House.Occupied = false;
		House = null;
		CurrentIndex = -1;
		Version++;
	}

	int _lastRemaining = -1;

	int _seen;

	protected override void OnUpdate()
	{
		// Everyone: the HUD watches Version, so bump it when the host's synced state changes.
		int seen = HashCode.Combine( CurrentIndex, HouseId, SyncedTotal, SyncedRemaining, Completed );
		if ( seen != _seen ) { _seen = seen; Version++; }

		if ( !Net.IsAuthority || Current is null ) return;
		if ( Current.Kind != QuestKind.LocalGang ) return;

		int left = Remaining;
		SyncedTotal = Total;
		SyncedRemaining = left;
		if ( left != _lastRemaining )
		{
			if ( _lastRemaining > 0 && left > 0 && left < _lastRemaining ) Tell( $"Gang member down - {left} left" );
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
		_lastRemaining = -1;
		Cleanup( despawn: false );
		Tell( $"Quest complete: {q.Title}  +{q.Payout:N0} CR" );
	}

	protected override void OnDestroy()
	{
		if ( House.IsValid() ) House.Occupied = false;
	}
}
