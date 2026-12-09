using System;

namespace SpaceBox;

/// <summary>
/// What a <see cref="Lootbox"/> holds the first time anyone opens it, as a data asset (<c>.loot</c>) editable in the
/// editor.
///
/// <see cref="Entries"/> is the pool of everyday stacks. With <see cref="MaxStacks"/> 0 every entry is rolled on its own
/// (with <see cref="LootEntry.Chance"/>). With <see cref="MaxStacks"/> above 0 the box gets <see cref="MinStacks"/>..
/// <see cref="MaxStacks"/> stacks of different entries, picked by <see cref="LootEntry.Weight"/>.
///
/// <see cref="Picks"/> are extras rolled first: each gives, with its chance, one item chosen at random from its list
/// (a random rusty gun, a random armor piece). A pick marked <see cref="LootPick.TakesStack"/> uses up one of the
/// box's stacks; the others come on top.
/// </summary>
[AssetType( Name = "Loot Table", Extension = "loot", Category = "SpaceBox" )]
public class LootTable : GameResource
{
	[Property] public List<LootEntry> Entries { get; set; } = new();

	/// <summary>Different stacks in the box (picks that take a stack included). 0 = roll every entry on its own.</summary>
	[Property, Group( "Stacks" )] public int MinStacks { get; set; }
	[Property, Group( "Stacks" )] public int MaxStacks { get; set; }

	/// <summary>One-of-a-list extras: a random gun, a random armor piece.</summary>
	[Property] public List<LootPick> Picks { get; set; } = new();

	/// <summary>Roll the table (host side): the stacks to put in the box.</summary>
	public List<ItemStack> Roll( Random rng )
	{
		var got = new List<ItemStack>();
		int stacks = MaxStacks > 0 ? rng.Next( Math.Max( 0, Math.Min( MinStacks, MaxStacks ) ), MaxStacks + 1 ) : -1;

		foreach ( var p in Picks )
		{
			var items = p?.Items?.Where( i => i is not null ).ToList();
			if ( items is null || items.Count == 0 || rng.NextDouble() >= p.Chance ) continue;
			if ( p.TakesStack && stacks == 0 ) continue;
			got.Add( new ItemStack( items[rng.Next( items.Count )], Count( rng, p.Min, p.Max ) ) );
			if ( p.TakesStack && stacks > 0 ) stacks--;
		}

		var pool = Entries.Where( e => e?.Item is not null ).ToList();
		if ( stacks < 0 )
		{
			foreach ( var e in pool )
				if ( rng.NextDouble() < e.Chance ) got.Add( new ItemStack( e.Item, Count( rng, e.Min, e.Max ) ) );
			return got;
		}

		// Weighted picks without repeats: every stack a different item.
		pool.RemoveAll( e => e.Weight <= 0f || got.Any( s => s.Item == e.Item ) );
		for ( ; stacks > 0 && pool.Count > 0; stacks-- )
		{
			double r = rng.NextDouble() * pool.Sum( e => e.Weight );
			var e = pool.FirstOrDefault( x => (r -= x.Weight) < 0 ) ?? pool[^1];
			pool.Remove( e );
			got.Add( new ItemStack( e.Item, Count( rng, e.Min, e.Max ) ) );
		}
		return got;
	}

	static int Count( Random rng, int min, int max )
	{
		int lo = Math.Max( 1, Math.Min( min, max ) ), hi = Math.Max( lo, Math.Max( min, max ) );
		return rng.Next( lo, hi + 1 );
	}
}

/// <summary>One line of a <see cref="LootTable"/>.</summary>
public class LootEntry
{
	[Property] public ItemDefinition Item { get; set; }
	[Property] public int Min { get; set; } = 1;
	[Property] public int Max { get; set; } = 1;
	/// <summary>0..1: how likely this line is to drop at all (only when the table doesn't limit its stacks).</summary>
	[Property, Range( 0f, 1f )] public float Chance { get; set; } = 1f;
	/// <summary>How often this line is picked, against the others (only when the table limits its stacks).</summary>
	[Property] public float Weight { get; set; } = 1f;
}

/// <summary>An extra in a <see cref="LootTable"/>: with <see cref="Chance"/>, one item picked at random from <see cref="Items"/>.</summary>
public class LootPick
{
	[Property] public List<ItemDefinition> Items { get; set; } = new();
	[Property, Range( 0f, 1f )] public float Chance { get; set; } = 1f;
	[Property] public int Min { get; set; } = 1;
	[Property] public int Max { get; set; } = 1;
	/// <summary>Uses up one of the table's stacks (the rusty gun does); off = comes on top (armor).</summary>
	[Property] public bool TakesStack { get; set; }
}
