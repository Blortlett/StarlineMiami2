namespace SpaceBox;

/// <summary>
/// A trader on a station. E opens the trade window, where you sell items from your inventory for
/// credits at each item's <see cref="ItemDefinition.SellPrice"/>. (Buying - ships first - comes later.)
/// </summary>
[Title( "Trader" ), Category( "SpaceBox/Building" ), Icon( "storefront" )]
public class Trader : Interactable
{
	protected override void OnStart() => DressStaff( Outfits.Trader );

	public Trader()
	{
		Prompt = "Trade";
		Range = 150f;
	}

	public override string GetPrompt( PlayerCharacter character ) => character?.OpenTrader == this ? "Close" : "Trade";

	public override void Interact( PlayerCharacter character )
	{
		character.OpenTrader = character.OpenTrader == this ? null : this;
		if ( character.OpenTrader == this && character.Player?.Inventory is PlayerInventory inv ) inv.IsOpen = true;
	}

	/// <summary>Sell up to <paramref name="count"/> of an item (host side: <see cref="PlayerInventory.RequestSell"/>). Returns
	/// credits earned.</summary>
	public int Sell( PlayerInventory inv, ItemDefinition item, int count )
	{
		if ( item is null || item.SellPrice <= 0 ) return 0;
		count = System.Math.Min( count, inv.Count( item ) );
		if ( count <= 0 || !inv.Remove( item, count ) ) return 0;
		int credits = count * item.SellPrice;
		inv.AddCredits( credits );
		inv.Notify( $"Sold {count} {item.DisplayName} for {credits} CR" );
		return credits;
	}
}
