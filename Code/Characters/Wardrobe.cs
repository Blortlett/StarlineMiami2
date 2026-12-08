using System;

namespace SpaceBox;

/// <summary>
/// A pool of the built-in citizen clothes that one kind of character dresses from (slum civilians, gang members, the
/// casino dealer...). Each <see cref="Slot"/> may be worn (its <see cref="Slot.Chance"/>) and, if so, one of its items is
/// picked. The outfit comes from a seed, so the network only carries the wardrobe's path and that number: every
/// machine builds the same outfit from the same seed (<see cref="Build"/>).
/// </summary>
[AssetType( Name = "Wardrobe", Extension = "wardrobe", Category = "SpaceBox" )]
public class Wardrobe : GameResource
{
	public sealed class Slot
	{
		/// <summary>Just a label (Hair, Hat, Top...).</summary>
		public string Name { get; set; }

		/// <summary>Chance this slot is worn at all (0..1).</summary>
		public float Chance { get; set; } = 1f;

		/// <summary>Give the garment a random colour from its own tint range (items that have one).</summary>
		public bool RandomTint { get; set; }

		public List<Clothing> Items { get; set; } = new();
	}

	public List<Slot> Slots { get; set; } = new();

	/// <summary>Citizen skin tone range (0..1, the avatar "Tint").</summary>
	public float SkinToneMin { get; set; } = 0f;
	public float SkinToneMax { get; set; } = 1f;

	/// <summary>Height range (0..1, 0.5 = normal). Only applied where the dresser scales height.</summary>
	public float HeightMin { get; set; } = 0.5f;
	public float HeightMax { get; set; } = 0.5f;

	/// <summary>The outfit for <paramref name="seed"/>: same seed, same outfit, on every machine.</summary>
	public ClothingContainer Build( int seed )
	{
		var rng = new Random( seed );
		var outfit = new ClothingContainer
		{
			Tint = Lerp( SkinToneMin, SkinToneMax, rng.NextSingle() ),
			Height = Lerp( HeightMin, HeightMax, rng.NextSingle() ),
		};

		foreach ( var slot in Slots )
		{
			// Roll everything every time, so one slot's result never shifts the next slot's picks.
			float roll = rng.NextSingle();
			int pick = slot.Items.Count > 0 ? rng.Next( slot.Items.Count ) : -1;
			float tint = rng.NextSingle();
			if ( pick < 0 || roll >= slot.Chance ) continue;

			var item = slot.Items[pick];
			if ( item is null ) continue;
			if ( outfit.Clothing.Any( e => e.Clothing is not null && !e.Clothing.CanBeWornWith( item ) ) ) continue;   // clash: skip
			var entry = outfit.Add( item );
			if ( slot.RandomTint && entry is not null ) entry.Tint = tint;
		}

		return outfit;
	}

	static float Lerp( float a, float b, float t ) => a + (b - a) * t;

	/// <summary>The wardrobe at a resource path (null if missing).</summary>
	public static Wardrobe Get( string path ) => string.IsNullOrEmpty( path ) ? null : ResourceLibrary.Get<Wardrobe>( path );
}

/// <summary>Putting outfits on a citizen body.</summary>
public static class Outfits
{
	public const string Upper = "wardrobes/civ_upper.wardrobe";
	public const string Slum = "wardrobes/civ_slum.wardrobe";
	public const string Warzone = "wardrobes/civ_warzone.wardrobe";
	public const string Worker = "wardrobes/civ_worker.wardrobe";
	public const string Gang = "wardrobes/gang.wardrobe";
	/// <summary>Station police on foot: police hat, blue shirt, black tactical vest.</summary>
	public const string Police = "wardrobes/police.wardrobe";
	public const string Spacer = "wardrobes/spacer.wardrobe";
	/// <summary>Pirate station: tier 1 pirates (helmets, tactical vests, army trousers).</summary>
	public const string Pirate = "wardrobes/pirate.wardrobe";
	/// <summary>Pirate station: scientists (lab coats).</summary>
	public const string Scientist = "wardrobes/scientist.wardrobe";
	public const string Trader = "wardrobes/staff_trader.wardrobe";
	public const string Broker = "wardrobes/staff_broker.wardrobe";
	public const string ShipDealer = "wardrobes/staff_shipdealer.wardrobe";
	public const string Croupier = "wardrobes/staff_croupier.wardrobe";

	/// <summary>The civilians' everyday clothes for a housing hall (see setup_station.py: NW upper class, SE slums,
	/// NE/SW warzone). A share of street people anywhere are station workers.</summary>
	public static string ForHall( string hall, bool onStreet, Random rng )
	{
		if ( onStreet && rng.NextSingle() < 0.15f ) return Worker;
		return hall switch
		{
			"Ring NW" => Upper,
			"Ring SE" => Slum,
			"Ring NE" or "Ring SW" => Warzone,
			_ => Slum,
		};
	}

	/// <summary>Dress <paramref name="body"/> (a citizen renderer) from <paramref name="wardrobe"/>, replacing whatever it
	/// wore. The clothes are local to this machine (never networked): each machine dresses its own copy of the body.</summary>
	public static void Dress( SkinnedModelRenderer body, Wardrobe wardrobe, int seed )
	{
		if ( !body.IsValid() ) return;
		if ( wardrobe is null ) { Undress( body ); return; }
		body.Tint = Color.White;   // the old per-NPC body tint would stain the skin
		Dress( body, wardrobe.Build( seed ) );
	}

	/// <summary>Dress <paramref name="body"/> in a ready-made outfit (a player's avatar), through its <see cref="Dresser"/>.
	/// The dresser keeps the outfit as its own manual list, so if it ever re-applies itself it puts the same clothes back.</summary>
	public static void Dress( SkinnedModelRenderer body, ClothingContainer outfit )
	{
		if ( !body.IsValid() ) return;
		if ( outfit is null ) { Undress( body ); return; }
		var d = Dresser.GetOrCreate( body );
		d.Source = Dresser.ClothingSource.Manual;
		d.ApplyHeightScale = false;          // bodies stay the size the movement code expects
		d.Clothing = new List<ClothingContainer.ClothingEntry>( outfit.Clothing );
		d.ManualTint = outfit.Tint;
		d.ManualHeight = outfit.Height;
		d.Apply( outfit );
		MarkLocal( body );
	}

	/// <summary>Clothing categories each armor slot takes off the outfit underneath (the torso keeps shirts and t-shirts,
	/// so a vest or an open coat isn't worn on bare skin). Anything else that can't be worn with the armor goes too.</summary>
	static readonly Dictionary<ArmorSlot, HashSet<Clothing.ClothingCategory>> Replaces = new()
	{
		[ArmorSlot.Head] = new()
		{
			Clothing.ClothingCategory.Hat, Clothing.ClothingCategory.HatCap, Clothing.ClothingCategory.HatBeanie,
			Clothing.ClothingCategory.HatFormal, Clothing.ClothingCategory.HatCostume, Clothing.ClothingCategory.HatUniform,
			Clothing.ClothingCategory.HatSpecial, Clothing.ClothingCategory.Headwear, Clothing.ClothingCategory.HeadTech,
			Clothing.ClothingCategory.HeadBand,
		},
		[ArmorSlot.Torso] = new()
		{
			Clothing.ClothingCategory.Tops, Clothing.ClothingCategory.Sweatshirt, Clothing.ClothingCategory.Hoodie,
			Clothing.ClothingCategory.Vest, Clothing.ClothingCategory.Knitwear, Clothing.ClothingCategory.Jacket,
			Clothing.ClothingCategory.Cardigan, Clothing.ClothingCategory.Coat, Clothing.ClothingCategory.Gilet,
		},
		[ArmorSlot.Legs] = new()
		{
			Clothing.ClothingCategory.Bottoms, Clothing.ClothingCategory.Shorts, Clothing.ClothingCategory.Trousers,
			Clothing.ClothingCategory.Jeans, Clothing.ClothingCategory.Skirt, Clothing.ClothingCategory.Dress,
			Clothing.ClothingCategory.Footwear, Clothing.ClothingCategory.Heels, Clothing.ClothingCategory.Sandals,
			Clothing.ClothingCategory.Shoes, Clothing.ClothingCategory.Trainers, Clothing.ClothingCategory.Boots,
			Clothing.ClothingCategory.Slippers,
		},
	};

	/// <summary><paramref name="outfit"/> with <paramref name="armor"/> worn over it: each piece's clothing goes on, and
	/// what it replaces comes off (its slot's categories, and anything it can't be worn with). Returns a new container.</summary>
	public static ClothingContainer WithArmor( ClothingContainer outfit, IEnumerable<ItemDefinition> armor )
	{
		var pieces = (armor ?? Enumerable.Empty<ItemDefinition>()).Where( a => a is not null && a.IsArmor ).ToList();
		if ( outfit is null || pieces.Count == 0 ) return outfit;
		var worn = pieces.SelectMany( a => a.ArmorClothing.Where( c => c is not null ) ).ToList();
		var gone = pieces.SelectMany( a => Replaces.GetValueOrDefault( a.ArmorSlot ) ?? new() ).ToHashSet();

		// A copy (the serialized form keeps tint, height and face shape), minus what the armor replaces.
		var result = ClothingContainer.CreateFromJson( outfit.Serialize() );
		result.Clothing.RemoveAll( e =>
		{
			var c = e.Clothing;
			if ( c is null ) return true;
			if ( c.Type == Clothing.ClothingType.PlayerModel || c.Category == Clothing.ClothingCategory.Skin ) return false;
			return gone.Contains( c.Category ) || worn.Any( w => !w.CanBeWornWith( c ) );
		} );
		foreach ( var w in worn ) result.Add( w );
		return result;
	}

	/// <summary>Take the clothes off (the plain citizen).</summary>
	public static void Undress( SkinnedModelRenderer body )
	{
		if ( body?.GetComponent<Dresser>() is not Dresser d ) return;
		d.Clothing = new();
		d.Clear();
	}

	/// <summary>The clothing objects and the dresser Apply made: this machine's own, not sent or saved.</summary>
	static void MarkLocal( SkinnedModelRenderer body )
	{
		foreach ( var child in body.GameObject.Children )
			if ( child.Name.StartsWith( "Clothing" ) ) child.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
	}
}
