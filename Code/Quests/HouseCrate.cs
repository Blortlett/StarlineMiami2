namespace SpaceBox;

/// <summary>
/// The storage crate in a lived-in slum house (placed by Tools/setup_station.py). It opens the Cargo window on its owner's
/// own crate - a container that lives on the player object (<see cref="PlayerPilot.HomeCrate"/>), so it's kept while
/// they're away - and only for the player the house belongs to (<see cref="HouseLocks"/>). The host checks the same
/// before moving anything (<see cref="PlayerInventory"/>'s cargo requests).
/// </summary>
[Title( "House Crate" ), Category( "SpaceBox/Quests" ), Icon( "inventory" )]
public class HouseCrate : CargoHold
{
	/// <summary>Its house (hall and number).</summary>
	[Property] public string Hall { get; set; }
	[Property] public int House { get; set; }

	public HouseCrate()
	{
		Prompt = "Storage crate";
		Range = 110f;
	}

	StationHouse _house;
	public StationHouse HouseRef => _house.IsValid() ? _house
		: _house = StationHouse.In( Ship ).FirstOrDefault( h => h.Number == House && h.Hall == Hall );

	public override ShipCargo CargoFor( PlayerCharacter character ) => character?.Player?.HomeCrate;

	public override bool CanInteract( PlayerCharacter character ) =>
		Active && character.IsValid() && !character.IsEva && Ship.IsValid() && character.Ship == Ship;

	/// <summary>Only the house's owner.</summary>
	public override bool CanOpen( PlayerCharacter character ) =>
		CanInteract( character ) && HouseLocks.Of( Scene )?.IsOwnedBy( HouseRef, character ) == true && CargoFor( character ).IsValid();

	protected override string ClosedReason => "It's not your crate";

	public override string GetPrompt( PlayerCharacter character ) => character?.OpenCargo == this ? "Close" : "Open storage crate";
}
