using System;

namespace SpaceBox;

/// <summary>
/// What a <see cref="Lootbox"/> holds the first time anyone opens it, as a data asset (<c>.loot</c>) editable in the
/// editor. Each entry is rolled on its own: with <see cref="LootEntry.Chance"/> it gives Min..Max of its item.
/// </summary>
[AssetType( Name = "Loot Table", Extension = "loot", Category = "SpaceBox" )]
public class LootTable : GameResource
{
	[Property] public List<LootEntry> Entries { get; set; } = new();

	/// <summary>Roll the table (host side): the stacks to put in the box.</summary>
	public List<ItemStack> Roll( Random rng )
	{
		var got = new List<ItemStack>();
		foreach ( var e in Entries )
		{
			if ( e?.Item is null || rng.NextDouble() >= e.Chance ) continue;
			int lo = Math.Max( 1, Math.Min( e.Min, e.Max ) ), hi = Math.Max( lo, Math.Max( e.Min, e.Max ) );
			got.Add( new ItemStack( e.Item, rng.Next( lo, hi + 1 ) ) );
		}
		return got;
	}
}

/// <summary>One line of a <see cref="LootTable"/>.</summary>
public class LootEntry
{
	[Property] public ItemDefinition Item { get; set; }
	[Property] public int Min { get; set; } = 1;
	[Property] public int Max { get; set; } = 1;
	/// <summary>0..1: how likely this line is to drop at all.</summary>
	[Property, Range( 0f, 1f )] public float Chance { get; set; } = 1f;
}
