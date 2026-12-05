using System;

namespace SpaceBox;

/// <summary>
/// Host: a networked object that belongs to a sector - an NPC ship, a pickup, an unclaimed ship - is only
/// sent to players who have that sector loaded (<see cref="SectorStreamer"/>: each client tells the host which sectors
/// it has). Two players at stations in different sectors then each get updates for their own sector's NPCs only.
/// Out in deep space (no sector), or before a client has told the host anything, the object is sent as usual.
/// The engine only asks objects that aren't "always transmitted", so the host turns that off for this object (also for
/// one spawned before the game went online, which the engine networks with the default). NPCs on foot have their own,
/// closer range (<see cref="NpcCharacter"/>).
/// </summary>
[Title( "Sector Visibility" ), Category( "SpaceBox/World" ), Icon( "visibility" )]
public sealed class SectorVisibility : Component, Component.INetworkVisible
{
	SectorDefinition _sector;
	RealTimeSince _sinceLookup = 999f;

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && GameObject.Network.Active && GameObject.Network.AlwaysTransmit ) GameObject.Network.AlwaysTransmit = false;
	}

	public bool IsVisibleToConnection( Connection connection, in BBox worldBounds )
	{
		if ( connection is null || connection.IsHost ) return true;
		if ( GetComponent<Ship>() is Ship ship && ship.IsClaimedBy( connection.Id ) ) return true;   // your own ship, wherever it is
		// Called for every connection, often: look the sector up now and then (things move slowly next to a sector's size).
		if ( _sinceLookup > 1f ) { _sinceLookup = 0; _sector = SectorStreamer.At( WorldPosition ); }
		return _sector is null || SectorStreamer.Of( Scene )?.ConnectionWants( connection.Id, _sector ) != false;
	}
}
