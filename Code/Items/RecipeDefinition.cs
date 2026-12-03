namespace SpaceBox;

/// <summary>Where a recipe is made.</summary>
public enum CraftStation
{
	/// <summary>Placed by hand in build mode (B): Smeltery, Crafting Station...</summary>
	Build,
	/// <summary>Processes Rock into basic resources.</summary>
	Smeltery,
	/// <summary>Crafts ship modules and ammo.</summary>
	CraftingStation,
}

/// <summary>
/// A recipe, as a data asset (<c>.recipe</c>): inputs -> output item, or (for build mode) inputs -> a
/// placeable prefab. Crafting is instant and all-or-nothing: if the output won't fit, nothing happens.
/// </summary>
[AssetType( Name = "Recipe", Extension = "recipe", Category = "SpaceBox" )]
public class RecipeDefinition : GameResource
{
	[Property] public string DisplayName { get; set; } = "Recipe";
	[Property, TextArea] public string Description { get; set; }
	[Property] public CraftStation Station { get; set; } = CraftStation.CraftingStation;
	[Property] public List<ItemAmount> Inputs { get; set; } = new();
	/// <summary>Position in its station's list (lowest first).</summary>
	[Property] public int SortOrder { get; set; }

	[Property, Group( "Output" )] public ItemDefinition Output { get; set; }
	[Property, Group( "Output" )] public int OutputCount { get; set; } = 1;

	/// <summary>Build recipes: prefab path of the piece to place (e.g. "prefabs/placeables/smeltery.prefab").</summary>
	[Property, Group( "Build" )] public string PlaceablePrefab { get; set; }
	/// <summary>Build recipes: floor footprint in ship-local units (x = length, y = width).</summary>
	[Property, Group( "Build" )] public Vector2 Footprint { get; set; } = new( 60, 60 );

	public static IEnumerable<RecipeDefinition> For( CraftStation station ) =>
		ResourceLibrary.GetAll<RecipeDefinition>().Where( r => r.Station == station ).OrderBy( r => r.SortOrder ).ThenBy( r => r.ResourcePath );

	public IEnumerable<ItemAmount> OutputAmounts => Output is null ? Enumerable.Empty<ItemAmount>() : new[] { new ItemAmount { Item = Output, Count = OutputCount } };

	public bool HasInputs( PlayerInventory inv ) => Inputs.All( i => i.Item is null || inv.Has( i.Item, i.Count ) );

	/// <summary>Instant craft into the inventory, with a warning if it can't happen. Host side
	/// (<see cref="PlayerInventory.RequestCraft"/>).</summary>
	public bool TryCraft( PlayerInventory inv )
	{
		if ( !HasInputs( inv ) ) { inv.Notify( $"Not enough materials for {DisplayName}", true ); return false; }
		if ( !inv.Exchange( Inputs, OutputAmounts ) ) { inv.Notify( "Inventory full - make room first", true ); return false; }
		inv.Notify( $"+{OutputCount} {Output?.DisplayName}" );
		return true;
	}
}

/// <summary>Lookups for recipe assets by key ("craft_pistol" = recipes/craft_pistol.recipe).</summary>
public static class Recipes
{
	public static RecipeDefinition Get( string key ) => ResourceLibrary.Get<RecipeDefinition>( $"recipes/{key}.recipe" );
}
