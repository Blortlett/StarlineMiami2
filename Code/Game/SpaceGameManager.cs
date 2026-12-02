namespace SpaceBox;

/// <summary>
/// Spawns a <see cref="PlayerPilot"/> for each player. Offline it spawns one for you on start;
/// when hosting, it spawns one per connection as they join (owned by that connection).
/// </summary>
[Title( "Space Game Manager" ), Category( "SpaceBox" ), Icon( "public" )]
public class SpaceGameManager : Component, Component.INetworkListener
{
	/// <summary>Prefab with a <see cref="PlayerPilot"/> on it (holds the ship list).</summary>
	[Property] public GameObject PlayerPrefab { get; set; }

	public enum StartMode
	{
		/// <summary>Spawn on foot inside your own walkable home ship (the player prefab's StartingShip).</summary>
		WalkableShip,
		/// <summary>Old test mode: always flying, number keys swap between every ship prefab.</summary>
		FlightSandbox,
	}

	[Property] public StartMode Mode { get; set; } = StartMode.WalkableShip;

	/// <summary>Players spawn scattered within this radius of the manager.</summary>
	[Property] public float SpawnRadius { get; set; } = 1575f;

	protected override void OnStart()
	{
		if ( !Networking.IsActive )
			SpawnPlayer( null );
	}

	void INetworkListener.OnActive( Connection connection )
	{
		SpawnPlayer( connection );
	}

	void SpawnPlayer( Connection owner )
	{
		if ( !PlayerPrefab.IsValid() )
		{
			Log.Warning( "SpaceGameManager has no PlayerPrefab" );
			return;
		}

		var offset = Vector3.Random.WithZ( 0 ).Normal * Game.Random.Float( 0f, SpawnRadius );
		var go = PlayerPrefab.Clone( WorldPosition.WithZ( 0 ) + offset );
		go.Name = $"Player ({owner?.DisplayName ?? "Local"})";

		// Before the pilot's OnStart runs (next frame), so it spawns the right way.
		if ( go.GetComponent<PlayerPilot>() is PlayerPilot pilot )
			pilot.WalkableMode = Mode == StartMode.WalkableShip;

		if ( owner is not null )
			go.NetworkSpawn( owner );
	}
}
