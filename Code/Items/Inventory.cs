using System;

namespace SpaceBox;

/// <summary>One inventory slot's contents.</summary>
public sealed class ItemStack
{
	public ItemDefinition Item { get; set; }
	public int Count { get; set; }
	public ItemStack( ItemDefinition item, int count ) { Item = item; Count = count; }
	public ItemStack Clone() => new( Item, Count );
}

/// <summary>
/// The player's storage: 6 hotbar slots (0-5) followed by a 6x4 bag (6-29).
///
/// All changes go through the methods here, so that later they can become requests the host
/// validates (multiplayer) and so the whole thing serialises to plain data (saving). Changes bump
/// <see cref="Version"/>, which the HUD watches.
/// </summary>
[Title( "Player Inventory" ), Category( "SpaceBox" ), Icon( "backpack" )]
public class PlayerInventory : Component
{
	public const int HotbarSize = 6;
	public const int BagSize = 24;
	public const int TotalSlots = HotbarSize + BagSize;

	/// <summary>The inventory of this machine's player.</summary>
	public static PlayerInventory Local { get; private set; }

	/// <summary>Given on first spawn and after every death (e.g. the Hand Miner).</summary>
	[Property] public List<ItemAmount> StarterKit { get; set; } = new();

	public ItemStack[] Slots { get; } = new ItemStack[TotalSlots];

	/// <summary>Selected hotbar slot (0-5).</summary>
	public int ActiveHotbar { get; set; }
	public ItemStack ActiveItem => Slots[ActiveHotbar];

	/// <summary>Tab inventory panel open.</summary>
	public bool IsOpen { get; set; }

	public int Credits { get; private set; }

	/// <summary>Bumped on every change; cheap change detection for UI.</summary>
	public int Version { get; private set; }

	protected override void OnStart()
	{
		if ( IsProxy ) return;
		Local = this;
		GiveStarterKit();
	}

	protected override void OnDestroy()
	{
		if ( Local == this ) Local = null;
	}

	public void GiveStarterKit()
	{
		foreach ( var a in StarterKit )
			if ( a.Item is not null ) Add( a.Item, a.Count, preferHotbar: true );
	}

	// ───────────────────────────── Queries ─────────────────────────────

	public int Count( ItemDefinition item ) => Slots.Where( s => s?.Item == item ).Sum( s => s.Count );

	public bool Has( ItemDefinition item, int count ) => Count( item ) >= count;

	/// <summary>How many of <paramref name="item"/> would fit.</summary>
	public int SpaceFor( ItemDefinition item ) => SpaceFor( Slots, item );

	public bool CanAdd( ItemDefinition item, int count ) => SpaceFor( item ) >= count;

	/// <summary>Would removing <paramref name="remove"/> and then adding <paramref name="add"/> succeed? (for crafting/refunds)</summary>
	public bool CanExchange( IEnumerable<ItemAmount> remove, IEnumerable<ItemAmount> add )
	{
		var sim = Slots.Select( s => s?.Clone() ).ToArray();
		foreach ( var r in remove ?? Enumerable.Empty<ItemAmount>() )
			if ( !RemoveFrom( sim, r.Item, r.Count ) ) return false;
		foreach ( var a in add ?? Enumerable.Empty<ItemAmount>() )
			if ( AddTo( sim, a.Item, a.Count, false ) > 0 ) return false;
		return true;
	}

	// ───────────────────────────── Changes ─────────────────────────────

	/// <summary>Adds what fits; returns how many didn't.</summary>
	public int Add( ItemDefinition item, int count, bool preferHotbar = false )
	{
		int left = AddTo( Slots, item, count, preferHotbar );
		Version++;
		return left;
	}

	/// <summary>All or nothing.</summary>
	public bool TryAdd( ItemDefinition item, int count )
	{
		if ( !CanAdd( item, count ) ) return false;
		Add( item, count );
		return true;
	}

	public bool Remove( ItemDefinition item, int count )
	{
		if ( !Has( item, count ) ) return false;
		RemoveFrom( Slots, item, count );
		Version++;
		return true;
	}

	/// <summary>Remove and add as one transaction; nothing changes if it can't all happen.</summary>
	public bool Exchange( IEnumerable<ItemAmount> remove, IEnumerable<ItemAmount> add )
	{
		if ( !CanExchange( remove, add ) ) return false;
		foreach ( var r in remove ?? Enumerable.Empty<ItemAmount>() ) RemoveFrom( Slots, r.Item, r.Count );
		foreach ( var a in add ?? Enumerable.Empty<ItemAmount>() ) AddTo( Slots, a.Item, a.Count, false );
		Version++;
		return true;
	}

	/// <summary>Drag and drop: merge into a matching stack, otherwise swap.</summary>
	public void Move( int from, int to )
	{
		if ( from == to || from < 0 || to < 0 || from >= TotalSlots || to >= TotalSlots ) return;
		var a = Slots[from]; var b = Slots[to];
		if ( a is null ) return;

		if ( b is not null && b.Item == a.Item && b.Count < b.Item.MaxStack )
		{
			int moved = Math.Min( a.Count, b.Item.MaxStack - b.Count );
			b.Count += moved; a.Count -= moved;
			if ( a.Count <= 0 ) Slots[from] = null;
		}
		else
		{
			Slots[to] = a; Slots[from] = b;
		}
		Version++;
	}

	/// <summary>Take a whole slot out (e.g. to equip it on the ship).</summary>
	public ItemStack TakeSlot( int slot )
	{
		var s = Slots[slot];
		Slots[slot] = null;
		Version++;
		return s;
	}

	/// <summary>Put a stack into a specific empty slot (or merge). Returns false if it doesn't fit there.</summary>
	public bool PutInSlot( int slot, ItemStack stack )
	{
		var cur = Slots[slot];
		if ( cur is null ) { Slots[slot] = stack; Version++; return true; }
		if ( cur.Item == stack.Item && cur.Count + stack.Count <= cur.Item.MaxStack ) { cur.Count += stack.Count; Version++; return true; }
		return false;
	}

	public void AddCredits( int amount ) { Credits += amount; Version++; }

	/// <summary>Empties everything (death). Returns what was held, for scattering.</summary>
	public List<ItemStack> Clear()
	{
		var all = Slots.Where( s => s is not null ).ToList();
		Array.Clear( Slots );
		Version++;
		return all;
	}

	// ───────────────────────────── Internals ─────────────────────────────

	static int SpaceFor( ItemStack[] slots, ItemDefinition item )
	{
		if ( item is null ) return 0;
		int space = 0;
		foreach ( var s in slots )
			space += s is null ? item.MaxStack : s.Item == item ? Math.Max( 0, item.MaxStack - s.Count ) : 0;
		return space;
	}

	static int AddTo( ItemStack[] slots, ItemDefinition item, int count, bool preferHotbar )
	{
		if ( item is null || count <= 0 ) return count;

		// Top up existing stacks first.
		for ( int i = 0; i < slots.Length && count > 0; i++ )
		{
			var s = slots[i];
			if ( s is null || s.Item != item || s.Count >= item.MaxStack ) continue;
			int n = Math.Min( count, item.MaxStack - s.Count );
			s.Count += n; count -= n;
		}

		// Then empty slots: bag first (keeps the hotbar for things you chose), or hotbar first for tools.
		IEnumerable<int> order = preferHotbar
			? Enumerable.Range( 0, slots.Length )
			: Enumerable.Range( HotbarSize, BagSize ).Concat( Enumerable.Range( 0, HotbarSize ) );
		foreach ( var i in order )
		{
			if ( count <= 0 ) break;
			if ( slots[i] is not null ) continue;
			int n = Math.Min( count, item.MaxStack );
			slots[i] = new ItemStack( item, n ); count -= n;
		}
		return count;
	}

	static bool RemoveFrom( ItemStack[] slots, ItemDefinition item, int count )
	{
		if ( slots.Where( s => s?.Item == item ).Sum( s => s.Count ) < count ) return false;
		for ( int i = slots.Length - 1; i >= 0 && count > 0; i-- )
		{
			var s = slots[i];
			if ( s is null || s.Item != item ) continue;
			int n = Math.Min( count, s.Count );
			s.Count -= n; count -= n;
			if ( s.Count <= 0 ) slots[i] = null;
		}
		return true;
	}
}
