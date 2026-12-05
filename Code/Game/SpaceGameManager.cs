using System;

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
		/// <summary>Spawn on foot in the middle of <see cref="StartStation"/> with no ship. Each of its docks gets an
		/// unclaimed ship; the first one you fly becomes yours.</summary>
		Station,
	}

	[Property] public StartMode Mode { get; set; } = StartMode.Station;

	/// <summary>The starter station (Station mode): where you spawn, and respawn while you have no ship. Empty = the
	/// first walkable static ship (station) in the scene.</summary>
	[Property] public Ship StartStation { get; set; }

	/// <summary>Station mode: park a random unclaimed ship (the player prefab's ship list) in each of the station's docks.</summary>
	[Property] public bool UnclaimedShipsInDocks { get; set; } = true;

	bool _dockShipsSpawned;

	/// <summary>The player made while playing offline (<see cref="OnStart"/>). Removed when hosting starts: left in the
	/// scene it would be sent to joining clients with the snapshot, run there as their own pilot and spawn a second
	/// character for them.</summary>
	GameObject _offlinePlayer;

	/// <summary>Players spawn scattered within this radius of the manager.</summary>
	[Property] public float SpawnRadius { get; set; } = 1575f;

	protected override void OnStart()
	{
		if ( !Networking.IsActive )
			_offlinePlayer = SpawnPlayer( null );
	}

	void INetworkListener.OnActive( Connection connection )
	{
		if ( connection == Connection.Local ) RemoveOfflinePlayer();
		if ( !Rejoin( connection ) ) SpawnPlayer( connection );
		foreach ( var field in Scene.GetAllComponents<AsteroidField>() ) field.SendStateTo( connection );   // mined-out rocks
		HouseLocks.Of( Scene )?.SendAllTo( connection );   // who owns which house, which doors are locked
	}

	// ───────────────────────────── Leaving and coming back ─────────────────────────────
	// A player who leaves keeps everything until the server restarts: the host holds their player object (credits,
	// inventory, quests, the ship order they're waiting on) and their ships stay where they were, stopped and still
	// claimed. Their character goes (the engine removes it with their other objects). When the same Steam account joins
	// again, the host gives the player object back and moves their claims to the new connection id (connection ids
	// change on every connect); they wake up aboard their ship, or at the starter station if they have none.

	/// <summary>Which player is which across connections: the Steam account. Tests may swap this (local test clients
	/// of the editor get a new account each time).</summary>
	public static Func<Connection, string> PlayerKey { get; set; } = c => c.SteamId.ToString();

	readonly Dictionary<Guid, GameObject> _players = new();
	readonly Dictionary<string, (GameObject Player, Guid OldId)> _away = new();

	/// <summary>Host: player objects held for players who left, by <see cref="PlayerKey"/>.</summary>
	public IEnumerable<string> AwayPlayers => _away.Keys;

	/// <summary>Host: a player left. Hold their player object; park their ships.</summary>
	void INetworkListener.OnDisconnected( Connection connection )
	{
		if ( _players.Remove( connection.Id, out var player ) && player.IsValid() )
		{
			if ( player.GetComponent<PlayerPilot>() is PlayerPilot pilot ) pilot.Away = true;
			_away[PlayerKey( connection )] = (player, connection.Id);
		}
		foreach ( var ship in Scene.GetAllComponents<Ship>().Where( s => s.IsClaimedBy( connection.Id ) ) )
			ship.HostPark();
	}

	/// <summary>Host: <paramref name="connection"/> is a player who left earlier: give them their player object back.</summary>
	bool Rejoin( Connection connection )
	{
		if ( !_away.Remove( PlayerKey( connection ), out var held ) || !held.Player.IsValid() ) return false;
		var (player, oldId) = held;
		foreach ( var ship in Scene.GetAllComponents<Ship>().Where( s => s.IsClaimedBy( oldId ) ) ) ship.ClaimedBy = connection.Id;
		foreach ( var order in Scene.GetAllComponents<ShipOrder>().Where( o => o.IsFor( oldId ) ) ) order.Buyer = connection.Id;
		player.Name = $"Player ({connection.DisplayName})";
		if ( player.GetComponent<PlayerPilot>() is PlayerPilot pilot ) pilot.Away = false;
		player.Network.AssignOwnership( connection );
		_players[connection.Id] = player;
		Log.Info( $"{connection.DisplayName} is back" );
		return true;
	}

	/// <summary>Host: hosting started after playing offline. The networked player made for us next takes over.</summary>
	void RemoveOfflinePlayer()
	{
		if ( !_offlinePlayer.IsValid() ) return;
		if ( _offlinePlayer.GetComponent<PlayerPilot>() is PlayerPilot pilot )
		{
			pilot.Character?.GameObject.Destroy();
			if ( pilot.Ship.IsValid() && pilot.Ship != pilot.HomeShip && !pilot.Ship.IsStatic ) pilot.Ship.GameObject.Destroy();
			pilot.HomeShip?.GameObject.Destroy();
		}
		_offlinePlayer.Destroy();
		_offlinePlayer = null;
	}

	GameObject SpawnPlayer( Connection owner )
	{
		if ( !PlayerPrefab.IsValid() )
		{
			Log.Warning( "SpaceGameManager has no PlayerPrefab" );
			return null;
		}

		var offset = Vector3.Random.WithZ( 0 ).Normal * Game.Random.Float( 0f, SpawnRadius );
		var go = PlayerPrefab.Clone( WorldPosition.WithZ( 0 ) + offset );
		go.Name = $"Player ({owner?.DisplayName ?? "Local"})";
		go.GetOrAddComponent<QuestLog>();   // before the network spawn, so the host's copy and the player's are the same component
		// The storage crate in their house (a container that lives on the player, so it goes where they go).
		var crate = new GameObject( go, true, PlayerPilot.HomeCrateName );
		crate.Components.Create<ShipCargo>().Size = 24;

		// Before the pilot's OnStart runs (next frame), so it spawns the right way.
		if ( go.GetComponent<PlayerPilot>() is PlayerPilot pilot )
		{
			pilot.WalkableMode = Mode != StartMode.FlightSandbox;
			if ( Mode == StartMode.Station )
			{
				pilot.StartStation = FindStartStation();
				if ( !pilot.StartStation.IsValid() ) Log.Warning( "Station start: no station with an interior in the scene" );
				// A house in the slums: their spawn until they have a ship (none if every house is taken).
				var house = HouseLocks.Of( Scene )?.Allocate( pilot.StartStation, HouseLocks.PlayerKey( pilot ) );
				if ( house.IsValid() ) pilot.HomeHouseId = house.GameObject.Id;
				else if ( UnclaimedShipsInDocks && !_dockShipsSpawned )
				{
					_dockShipsSpawned = true;
					UnclaimedShip.FillDocks( pilot.StartStation, pilot.ShipPrefabs );
				}
			}
		}

		if ( owner is not null )
		{
			// Held for them if they leave (see OnDisconnected). Set in the spawn: afterwards only the owner may change it.
			go.NetworkSpawn( new NetworkSpawnOptions { Owner = owner, OrphanedMode = NetworkOrphaned.Host, StartEnabled = true } );
			_players[owner.Id] = go;
		}
		return go;
	}

	/// <summary>The station players start at in <see cref="StartMode.Station"/>, or null in the other modes. Each machine works
	/// it out from its own copy of the scene: a joining client gets its pilot from the host without <see cref="PlayerPilot.StartStation"/>.</summary>
	public static Ship StationStartFor( Scene scene )
	{
		var manager = scene.GetAllComponents<SpaceGameManager>().FirstOrDefault();
		return manager.IsValid() && manager.Mode == StartMode.Station ? manager.FindStartStation() : null;
	}

	/// <summary>May players swap to any ship prefab (<see cref="PlayerPilot.SwapToShip"/>, <see cref="PlayerPilot.SwapHomeShip"/>)?
	/// Only in the flight sandbox, or while the host runs in the editor (tests). Checked by the host.</summary>
	public static bool ShipSwapsAllowed( Scene scene ) =>
		Game.IsEditor || scene.GetAllComponents<SpaceGameManager>().FirstOrDefault()?.Mode == StartMode.FlightSandbox;

	/// <summary>The inspector's station, else the first station with an interior in the starter sector (loaded here first
	/// if need be), else in the whole scene.</summary>
	Ship FindStartStation()
	{
		if ( StartStation.IsValid() ) return StartStation;
		static bool IsStation( Ship s ) => s.IsStatic && s.GetComponentInChildren<ShipInterior>().IsValid();
		var root = SectorStreamer.Of( Scene )?.Ensure( SectorStreamer.Starter );
		return (root.IsValid() ? root.GetComponentsInChildren<Ship>().FirstOrDefault( IsStation ) : null)
			?? Scene.GetAllComponents<Ship>().FirstOrDefault( IsStation );
	}
}
