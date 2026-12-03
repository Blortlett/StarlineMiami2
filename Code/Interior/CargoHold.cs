namespace SpaceBox;

/// <summary>
/// The cargo hold inside a ship (the Prospector's is near the rear airlock): E opens the Cargo window, the ship's
/// <see cref="ShipCargo"/> next to your inventory, with drag and drop both ways and Take All.
/// On a <see cref="Boardable"/> NPC ship it only opens once the ship is derelict (the captain is dead); until then it
/// says "The captain won't let you". A ship with no <see cref="Boardable"/> (later: your own) always opens.
/// </summary>
[Title( "Cargo Hold" ), Category( "SpaceBox/Interior" ), Icon( "inventory_2" )]
public class CargoHold : Interactable
{
	public CargoHold()
	{
		Prompt = "Cargo hold";
		Range = 110f;
	}

	public ShipCargo Cargo => Ship?.GetComponent<ShipCargo>();

	/// <summary>Standing inside this ship, on foot.</summary>
	public override bool CanInteract( PlayerCharacter character ) =>
		base.CanInteract( character ) && character.IsValid() && !character.IsEva && Ship.IsValid() && !Ship.IsDead && character.Ship == Ship && Cargo.IsValid();

	/// <summary>Would the Cargo window open for this character (captain dead, or not an NPC ship)?</summary>
	public bool CanOpen( PlayerCharacter character ) =>
		CanInteract( character ) && (Ship.GetComponent<Boardable>() is not Boardable b || b.IsDerelict);

	public override string GetPrompt( PlayerCharacter character ) => character?.OpenCargo == this ? "Close" : "Open cargo hold";

	public override void Interact( PlayerCharacter character )
	{
		if ( character.OpenCargo == this ) { character.CloseCargo(); return; }
		if ( !CanOpen( character ) ) { Toast.Warn( "The captain won't let you" ); return; }
		character.OpenCargoHold( this );
	}
}
