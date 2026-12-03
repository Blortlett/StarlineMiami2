using System;

namespace SpaceBox;

/// <summary>
/// The player's quests: one active at a time (accept another only after finishing or abandoning it), repeatable.
/// Lives on the player's pilot object, made on first use (<see cref="For"/>). Owner side, like the inventory.
///
/// Take Out Local Gang: picks a random free <see cref="StationHouse"/> on the station you took it at and puts 3-4 gang
/// members in it (one rifle, the rest pistols). Progress = how many are still alive; the moment the last one dies you're
/// paid. Dying doesn't fail it: the survivors stay put until you come back (or abandon it at the board).
/// </summary>
[Title( "Quest Log" ), Category( "SpaceBox/Quests" ), Icon( "assignment" )]
public class QuestLog : Component
{
	/// <summary>The local player's quest log, if they have one yet.</summary>
	public static QuestLog Local => PlayerPilot.Local is PlayerPilot p && p.IsValid() ? p.GetComponent<QuestLog>() : null;

	/// <summary>The local player's quest log, made if missing.</summary>
	public static QuestLog For( PlayerPilot pilot ) => pilot.IsValid() ? pilot.GetOrAddComponent<QuestLog>() : null;

	public QuestListing Current { get; private set; }

	/// <summary>Gang quest: the house they're in.</summary>
	public StationHouse House { get; private set; }

	/// <summary>Gang quest: everyone spawned for it (dead ones stay in the list until the quest ends).</summary>
	public List<NpcCharacter> Gang { get; } = new();

	public int Total => Gang.Count;
	public int Remaining => Gang.Count( n => n.IsValid() && !n.IsDead );

	/// <summary>Bumped on every change, for the HUD's rebuild hash.</summary>
	public int Version { get; private set; }

	/// <summary>Quests finished (for tests).</summary>
	public int Completed { get; private set; }

	public bool CanAccept( QuestListing q ) => q is not null && q.Available && Current is null;

	/// <summary>Take a job at <paramref name="station"/>. Returns false (with a toast) if it can't start.</summary>
	public bool Accept( QuestListing q, Ship station )
	{
		if ( !CanAccept( q ) ) return false;
		switch ( q.Kind )
		{
			case QuestKind.LocalGang:
				if ( !StartGang( station ) ) { Toast.Warn( "No empty houses on this station" ); return false; }
				break;
			default:
				return false;
		}
		Current = q;
		Version++;
		Toast.Show( $"Quest accepted: {q.Title}" );
		return true;
	}

	/// <summary>Drop the active quest: the gang packs up and leaves (despawns).</summary>
	public void Abandon()
	{
		if ( Current is null ) return;
		var title = Current.Title;
		Cleanup( despawn: true );
		Toast.Warn( $"Quest abandoned: {title}" );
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
		Current = null;
		Version++;
	}

	int _lastRemaining = -1;

	protected override void OnUpdate()
	{
		if ( IsProxy || Current is null ) return;
		if ( Current.Kind != QuestKind.LocalGang ) return;

		int left = Remaining;
		if ( left != _lastRemaining )
		{
			if ( _lastRemaining > 0 && left > 0 && left < _lastRemaining ) Toast.Show( $"Gang member down - {left} left" );
			_lastRemaining = left;
			Version++;
		}
		if ( Total > 0 && left == 0 ) Complete();
	}

	void Complete()
	{
		var q = Current;
		GetComponent<PlayerInventory>()?.AddCredits( q.Payout );
		Completed++;
		_lastRemaining = -1;
		Cleanup( despawn: false );
		Toast.Show( $"Quest complete: {q.Title}  +{q.Payout:N0} CR" );
	}

	protected override void OnDestroy()
	{
		if ( House.IsValid() ) House.Occupied = false;
	}
}
