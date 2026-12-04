using System;

namespace SpaceBox;

/// <summary>
/// Who decides what, in one place. SpaceBox is <b>owner-authoritative for movement</b> (you simulate your own body and
/// the ship you fly) and <b>host-authoritative for the world and the economy</b> (items, credits, asteroids, pickups,
/// claims, quests). Clients ask the host through <c>[Rpc.Host]</c> requests; the host checks them and applies them, and
/// the result reaches everyone through <c>[Sync( SyncFlags.FromHost )]</c> state. Offline, you are the host.
/// </summary>
public static class Net
{
	/// <summary>This machine decides world and economy state: the host, or offline.</summary>
	public static bool IsAuthority => !Networking.IsActive || Networking.IsHost;

	/// <summary>Id of the connection calling the current RPC (inside an RPC), else this machine's own.</summary>
	public static Guid CallerId => Networking.IsActive && Rpc.Caller is Connection c ? c.Id : LocalId;

	/// <summary>Display (Steam) name of the connection calling the current RPC (inside an RPC), else this machine's own.</summary>
	public static string CallerName => Networking.IsActive && Rpc.Caller is Connection c ? c.DisplayName
		: Connection.Local?.DisplayName ?? Sandbox.Utility.Steam.PersonaName;

	/// <summary>This machine's connection id (empty offline, matching an offline object's empty owner id).</summary>
	public static Guid LocalId => Networking.IsActive ? Connection.Local?.Id ?? Guid.Empty : Guid.Empty;

	/// <summary>Inside an RPC: does the caller own <paramref name="c"/>'s object? Offline, always.</summary>
	public static bool CallerOwns( Component c ) => !Networking.IsActive || (c.IsValid() && c.Network.OwnerId == CallerId);

	/// <summary>The player character controlled by connection <paramref name="id"/> (a proxy on the host for remote players).</summary>
	public static PlayerCharacter CharacterOf( Scene scene, Guid id ) =>
		scene.GetAllComponents<PlayerCharacter>().FirstOrDefault( c => c.IsValid() && c.Network.OwnerId == id );

	/// <summary>The inventory of the player on connection <paramref name="id"/>.</summary>
	public static PlayerInventory InventoryOf( Scene scene, Guid id ) =>
		scene.GetAllComponents<PlayerInventory>().FirstOrDefault( i => i.IsValid() && i.Network.OwnerId == id );

	/// <summary>Flattened XY distance.</summary>
	public static float Distance2D( Vector3 a, Vector3 b ) => (a - b).WithZ( 0 ).Length;
}
