namespace SpaceBox;

/// <summary>
/// A Smeltery or Crafting Station. E opens its window (recipes for <see cref="Station"/>); crafting is
/// instant and goes into your inventory. Walking away closes it.
/// </summary>
[Title( "Crafting Bench" ), Category( "SpaceBox/Building" ), Icon( "precision_manufacturing" )]
public class CraftingBench : Interactable
{
	[Property] public CraftStation Station { get; set; } = CraftStation.CraftingStation;

	public override string GetPrompt( PlayerCharacter character ) =>
		character?.OpenBench == this ? "Close" : $"Use {Prompt}";

	public override void Interact( PlayerCharacter character )
	{
		character.OpenBench = character.OpenBench == this ? null : this;
		if ( character.OpenBench == this && character.Player?.Inventory is PlayerInventory inv ) inv.IsOpen = true;
	}

	public IEnumerable<RecipeDefinition> Recipes => RecipeDefinition.For( Station );
}

/// <summary>
/// Marks something placed in build mode, so it can be removed (right click) for a full refund of the
/// recipe's materials - if they fit in your inventory.
/// </summary>
[Title( "Placed Piece" ), Category( "SpaceBox/Building" ), Icon( "construction" )]
public class PlacedPiece : Component
{
	[Property] public RecipeDefinition Recipe { get; set; }

	/// <summary>Footprint in ship-local units, before rotation.</summary>
	[Property] public Vector2 Footprint { get; set; } = new( 60, 60 );

	// Pieces are spawned and removed by the host; every machine re-collects its interior's walls when one comes or goes.
	protected override void OnStart() => GetComponentInParent<ShipInterior>()?.RequestRebuild();
	protected override void OnDestroy() => GetComponentInParent<ShipInterior>()?.RequestRebuild();
}
