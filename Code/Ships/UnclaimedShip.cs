using System;

namespace SpaceBox;

/// <summary>
/// A ship nobody owns, parked in a station dock. A player without a home ship can board it (the dock's airlock offers
/// "Board ship") and take its helm; flying it makes it their home ship: the host marks it claimed
/// (<see cref="Ship.IsClaimed"/>, see <see cref="PlayerPilot.TakeHelm"/>) and hands them ownership. Spawned and owned by
/// the host; if its player leaves the game it goes back to the host and is up for grabs again
/// (<see cref="SpaceGameManager"/>). A testing stand-in until the shipyard sells ships.
/// </summary>
[Title( "Unclaimed Ship" ), Category( "SpaceBox" ), Icon( "flag" )]
public class UnclaimedShip : Component
{
	/// <summary>Spawn a random ship from <paramref name="prefabs"/> on the middle pad of each of <paramref name="station"/>'s
	/// docks, nose out, with a full tank, pulse lasers in every slot and a mining laser in the first secondary slot.</summary>
	public static void FillDocks( Ship station, IReadOnlyList<GameObject> prefabs )
	{
		var choices = prefabs?.Where( p => p.IsValid() ).ToList();
		if ( !station.IsValid() || choices is null || choices.Count == 0 ) return;

		foreach ( var dock in station.GetComponentsInChildren<DockZone>() )
		{
			var prefab = choices[Game.Random.Int( 0, choices.Count - 1 )];
			// The middle pad sits at the dock's open end; face out of the dock so you can fly straight out.
			var at = dock.ParkingPoint.WithZ( station.WorldPosition.z );
			var go = prefab.Clone( at, Rotation.FromYaw( dock.WorldRotation.Yaw() ) );
			go.Name = $"{prefab.Name} (unclaimed, {dock.GameObject.Name})";

			var ship = go.GetComponent<Ship>();
			if ( !ship.IsValid() || !go.GetComponentInChildren<ShipInterior>().IsValid() ) { go.Destroy(); continue; }
			ship.RespawnAfterDeath = false;
			go.Components.Create<UnclaimedShip>();
			Fit( ship );
			if ( Networking.IsActive )
			{
				go.Components.GetOrCreate<SectorVisibility>();   // only sent to players with its sector loaded
				go.NetworkSpawn();
				go.Network.SetOwnerTransfer( OwnerTransfer.Fixed );      // only the host hands it out
				go.Network.SetOrphanedMode( NetworkOrphaned.Host );      // its pilot leaving gives it back to the host
			}
		}
	}

	/// <summary>The test loadout (also what a bought ship comes with). Runs before the ship's OnStart, which fits the hardpoints and fills the tank.</summary>
	public static void Fit( Ship ship )
	{
		var laser = Items.Get( "items/pulse_laser.item" );
		var miner = Items.Get( "items/mining_laser.item" );
		if ( ship.GetComponent<ShipLoadout>() is not ShipLoadout loadout ) return;

		loadout.StartingFuel = loadout.FuelCapacity;
		bool minerFitted = false;
		foreach ( var hp in loadout.Hardpoints )
		{
			if ( hp.Group == FireGroup.Secondary && !minerFitted && miner is not null ) { hp.Equipped = miner; minerFitted = true; }
			else hp.Equipped = laser;
		}
	}

	/// <summary>Is <paramref name="ship"/> up for grabs?</summary>
	public static bool Is( Ship ship ) => ship.IsValid() && !ship.IsDead && !ship.IsClaimed && ship.GetComponent<UnclaimedShip>().IsValid();
}
