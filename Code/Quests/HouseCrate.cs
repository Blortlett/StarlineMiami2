namespace SpaceBox;

/// <summary>
/// The big crate in the back room of a lived-in slum house (placed by Tools/setup_station.py).
///
/// Until the house has an owner it's a <see cref="Lootbox"/> like the small crates: anyone can search it, and the first
/// open rolls its loot table. Once the host gives the house to a player (<see cref="HouseLocks.Allocate"/>) its loot is
/// wiped (<see cref="Lootbox.HostWipe"/>) and from then on it's that player's storage crate: it opens the Cargo window on
/// their own container - one that lives on the player object (<see cref="PlayerPilot.HomeCrate"/>), so it's kept while
/// they're away - and only for them. Houses never lose their owner, so it never turns back into a lootbox. The host
/// checks the same before moving anything (<see cref="PlayerInventory"/>'s cargo requests).
/// </summary>
[Title( "House Crate" ), Category( "SpaceBox/Quests" ), Icon( "inventory" )]
public class HouseCrate : Lootbox
{
	/// <summary>Its house (hall and number).</summary>
	[Property] public string Hall { get; set; }
	[Property] public int House { get; set; }

	public HouseCrate()
	{
		Prompt = "Search crate";
		Range = 110f;
	}

	StationHouse _house;
	public StationHouse HouseRef => _house.IsValid() ? _house
		: _house = StationHouse.In( Ship ).FirstOrDefault( h => h.Number == House && h.Hall == Hall );

	/// <summary>Its house has an owner: it's their storage crate, not a lootbox.</summary>
	public bool IsStorage => HouseLocks.Of( Scene )?.IsOwned( HouseRef ) == true;

	public override bool IsLooting => !IsStorage;

	/// <summary>A lootbox: its loot. A storage crate: the owner's home crate (nothing for anyone else).</summary>
	public override ShipCargo CargoFor( PlayerCharacter character ) => !IsStorage ? base.CargoFor( character )
		: HouseLocks.Of( Scene )?.IsOwnedBy( HouseRef, character ) == true ? character?.Player?.HomeCrate : null;

	/// <summary>A lootbox: anyone. A storage crate: only the house's owner.</summary>
	public override bool CanOpen( PlayerCharacter character ) => !IsStorage ? base.CanOpen( character )
		: CanInteract( character ) && CargoFor( character ).IsValid();

	protected override string ClosedReason => "It's not your crate";

	public override string GetPrompt( PlayerCharacter character ) =>
		character?.OpenCargo == this ? "Close" : IsStorage ? "Open storage crate" : Prompt;
}
