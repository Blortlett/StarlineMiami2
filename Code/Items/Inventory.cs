using System;

namespace SpaceBox;

/// <summary>One inventory slot's contents.</summary>
public sealed class ItemStack
{
	public ItemDefinition Item { get; set; }
	public int Count { get; set; }
	/// <summary>A magazine gun's rounds in its magazine; -1 = never used, which reads as full (<see cref="Magazine"/>).
	/// It belongs to the gun, so it goes wherever the gun goes: a crate, a pickup, another player.</summary>
	public int Loaded { get; set; } = -1;
	public ItemStack( ItemDefinition item, int count, int loaded = -1 ) { Item = item; Count = count; Loaded = loaded; }
	public ItemStack Clone() => new( Item, Count, Loaded );

	/// <summary>Rounds in <paramref name="gun"/>'s magazine for a stored <paramref name="loaded"/> value (-1 = full).</summary>
	public static int Magazine( ItemDefinition gun, int loaded ) =>
		gun is null || !gun.HasMagazine ? 0 : loaded < 0 ? gun.MagazineSize : Math.Min( loaded, gun.MagazineSize );
}

/// <summary>
/// Slot storage for items: a fixed number of slots, each empty or holding one <see cref="ItemStack"/>.
/// The base of <see cref="PlayerInventory"/> (your pockets) and <see cref="ShipCargo"/> (a ship's hold).
///
/// <b>Host-authoritative.</b> The host's copy is the truth: only the host (or offline play) runs the changing methods
/// here, and each change publishes the contents in <see cref="NetContents"/>. Every other machine reads a mirror decoded
/// from it. Clients change things by asking the host (the <c>Request*</c> methods on <see cref="PlayerInventory"/>); a
/// change method called on a client does nothing and logs a warning. The one exception is
/// <see cref="ConsumePredicted"/> (ammo), which also updates the client's mirror at once so guns don't wait a round trip.
/// Changes bump <see cref="Version"/>, which the HUD watches.
/// </summary>
public abstract class ItemContainer : Component
{
	/// <summary>How many slots this container has.</summary>
	public abstract int SlotCount { get; }

	/// <summary>The contents as the host has them (<see cref="Encode"/>), for every other machine's mirror.</summary>
	[Sync( SyncFlags.FromHost )] public string NetContents { get; set; }

	/// <summary>The slots. Sized from <see cref="SlotCount"/> on first use (and resized, keeping contents, if it changes).
	/// On a client: the mirror of the host's copy, refreshed when <see cref="NetContents"/> changes.</summary>
	public ItemStack[] Slots
	{
		get
		{
			int n = Math.Max( 0, SlotCount );
			if ( _slots is null ) _slots = new ItemStack[n];
			else if ( _slots.Length != n ) Array.Resize( ref _slots, n );
			if ( !Net.IsAuthority && (!ReferenceEquals( NetContents, _decodedFrom ) || (_predicted && _sincePredicted > 1.5f)) ) Decode();
			return _slots;
		}
	}
	ItemStack[] _slots;
	string _decodedFrom;
	bool _predicted;
	TimeSince _sincePredicted;

	/// <summary>Bumped on every change; cheap change detection for UI.</summary>
	public int Version { get; protected set; }

	/// <summary>May this machine change the contents (the host, or offline)? Logs a warning when not.</summary>
	protected bool Writable( string what )
	{
		if ( Net.IsAuthority ) return true;
		Log.Warning( $"{GetType().Name}.{what} called on a client: item changes go through the host (PlayerInventory.Request*)" );
		return false;
	}

	/// <summary>A change happened (host side): bump the version and publish the contents.</summary>
	protected void Changed()
	{
		Version++;
		if ( Networking.IsActive ) NetContents = Encode( _slots );
	}

	/// <summary>Slots as text: "path,count" per slot (",loaded" added for a used magazine gun), empty slots blank,
	/// separated by ';'.</summary>
	static string Encode( ItemStack[] slots ) =>
		slots is null ? "" : string.Join( ";", slots.Select( s => s?.Item is null ? "" : s.Loaded >= 0 ? $"{s.Item.ResourcePath},{s.Count},{s.Loaded}" : $"{s.Item.ResourcePath},{s.Count}" ) );

	void Decode()
	{
		_decodedFrom = NetContents;
		_predicted = false;
		Array.Clear( _slots );
		if ( string.IsNullOrEmpty( NetContents ) ) { Version++; return; }
		var parts = NetContents.Split( ';' );
		for ( int i = 0; i < parts.Length && i < _slots.Length; i++ )
		{
			if ( parts[i].Length == 0 ) continue;
			var f = parts[i].Split( ',' );
			if ( f.Length < 2 || !int.TryParse( f[1], out int count ) ) continue;
			int loaded = f.Length > 2 && int.TryParse( f[2], out int l ) ? l : -1;
			var item = ResourceLibrary.Get<ItemDefinition>( f[0] );
			if ( item is not null && count > 0 ) _slots[i] = new ItemStack( item, count, loaded );
		}
		Version++;
	}

	/// <summary>Use up <paramref name="count"/> of <paramref name="item"/> (ammo). On the host it's a real
	/// <see cref="Remove"/>. On a client it's a prediction: the mirror drops now, and the host takes the real round when
	/// the shot's broadcast reaches it (<see cref="CharacterBase.ShotEffects"/>, <see cref="Weapon"/>); the host's next
	/// update replaces the prediction.</summary>
	public bool ConsumePredicted( ItemDefinition item, int count )
	{
		if ( Net.IsAuthority ) return Remove( item, count );
		var slots = Slots;
		if ( !RemoveFrom( slots, item, count ) ) return false;
		_predicted = true;
		_sincePredicted = 0f;
		Version++;
		return true;
	}

	/// <summary>May <paramref name="item"/> sit in <paramref name="slot"/>? Every slot takes anything, except the player's
	/// armor slots (<see cref="PlayerInventory.Accepts"/>).</summary>
	public virtual bool Accepts( int slot, ItemDefinition item ) => true;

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

	/// <summary>Adds what fits; returns how many didn't. <paramref name="loaded"/>: a magazine gun's rounds
	/// (<see cref="ItemStack.Loaded"/>; -1 = a fresh, full one).</summary>
	public int Add( ItemDefinition item, int count, bool preferHotbar = false, int loaded = -1 )
	{
		if ( !Writable( nameof( Add ) ) ) return count;
		int left = AddTo( Slots, item, count, FillOrder( preferHotbar ), loaded );
		Changed();
		return left;
	}

	/// <summary>All or nothing.</summary>
	public bool TryAdd( ItemDefinition item, int count )
	{
		if ( !Writable( nameof( TryAdd ) ) || !CanAdd( item, count ) ) return false;
		Add( item, count );
		return true;
	}

	public bool Remove( ItemDefinition item, int count )
	{
		if ( !Writable( nameof( Remove ) ) || !Has( item, count ) ) return false;
		RemoveFrom( Slots, item, count );
		Changed();
		return true;
	}

	/// <summary>Remove and add as one transaction; nothing changes if it can't all happen.</summary>
	public bool Exchange( IEnumerable<ItemAmount> remove, IEnumerable<ItemAmount> add )
	{
		if ( !Writable( nameof( Exchange ) ) || !CanExchange( remove, add ) ) return false;
		foreach ( var r in remove ?? Enumerable.Empty<ItemAmount>() ) RemoveFrom( Slots, r.Item, r.Count );
		foreach ( var a in add ?? Enumerable.Empty<ItemAmount>() ) AddTo( Slots, a.Item, a.Count, FillOrder( false ) );
		Changed();
		return true;
	}

	/// <summary>Drag and drop: merge into a matching stack, otherwise swap.</summary>
	public void Move( int from, int to )
	{
		if ( !Writable( nameof( Move ) ) ) return;
		var slots = Slots;
		if ( from == to || from < 0 || to < 0 || from >= slots.Length || to >= slots.Length ) return;
		var a = slots[from]; var b = slots[to];
		if ( a is null ) return;
		if ( !Accepts( to, a.Item ) || (b is not null && b.Item != a.Item && !Accepts( from, b.Item )) ) return;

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
		Changed();
	}

	/// <summary>Host: set the magazine of the gun <paramref name="gun"/> in <paramref name="slot"/> to
	/// <paramref name="rounds"/> (clamped to its magazine). False if that slot doesn't hold that gun.</summary>
	public bool SetMagazine( int slot, ItemDefinition gun, int rounds )
	{
		if ( !Writable( nameof( SetMagazine ) ) || gun is null || !gun.HasMagazine || slot < 0 || slot >= Slots.Length ) return false;
		var s = Slots[slot];
		if ( s?.Item != gun ) return false;
		rounds = Math.Clamp( rounds, 0, gun.MagazineSize );
		if ( s.Loaded == rounds ) return true;
		s.Loaded = rounds;
		Changed();
		return true;
	}

	/// <summary>Take a whole slot out (e.g. to equip it on the ship).</summary>
	public ItemStack TakeSlot( int slot )
	{
		if ( !Writable( nameof( TakeSlot ) ) || slot < 0 || slot >= Slots.Length ) return null;
		var s = Slots[slot];
		Slots[slot] = null;
		Changed();
		return s;
	}

	/// <summary>Put a stack into a specific empty slot (or merge). Returns false if it doesn't fit there.</summary>
	public bool PutInSlot( int slot, ItemStack stack )
	{
		if ( !Writable( nameof( PutInSlot ) ) || slot < 0 || slot >= Slots.Length || stack?.Item is null || !Accepts( slot, stack.Item ) ) return false;
		var cur = Slots[slot];
		if ( cur is null ) { Slots[slot] = stack; Changed(); return true; }
		if ( cur.Item == stack.Item && cur.Count + stack.Count <= cur.Item.MaxStack ) { cur.Count += stack.Count; Changed(); return true; }
		return false;
	}

	/// <summary>
	/// Move one slot's stack into <paramref name="other"/> (drag between two containers). What doesn't
	/// fit stays here. Returns how many moved.
	/// </summary>
	public int TransferSlot( int slot, ItemContainer other )
	{
		if ( !Writable( nameof( TransferSlot ) ) || slot < 0 || slot >= Slots.Length ) return 0;
		var s = Slots[slot];
		if ( s is null || other is null || other == this ) return 0;
		int left = other.Add( s.Item, s.Count, loaded: s.Loaded );
		int moved = s.Count - left;
		s.Count = left;
		if ( s.Count <= 0 ) Slots[slot] = null;
		Changed();
		return moved;
	}

	/// <summary>Take All: move everything that fits into <paramref name="other"/>. Returns how many items moved.</summary>
	public int TakeAllInto( ItemContainer other )
	{
		int moved = 0;
		for ( int i = 0; i < Slots.Length; i++ ) moved += TransferSlot( i, other );
		return moved;
	}

	/// <summary>Drag between two containers (host side): into the slot dropped on if it's empty or the same item, else
	/// wherever it fits in <paramref name="b"/>.</summary>
	public static void MoveBetween( ItemContainer a, int from, ItemContainer b, int to )
	{
		if ( a is null || b is null || from < 0 || from >= a.Slots.Length || to < 0 || to >= b.Slots.Length ) return;
		var st = a.Slots[from];
		if ( st is null ) return;
		var there = b.Slots[to];
		if ( b.Accepts( to, st.Item ) && (there is null || (there.Item == st.Item && there.Count < st.Item.MaxStack)) )
		{
			int room = there is null ? st.Item.MaxStack : st.Item.MaxStack - there.Count;
			int n = Math.Min( room, st.Count );
			var moving = a.TakeSlot( from );
			if ( moving is null ) return;
			if ( n < moving.Count ) a.PutInSlot( from, new ItemStack( moving.Item, moving.Count - n, moving.Loaded ) );
			if ( !b.PutInSlot( to, new ItemStack( moving.Item, n, moving.Loaded ) ) ) a.PutInSlot( from, new ItemStack( moving.Item, n, moving.Loaded ) );
			return;
		}
		a.TransferSlot( from, b );
	}

	/// <summary>Empties everything (death). Returns what was held, for scattering.</summary>
	public List<ItemStack> Clear()
	{
		if ( !Writable( nameof( Clear ) ) ) return new List<ItemStack>();
		var all = Slots.Where( s => s is not null ).ToList();
		Array.Clear( Slots );
		Changed();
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

	static int AddTo( ItemStack[] slots, ItemDefinition item, int count, IEnumerable<int> order, int loaded = -1 )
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
			slots[i] = new ItemStack( item, n, loaded ); count -= n;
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
/// <see cref="ItemContainer"/>; this adds the hotbar, the starter kit and credits. Contents and credits are the host's
/// (see <see cref="ItemContainer"/>); the requests a player sends to change them are in PlayerInventory.Requests.cs.
/// </summary>
[Title( "Player Inventory" ), Category( "SpaceBox" ), Icon( "backpack" )]
public partial class PlayerInventory : ItemContainer
{
	public const int HotbarSize = 6;
	public const int BagSize = 24;
	public const int TotalSlots = HotbarSize + BagSize;
	/// <summary>The worn armor: three fixed slots after the bag, head, torso, legs (<see cref="ArmorSlotIndex"/>). Kept in
	/// the same container so they sync, and drop on death, with everything else.</summary>
	public const int ArmorSlots = 3;
	public const int ArmorStart = TotalSlots;

	public override int SlotCount => TotalSlots + ArmorSlots;

	/// <summary>The slot index that holds armor for <paramref name="slot"/>.</summary>
	public static int ArmorSlotIndex( ArmorSlot slot ) => ArmorStart + (int)slot - 1;

	public static bool IsArmorIndex( int index ) => index >= ArmorStart && index < ArmorStart + ArmorSlots;

	/// <summary>Armor slots take only armor made for that slot; every other slot takes anything.</summary>
	public override bool Accepts( int slot, ItemDefinition item ) =>
		!IsArmorIndex( slot ) || (item is not null && item.IsArmor && ArmorSlotIndex( item.ArmorSlot ) == slot);

	/// <summary>What's worn in <paramref name="slot"/>, if anything.</summary>
	public ItemDefinition Worn( ArmorSlot slot ) => slot == ArmorSlot.None ? null : Slots[ArmorSlotIndex( slot )]?.Item;

	/// <summary>Everything worn, head first.</summary>
	public IEnumerable<ItemDefinition> WornArmor => Enumerable.Range( ArmorStart, ArmorSlots ).Select( i => Slots[i]?.Item ).Where( i => i is not null );

	/// <summary>Total protection of the worn armor: the % cut from damage taken (capped in <see cref="CharacterBase.ApplyDamage"/>).</summary>
	public float ArmorProtection => WornArmor.Sum( a => a.Protection );

	/// <summary>The inventory of this machine's player.</summary>
	public static PlayerInventory Local { get; private set; }

	/// <summary>Given on first spawn and after every death (e.g. the Hand Miner).</summary>
	[Property] public List<ItemAmount> StarterKit { get; set; } = new();

	/// <summary>Selected hotbar slot (0-5), or -1 for unarmed (the default). Local to the owner (what you hold is
	/// published by your character).</summary>
	public int ActiveHotbar { get; set; } = -1;
	public ItemStack ActiveItem => ActiveHotbar >= 0 && ActiveHotbar < HotbarSize ? Slots[ActiveHotbar] : null;

	/// <summary>Tab inventory panel open.</summary>
	public bool IsOpen { get; set; }

	/// <summary>Credits, kept by the host.</summary>
	[Sync( SyncFlags.FromHost )] public int Credits { get; private set; }

	int _seenCredits;

	protected override void OnStart()
	{
		if ( !IsProxy ) { Local = this; MailClient.Reset(); }
		if ( Net.IsAuthority ) GiveStarterKit();   // the host fills everyone's pockets, its own and each joining player's
	}

	/// <summary>Ours after all: the host handed our player object back after a reconnect (see <see cref="PlayerPilot"/>).</summary>
	internal void BecomeLocal() => Local = this;

	protected override void OnUpdate()
	{
		// The HUD watches Version: a credits change from the host counts as a change.
		if ( _seenCredits != Credits ) { _seenCredits = Credits; Version++; }
	}

	protected override void OnDestroy()
	{
		if ( Local == this ) Local = null;
	}

	/// <summary>Top up to the starter kit (host side): a death empties you first, so it's the whole kit then. Topping up
	/// rather than adding means asking twice can't duplicate anything.</summary>
	public void GiveStarterKit()
	{
		if ( !Writable( nameof( GiveStarterKit ) ) ) return;
		foreach ( var a in StarterKit )
			if ( a.Item is not null && a.Count - Count( a.Item ) is int n and > 0 ) Add( a.Item, n, preferHotbar: true );
	}

	/// <summary>Empty slots fill bag first (keeps the hotbar for things you chose), or hotbar first for tools.</summary>
	protected override IEnumerable<int> FillOrder( bool preferHotbar ) => preferHotbar
		? Enumerable.Range( 0, TotalSlots )
		: Enumerable.Range( HotbarSize, BagSize ).Concat( Enumerable.Range( 0, HotbarSize ) );

	/// <summary>Host side.</summary>
	public void AddCredits( int amount )
	{
		if ( !Writable( nameof( AddCredits ) ) ) return;
		Credits += amount;
		Version++;
	}

	/// <summary>A message for this inventory's player, shown on their screen (the host decides; their machine shows it).</summary>
	[Rpc.Owner]
	public void Notify( string text, bool warn = false )
	{
		if ( warn ) Toast.Warn( text ); else Toast.Show( text );
	}
}
