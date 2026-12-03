using System;

namespace SpaceBox;

/// <summary>
/// A weapon mount on a ship: a child object placed at the muzzle. Equipping a ship-module item spawns
/// that item's <see cref="Weapon"/> component here; unequipping removes it. Empty = no gun.
/// </summary>
[Title( "Hardpoint" ), Category( "SpaceBox" ), Icon( "settings_input_component" )]
public class Hardpoint : Component
{
	[Property] public FireGroup Group { get; set; } = FireGroup.Primary;

	/// <summary>What's mounted (a ShipModule item). Set in a prefab to start with a weapon fitted.</summary>
	[Property] public ItemDefinition Equipped { get; set; }

	public Weapon Weapon => GetComponent<Weapon>( true );

	protected override void OnStart() => Apply();

	/// <summary>Make the mounted weapon component match <see cref="Equipped"/>.</summary>
	public void Apply()
	{
		var current = Weapon;
		string want = Equipped?.WeaponType;
		if ( current is not null && current.GetType().Name == want ) return;
		current?.Destroy();

		if ( string.IsNullOrEmpty( want ) ) return;
		var type = TypeLibrary.GetType( want );
		if ( type is null ) { Log.Warning( $"Unknown weapon type {want} on {Equipped}" ); return; }

		var w = Components.Create( type ) as Weapon;
		if ( w is null ) return;
		w.Group = Group;
		w.AmmoItem = Equipped.AmmoItem;
		if ( w is HeavyMissileLauncher ml && ml.MissileModel is null )
			ml.MissileModel = Model.Load( "models/fx/sm_misslebody.vmdl" );
	}
}

/// <summary>
/// A ship's equipment: its hardpoints (weapon slots, grouped by fire group) and its fuel tank.
/// The ship burns fuel every tick while someone is piloting it; empty = no thrust.
/// Changes go through these methods (future host validation / saving), and bump <see cref="Version"/>.
/// </summary>
[Title( "Ship Loadout" ), Category( "SpaceBox" ), Icon( "inventory_2" )]
public class ShipLoadout : Component
{
	[Property] public int FuelCapacity { get; set; } = 50;
	/// <summary>Fuel units burned per second while piloted.</summary>
	[Property] public float FuelBurnPerSecond { get; set; } = 0.05f;
	/// <summary>Fuel loaded when the ship spawns (starter ships: 0 - you start stranded).</summary>
	[Property] public int StartingFuel { get; set; } = 0;
	/// <summary>Ships that never use fuel (NPCs, stations).</summary>
	[Property] public bool InfiniteFuel { get; set; } = false;

	[Sync] public int FuelCount { get; set; }
	public bool HasFuel => InfiniteFuel || FuelCount > 0 || _burnBank > 0f;

	public Ship Ship => GetComponent<Ship>();
	public IEnumerable<Hardpoint> Hardpoints => GetComponentsInChildren<Hardpoint>( true );
	public IEnumerable<Hardpoint> SlotsIn( FireGroup g ) => Hardpoints.Where( h => h.Group == g );

	public int Version { get; private set; }
	float _burnBank;   // fuel already drawn from the tank and being burned

	protected override void OnStart()
	{
		if ( !IsProxy ) FuelCount = Math.Min( StartingFuel, FuelCapacity );
	}

	/// <summary>Called by the ship each tick it's piloted. Returns false when out of fuel.</summary>
	public bool BurnFuel( float dt )
	{
		if ( InfiniteFuel ) return true;
		_burnBank -= FuelBurnPerSecond * dt;
		while ( _burnBank < 0f )
		{
			if ( FuelCount <= 0 ) { _burnBank = 0f; return false; }
			FuelCount--; _burnBank += 1f; Version++;
		}
		return true;
	}

	// ───────────────────────────── Equipment ─────────────────────────────

	/// <summary>Drag from an inventory slot onto a hardpoint. Swaps with what's there (which needs room).</summary>
	public bool EquipFromInventory( Hardpoint hp, PlayerInventory inv, int slot )
	{
		var stack = inv.Slots[slot];
		if ( stack?.Item is null ) return false;
		if ( stack.Item.Kind != ItemKind.ShipModule ) { Toast.Warn( $"{stack.Item.DisplayName} isn't a ship module" ); return false; }

		var old = hp.Equipped;
		// Take one module out of the stack (modules stack to 1, but be safe).
		inv.TakeSlot( slot );
		if ( stack.Count > 1 ) inv.PutInSlot( slot, new ItemStack( stack.Item, stack.Count - 1 ) );

		if ( old is not null && !inv.PutInSlot( slot, new ItemStack( old, 1 ) ) && !inv.TryAdd( old, 1 ) )
		{
			// No room for the old module: undo.
			inv.Remove( stack.Item, stack.Count - 1 );
			inv.PutInSlot( slot, stack );
			Toast.Warn( "Inventory full - make room to swap modules" );
			return false;
		}

		hp.Equipped = stack.Item;
		hp.Apply();
		Changed();
		return true;
	}

	/// <summary>Drag a mounted module back into the inventory (whole item). Declined if there's no room.</summary>
	public bool Unequip( Hardpoint hp, PlayerInventory inv, int preferredSlot = -1 )
	{
		if ( hp.Equipped is null ) return false;
		bool ok = preferredSlot >= 0 && inv.Slots[preferredSlot] is null
			? inv.PutInSlot( preferredSlot, new ItemStack( hp.Equipped, 1 ) )
			: inv.TryAdd( hp.Equipped, 1 );
		if ( !ok ) { Toast.Warn( "Inventory full - make room first" ); return false; }

		hp.Equipped = null;
		hp.Apply();
		Changed();
		return true;
	}

	/// <summary>Move a module between two of this ship's slots (swapping if both are filled).</summary>
	public void SwapSlots( Hardpoint a, Hardpoint b )
	{
		if ( a is null || b is null || a == b ) return;
		(a.Equipped, b.Equipped) = (b.Equipped, a.Equipped);
		a.Apply(); b.Apply();
		Changed();
	}

	public bool LoadFuelFromInventory( PlayerInventory inv, int slot )
	{
		var stack = inv.Slots[slot];
		if ( stack?.Item != Items.Fuel ) { if ( stack is not null ) Toast.Warn( "Only Fuel goes in the fuel tank" ); return false; }
		int n = Math.Min( stack.Count, FuelCapacity - FuelCount );
		if ( n <= 0 ) { Toast.Warn( "Fuel tank is full" ); return false; }
		inv.TakeSlot( slot );
		if ( stack.Count - n > 0 ) inv.PutInSlot( slot, new ItemStack( stack.Item, stack.Count - n ) );
		FuelCount += n;
		Changed();
		return true;
	}

	public bool UnloadFuel( PlayerInventory inv, int preferredSlot = -1 )
	{
		if ( FuelCount <= 0 ) return false;
		int n = Math.Min( FuelCount, inv.SpaceFor( Items.Fuel ) );
		if ( n <= 0 ) { Toast.Warn( "Inventory full - make room first" ); return false; }
		if ( !(preferredSlot >= 0 && inv.Slots[preferredSlot] is null && inv.PutInSlot( preferredSlot, new ItemStack( Items.Fuel, n ) )) )
			inv.Add( Items.Fuel, n );
		FuelCount -= n;
		Changed();
		return true;
	}

	/// <summary>Everything this ship holds as items (for scattering on death).</summary>
	public List<ItemStack> AllItems()
	{
		var list = Hardpoints.Where( h => h.Equipped is not null ).Select( h => new ItemStack( h.Equipped, 1 ) ).ToList();
		if ( FuelCount > 0 && Items.Fuel is not null ) list.Add( new ItemStack( Items.Fuel, FuelCount ) );
		return list;
	}

	void Changed()
	{
		Version++;
		Ship?.RefreshWeapons();
	}
}
