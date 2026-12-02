namespace SpaceBox;

public enum ItemKind
{
	Resource,
	Ammo,
	Tool,
	/// <summary>Equips into a ship weapon slot (weapons, mining laser; later shields, thrusters...).</summary>
	ShipModule,
}

/// <summary>
/// An item type, as a data asset (<c>.item</c>) editable in the editor. Inventories hold references to
/// these plus a count. Everything about an item that isn't code lives here.
/// </summary>
[AssetType( Name = "Item", Extension = "item", Category = "SpaceBox" )]
public class ItemDefinition : GameResource
{
	[Property] public string DisplayName { get; set; } = "Item";
	[Property, TextArea] public string Description { get; set; }
	[Property] public ItemKind Kind { get; set; } = ItemKind.Resource;
	[Property] public int MaxStack { get; set; } = 50;

	/// <summary>Placeholder icon until we have art: a coloured tile with a short label.</summary>
	[Property, Group( "Icon" )] public string ShortName { get; set; } = "?";
	[Property, Group( "Icon" )] public Color IconColor { get; set; } = Color.Gray;

	/// <summary>Ship modules: the <see cref="Weapon"/> component type to mount on the hardpoint (e.g. "PulseLaser").</summary>
	[Property, Group( "Ship Module" )] public string WeaponType { get; set; }

	/// <summary>Weapons that use ammo: the item consumed per shot, drawn from the pilot's inventory.</summary>
	[Property, Group( "Ship Module" )] public ItemDefinition AmmoItem { get; set; }

	/// <summary>Credits a trader pays for one.</summary>
	[Property, Group( "Trade" )] public int SellPrice { get; set; } = 1;

	public override string ToString() => DisplayName;
}

/// <summary>An item and how many, used in recipes and starter kits.</summary>
public class ItemAmount
{
	[Property] public ItemDefinition Item { get; set; }
	[Property] public int Count { get; set; } = 1;
}

/// <summary>Lookups for the item assets the game code needs by name (resources, tools...).</summary>
public static class Items
{
	public static ItemDefinition Get( string path ) => ResourceLibrary.Get<ItemDefinition>( path );

	public static ItemDefinition Rock => Get( "items/rock.item" );
	public static ItemDefinition Fuel => Get( "items/fuel.item" );
	public static ItemDefinition Metal => Get( "items/metal.item" );
	public static ItemDefinition HandMiner => Get( "items/hand_miner.item" );
}
