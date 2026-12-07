using System;

namespace SpaceBox;

/// <summary>
/// The station's computer network, host side. Every <see cref="Computer"/> has an address on a district subnet
/// (<see cref="MachineProfile"/>); this system resolves addresses, lists what's reachable on a subnet
/// (<see cref="Scan"/>), remembers which passwords each player has obtained (<see cref="Reveal"/> / <see cref="Knows"/>)
/// and decides when an intrusion is traced back to the player (<see cref="Trace"/> → <see cref="Wanted"/>).
///
/// Everything here runs on the authority (host, or offline). Nothing is synced: the login screen and terminal only ask
/// the host, which answers with what this player is allowed to see.
/// </summary>
public sealed class StationNet : GameObjectSystem
{
	public StationNet( Scene scene ) : base( scene ) { }

	public static StationNet Of( Scene scene ) => scene?.GetSystem<StationNet>();

	// ───────────────────────────── Addresses ─────────────────────────────

	/// <summary>The computer at <paramref name="ip"/>, or null.</summary>
	public Computer ComputerAt( string ip ) => string.IsNullOrWhiteSpace( ip ) ? null
		: Scene.GetAllComponents<Computer>().FirstOrDefault( c => c.IsValid() && c.Profile.Ip == ip );

	/// <summary>Do two addresses sit on the same subnet (same district)? The first two octets, e.g. "10.2".</summary>
	public static bool SameSubnet( string a, string b ) => Sub( a ) is string s && s == Sub( b );
	static string Sub( string ip )
	{
		if ( string.IsNullOrEmpty( ip ) ) return null;
		int dot = ip.IndexOf( '.' );
		if ( dot < 0 ) return null;
		int dot2 = ip.IndexOf( '.', dot + 1 );
		return dot2 < 0 ? ip : ip[..dot2];
	}

	/// <summary>What a scan from <paramref name="fromIp"/> sees: every other machine on the same subnet, each tagged with
	/// whether <paramref name="playerKey"/> already has its password.</summary>
	public IEnumerable<(string Ip, string Host, bool Known)> Scan( string fromIp, string playerKey )
	{
		foreach ( var c in Scene.GetAllComponents<Computer>() )
		{
			if ( !c.IsValid() ) continue;
			var ip = c.Profile.Ip;
			if ( ip == fromIp || !SameSubnet( ip, fromIp ) ) continue;
			yield return (ip, c.HostName, Knows( playerKey, ip ));
		}
	}

	// ───────────────────────────── Known passwords ─────────────────────────────

	readonly Dictionary<string, HashSet<string>> _known = new();   // playerKey -> ips whose owner password is known

	/// <summary>Give <paramref name="playerKey"/> the owner password of <paramref name="ip"/> (what hacktool, and later a
	/// crack, does).</summary>
	public void Reveal( string playerKey, string ip )
	{
		if ( string.IsNullOrEmpty( playerKey ) || string.IsNullOrEmpty( ip ) ) return;
		if ( !_known.TryGetValue( playerKey, out var set ) ) _known[playerKey] = set = new();
		set.Add( ip );
	}

	/// <summary>Does <paramref name="playerKey"/> have the owner password of <paramref name="ip"/>?</summary>
	public bool Knows( string playerKey, string ip ) =>
		!string.IsNullOrEmpty( playerKey ) && _known.TryGetValue( playerKey, out var set ) && set.Contains( ip );

	// ───────────────────────────── Players ─────────────────────────────

	/// <summary>The player pilot behind connection <paramref name="connId"/> (a host proxy for a remote player).</summary>
	public PlayerPilot PilotOf( Guid connId ) =>
		Scene.GetAllComponents<PlayerPilot>().FirstOrDefault( p => p.IsValid() && p.Network.OwnerId == connId );

	/// <summary>The lasting key (same as house ownership) for the player on <paramref name="connId"/>.</summary>
	public string PlayerKeyOf( Guid connId ) => HouseLocks.PlayerKey( PilotOf( connId ) );

	// ───────────────────────────── The trace ─────────────────────────────

	/// <summary>
	/// An intrusion from connection <paramref name="connId"/> landed on <paramref name="target"/> and was logged to the
	/// target's real source address. If that source is the player's own machine (an un-proxied hack), the break-in is
	/// traced: the police come for them (<see cref="Wanted"/>). Bouncing through a proxy logs the proxy's address
	/// instead, so this is never called for the player.
	/// </summary>
	public void Trace( Guid connId, Computer target )
	{
		var pilot = PilotOf( connId );
		if ( !pilot.IsValid() ) return;
		pilot.GetComponent<Wanted>()?.Raise( 2, $"intrusion traced on {target?.HostName}" );
	}
}
