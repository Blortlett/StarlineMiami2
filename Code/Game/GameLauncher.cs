using Sandbox.Network;

namespace SpaceBox;

/// <summary>
/// Leaving the main menu: play alone, host a game others can join, or join someone else's. The menu (MainMenu,
/// menu.scene, the project's startup scene) calls these; so does a dedicated server, which never sees the menu.
/// </summary>
public static class GameLauncher
{
	/// <summary>The game world every mode loads.</summary>
	public const string GameScene = "scenes/space.scene";

	/// <summary>Offline: load the world with no lobby. SpaceGameManager spawns the offline player.</summary>
	public static void PlaySolo()
	{
		if ( Networking.IsActive ) Networking.Disconnect();
		Game.ActiveScene.LoadFromFile( GameScene );
	}

	/// <summary>Host: load the world, then open a lobby on it. The host joins once the load ends and gets a
	/// player through SpaceGameManager's OnActive like anyone else.</summary>
	public static void Host( string name, int maxPlayers, LobbyPrivacy privacy )
	{
		Game.ActiveScene.LoadFromFile( GameScene );
		Networking.CreateLobby( new LobbyConfig
		{
			Name = string.IsNullOrWhiteSpace( name ) ? null : name.Trim(),
			MaxPlayers = maxPlayers,
			Privacy = privacy,
		} );
	}

	/// <summary>Dedicated server: same as hosting, with the server's own defaults (+hostname, project max players).</summary>
	public static void HostDedicated()
	{
		Game.ActiveScene.LoadFromFile( GameScene );
		Networking.CreateLobby( new LobbyConfig() );
	}

	/// <summary>Join a listed lobby. The host sends its scene; the menu goes away with ours.</summary>
	public static void Join( ulong lobbyId ) => Networking.Connect( lobbyId );

	/// <summary>Join by whatever a player typed: a lobby id, steamid, or address. The engine works out which.</summary>
	public static void Join( string target )
	{
		if ( !string.IsNullOrWhiteSpace( target ) ) Networking.Connect( target.Trim() );
	}
}
