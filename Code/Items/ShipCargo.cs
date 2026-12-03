namespace SpaceBox;

/// <summary>
/// A ship's cargo hold: slot storage like the player inventory (same <see cref="ItemContainer"/> maths),
/// sized by <see cref="Capacity"/>. NPC miners mine into it. When the ship is destroyed, 40% of the hold
/// is lost (<see cref="CargoLoss"/>) and the rest floats out as pickups.
///
/// Later the same component holds the player ship's cargo and what NPCs sell at the station.
/// Host-authoritative, like every <see cref="ItemContainer"/>.
/// </summary>
[Title( "Ship Cargo" ), Category( "SpaceBox" ), Icon( "inventory" )]
public class ShipCargo : ItemContainer
{
	/// <summary>Number of slots in the hold.</summary>
	[Property, Title( "Slots" )] public int Size { get; set; } = 24;

	public override int SlotCount => Size;

	/// <summary>No slot has room for anything (every slot holds a full stack).</summary>
	public bool IsFull => Slots.All( s => s is not null && s.Count >= s.Item.MaxStack );

	Ship _ship;

	protected override void OnStart()
	{
		// Host side: the contents are the host's. Ship.Destroyed fires where the ship is simulated: for NPC ships that's
		// the host. A player's own ship's hold is scattered with their death drop (PlayerInventory.RequestDeathDrop).
		if ( !Net.IsAuthority ) return;
		_ship = GetComponent<Ship>();
		if ( _ship.IsValid() ) _ship.Destroyed += OnShipDestroyed;
	}

	protected override void OnDestroy()
	{
		if ( _ship.IsValid() ) _ship.Destroyed -= OnShipDestroyed;
	}

	void OnShipDestroyed( Ship ship )
	{
		var at = ship.WorldPosition;
		CargoLoss.Scatter( Scene, at, CargoLoss.Apply( Clear() ) );
	}
}
