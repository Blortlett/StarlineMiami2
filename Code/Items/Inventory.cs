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
/// Slot storage for items: a fixed number of slots, each empty or holding one <see cref="ItemStack"/>.
/// The base of <see cref="PlayerInventory"/> (your pockets) and <see cref="ShipCargo"/> (a ship's hold).
///
/// All changes go through the methods here, so that later they can become requests the host
/// validates (multiplayer) and so the whole thing serialises to plain data (saving). Changes bump
/// <see cref="Version"/>, which the HUD watches.
/// </summary>
public abstract class ItemContainer : Component
{
	/// <summary>How many slots this container has.</summary>
	public abstract int SlotCount { get; }

	/// <summary>The slots. Sized from <see cref="SlotCount"/> on first use (and resized, keeping contents, if it changes).</summary>
	public ItemStack[] Slots
	{
		get
		{
			int n = Math.Max( 0, SlotCount );
			if ( _slots is null ) _slots = new ItemStack[n];
			else if ( _slots.Length != n ) Array.Resize( ref _slots, n );
			return _slots;
		}
	}
	ItemStack[] _slots;

	/// <summary>Bumped on every change; cheap change detection for UI.</summary>
	public int Version { get; protected set; }

	/// <summary>Order in which empty slots are filled by <see cref="Add"/>.</summary>
	protected virtual IEnumerable<int> FillOrder( bool preferHotbar ) => Enumerable.Range( 0, Slots.Length );

	// ───────────────────────────── Queries ─────────────────────────────

	public int Count( ItemDefinition item ) => Slots.Where( s => s?.Item == item ).Sum( s => s.Count );

	/// <summary>Everything held, all items together.</summary>
	public int TotalCount => Slots.Where( s => s is not null ).Sum( s => s.Count );

	public bool IsEmpty => Slots.All( s => s is null );

	public bool Has( ItemDefinition item, int count ) => Count( item ) >= count;

	/// <summary>How many of <paramref name="item"/> would fit.</summary>
	public int SpaceFor( ItemDefinition item ) => SpaceFor( Slots, item );

	/// <summary>How many of <paramref name="item"/> this container holds when it's full of nothing else.</summary>
	public int Capacity( ItemDefinition item ) => item is null ? 0 : Slots.Length * item.MaxStack;

	public bool CanAdd( ItemDefinition item, int count ) => SpaceFor( item ) >= count;

	/// <summary>Would removing <paramref name="remove"/> and then adding <paramref name="add"/> succeed? (for crafting/refunds)</summary>
	public bool CanExchange( IEnumerable<ItemAmount> remove, IEnumerable<ItemAmount> add )
	{
		var sim = Slots.Select( s => s?.Clone() ).ToArray();
		foreach ( var r in remove ?? Enumerable.Empty<ItemAmount>() )
			if ( !RemoveFrom( sim, r.Item, r.Count ) ) return false;
		foreach ( var a in add ?? Enumerable.Empty<ItemAmount>() )
			if ( AddTo( sim, a.Item, a.Count, FillOrder( false ) ) > 0 ) return false;
		return true;
	}

	// ───────────────────────────── Changes ─────────────────────────────

	/// <summary>Adds what fits; returns how many didn't.</summary>
	public int Add( ItemDefinition item, int count, bool preferHotbar = false )
	{
		int left = AddTo( Slots, item, count, FillOrder( preferHotbar ) );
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
		foreach ( var a in add ?? Enumerable.Empty<ItemAmount>() ) AddTo( Slots, a.Item, a.Count, FillOrder( false ) );
		Version++;
		return true;
	}

	/// <summary>Drag and drop: merge into a matching stack, otherwise swap.</summary>
	public void Move( int from, int to )
	{
		var slots = Slots;
		if ( from == to || from < 0 || to < 0 || from >= slots.Length || to >= slots.Length ) return;
		var a = slots[from]; var b = slots[to];
		if ( a is null ) return;

		if ( b is not null && b.Item == a.Item && b.Count < b.Item.MaxStack )
		{
			int moved = Math.Min( a.Count, b.Item.MaxStack - b.Count );
			b.Count += moved; a.Count -= moved;
			if ( a.Count <= 0 ) slots[from] = null;
		}
		else
		{
			slots[to] = a; slots[from] = b;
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

	/// <summary>
	/// Move one slot's stack into <paramref name="other"/> (drag between two containers). What doesn't
	/// fit stays here. Returns how many moved.
	/// </summary>
	public int TransferSlot( int slot, ItemContainer other )
	{
		var s = Slots[slot];
		if ( s is null || other is null || other == this ) return 0;
		int left = other.Add( s.Item, s.Count );
		int moved = s.Count - left;
		s.Count = left;
		if ( s.Count <= 0 ) Slots[slot] = null;
		Version++;
		return moved;
	}

	/// <summary>Take All: move everything that fits into <paramref name="other"/>. Returns how many items moved.</summary>
	public int TakeAllInto( ItemContainer other )
	{
		int moved = 0;
		for ( int i = 0; i < Slots.Length; i++ ) moved += TransferSlot( i, other );
		return moved;
	}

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

	static int AddTo( ItemStack[] slots, ItemDefinition item, int count, IEnumerable<int> order )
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

		// Then empty slots, in the container's fill order.
		foreach ( var i in order )
		{
			if ( count <= 0 ) break;
			if ( i < 0 || i >= slots.Length || slots[i] is not null ) continue;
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

/// <summary>
/// The player's storage: 6 hotbar slots (0-5) followed by a 6x4 bag (6-29). The slot maths lives in
/// <see cref="ItemContainer"/>; this adds the hotbar, the starter kit and credits.
/// </summary>
[Title( "Player Inventory" ), Category( "SpaceBox" ), Icon( "backpack" )]
public class PlayerInventory : ItemContainer
{
	public const int HotbarSize = 6;
	public const int BagSize = 24;
	public const int TotalSlots = HotbarSize + BagSize;

	public override int SlotCount => TotalSlots;

	/// <summary>The inventory of this machine's player.</summary>
	public static PlayerInventory Local { get; private set; }

	/// <summary>Given on first spawn and after every death (e.g. the Hand Miner).</summary>
	[Property] public List<ItemAmount> StarterKit { get; set; } = new();

	/// <summary>Selected hotbar slot (0-5).</summary>
	public int ActiveHotbar { get; set; }
	public ItemStack ActiveItem => Slots[ActiveHotbar];

	/// <summary>Tab inventory panel open.</summary>
	public bool IsOpen { get; set; }

	public int Credits { get; private set; }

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

	/// <summary>Empty slots fill bag first (keeps the hotbar for things you chose), or hotbar first for tools.</summary>
	protected override IEnumerable<int> FillOrder( bool preferHotbar ) => preferHotbar
		? Enumerable.Range( 0, TotalSlots )
		: Enumerable.Range( HotbarSize, BagSize ).Concat( Enumerable.Range( 0, HotbarSize ) );

	public void AddCredits( int amount ) { Credits += amount; Version++; }
}
