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

	/// <summary>What's mounted, as the host has it (an item resource path; "" = empty; null = not heard from the host yet).
	/// Only the host changes what's fitted (<see cref="PlayerInventory.RequestEquip"/>); every machine mounts it.</summary>
	[Sync( SyncFlags.FromHost )] public string NetEquipped { get; set; }

	protected override void OnStart()
	{
		if ( Net.IsAuthority ) Publish();
		Apply();
	}

	/// <summary>Mining beam state, published by the ship's owner (the weapon component itself is made separately on every
	/// machine, so it can't carry synced state or RPCs; the hardpoint is the same component everywhere).</summary>
	[Sync] public bool BeamOn { get; set; }
	[Sync] public Vector3 BeamEnd { get; set; }

	/// <summary>A shot from this hardpoint's weapon, on every machine: each spawns its own copy of the bolt or missile;
	/// only the owner's copy deals damage. The host charges the round to the pilot's inventory here (the owner only
	/// predicted it, see <see cref="ItemContainer.ConsumePredicted"/>).</summary>
	[Rpc.Broadcast]
	public void BroadcastShot( Vector3 position, Vector3 velocity, float damage, Ship target, Vector3 aimPoint )
	{
		var weapon = Weapon;
		if ( weapon is null ) return;
		if ( Net.IsAuthority && IsProxy && weapon.AmmoItem is ItemDefinition ammo && weapon.Ship?.Pilot is not AIPilot )
			weapon.Ship?.OwnerInventory?.Remove( ammo, 1 );
		weapon.SpawnShot( position, velocity, damage, target, aimPoint, authoritative: !IsProxy );
	}

	/// <summary>Host side: publish <see cref="Equipped"/> to everyone.</summary>
	public void Publish()
	{
		if ( Networking.IsActive ) NetEquipped = Equipped?.ResourcePath ?? "";
	}

	protected override void OnUpdate()
	{
		if ( Net.IsAuthority || NetEquipped is null || NetEquipped == (Equipped?.ResourcePath ?? "") ) return;
		Equipped = NetEquipped.Length == 0 ? null : ResourceLibrary.Get<ItemDefinition>( NetEquipped );
		Apply();
		GetComponentInParent<ShipLoadout>()?.OnHardpointsChanged();
	}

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
/// The host decides what's fitted and how much fuel went in (moving modules and fuel to and from your inventory are
/// requests: <see cref="PlayerInventory.RequestEquip"/> and friends). Burning happens on the ship's owner, which flies
/// it, so the tank is two numbers: <see cref="FuelLoaded"/> (host) minus <see cref="FuelBurned"/> (owner).
/// Changes bump <see cref="Version"/>.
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

	/// <summary>Fuel ever put in minus fuel taken out, kept by the host (-1 = not set yet: use <see cref="StartingFuel"/>).</summary>
	[Sync( SyncFlags.FromHost )] public int FuelLoaded { get; set; } = -1;

	/// <summary>Fuel burned so far, counted by the ship's owner (it flies the ship).</summary>
	[Sync] public int FuelBurned { get; set; }

	/// <summary>Fuel in the tank. Setting it (host side, tests) sets <see cref="FuelLoaded"/>.</summary>
	public int FuelCount
	{
		get => Math.Max( 0, (FuelLoaded < 0 ? Math.Min( StartingFuel, FuelCapacity ) : FuelLoaded) - FuelBurned );
		set => FuelLoaded = value + FuelBurned;
	}
	public bool HasFuel => InfiniteFuel || FuelCount > 0 || _burnBank > 0f;

	public Ship Ship => GetComponent<Ship>();
	public IEnumerable<Hardpoint> Hardpoints => GetComponentsInChildren<Hardpoint>( true );
	public IEnumerable<Hardpoint> SlotsIn( FireGroup g ) => Hardpoints.Where( h => h.Group == g );

	public int Version { get; private set; }
	float _burnBank;   // fuel already drawn from the tank and being burned

	protected override void OnStart()
	{
		if ( Net.IsAuthority && FuelLoaded < 0 ) FuelLoaded = Math.Min( StartingFuel, FuelCapacity );
	}

	// ───────────────────────────── Host: fuel check ─────────────────────────────
	// FuelBurned is counted by the owner, so a modified client could simply never count it. The host keeps its own count
	// from what it sees: fuel burns while the ship isn't on cruise control, or whenever its velocity or heading changes
	// (that's thrust, whatever the client says). If the owner's count falls behind, the host charges the difference by
	// lowering FuelLoaded. And an empty ship that still speeds up has that speed taken back.

	const float FuelWindow = 0.5f;
	bool _fuelWatching;
	RealTimeSince _fuelWindow;
	Vector3 _lastPos, _lastVel;
	float _lastYaw;
	bool _haveVel;
	float _hostBurned;
	int _charged;

	protected override void OnFixedUpdate()
	{
		var ship = Ship;
		if ( !Networking.IsActive || !Networking.IsHost || !IsProxy || InfiniteFuel || !MotionCheck.Enabled || !ship.IsValid() || ship.IsDead || ship.HostJumpActive )
		{
			_fuelWatching = false;
			return;
		}
		var pos = ship.WorldPosition;
		float yaw = ship.WorldRotation.Yaw();
		if ( !_fuelWatching )
		{
			_fuelWatching = true; _haveVel = false; _fuelWindow = 0f;
			_lastPos = pos; _lastYaw = yaw; _hostBurned = FuelBurned + _charged;
			return;
		}
		if ( _fuelWindow < FuelWindow ) return;
		float dt = _fuelWindow;
		_fuelWindow = 0f;

		var vel = (pos - _lastPos).WithZ( 0 ) / dt;
		bool thrusting = _haveVel && ((vel - _lastVel).Length > 80f * dt / FuelWindow || MathF.Abs( Angles.NormalizeAngle( yaw - _lastYaw ) ) > 3f);
		bool flying = !ship.CruiseControl || thrusting;
		if ( flying ) _hostBurned += FuelBurnPerSecond * dt;

		// The owner must have burned at least what we saw (a unit of slack: it draws a whole unit at a time).
		int owed = (int)_hostBurned - 1 - FuelBurned - _charged;
		if ( owed > 0 )
		{
			_charged += owed;
			FuelLoaded = Math.Max( 0, (FuelLoaded < 0 ? Math.Min( StartingFuel, FuelCapacity ) : FuelLoaded) - owed );
			MotionCheck.Warn( GameObject, "ship's tank", $"charged {owed} fuel it burned without counting" );
		}

		// Empty, and still speeding up: thrust it doesn't have.
		if ( FuelCount <= 0 && _haveVel && vel.Length > _lastVel.Length + 150f )
		{
			ship.SetVelocityFromHost( _lastVel );
			vel = _lastVel;
			MotionCheck.Warn( GameObject, "ship", "sped up on an empty tank" );
		}

		_lastPos = pos; _lastVel = vel; _lastYaw = yaw; _haveVel = true;
	}

	/// <summary>A hardpoint's fitting changed (on a client, from the host): refresh weapons and the HUD.</summary>
	internal void OnHardpointsChanged()
	{
		Version++;
		Ship?.RefreshWeapons();
	}

	/// <summary>Called by the ship each tick it's piloted. Returns false when out of fuel.</summary>
	public bool BurnFuel( float dt )
	{
		if ( InfiniteFuel ) return true;
		_burnBank -= FuelBurnPerSecond * dt;
		while ( _burnBank < 0f )
		{
			if ( FuelCount <= 0 ) { _burnBank = 0f; return false; }
			FuelBurned++; _burnBank += 1f; Version++;
		}
		return true;
	}

	// ───────────────────────────── Equipment ─────────────────────────────

	/// <summary>Drag from an inventory slot onto a hardpoint. Swaps with what's there (which needs room).</summary>
	public bool EquipFromInventory( Hardpoint hp, PlayerInventory inv, int slot )
	{
		if ( !Net.IsAuthority ) return false;
		var stack = inv.Slots[slot];
		if ( stack?.Item is null ) return false;
		if ( stack.Item.Kind != ItemKind.ShipModule ) { inv.Notify( $"{stack.Item.DisplayName} isn't a ship module", true ); return false; }

		var old = hp.Equipped;
		// Take one module out of the stack (modules stack to 1, but be safe).
		inv.TakeSlot( slot );
		if ( stack.Count > 1 ) inv.PutInSlot( slot, new ItemStack( stack.Item, stack.Count - 1 ) );

		if ( old is not null && !inv.PutInSlot( slot, new ItemStack( old, 1 ) ) && !inv.TryAdd( old, 1 ) )
		{
			// No room for the old module: undo.
			inv.Remove( stack.Item, stack.Count - 1 );
			inv.PutInSlot( slot, stack );
			inv.Notify( "Inventory full - make room to swap modules", true );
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
		if ( !Net.IsAuthority ) return false;
		if ( hp.Equipped is null ) return false;
		bool ok = preferredSlot >= 0 && inv.Slots[preferredSlot] is null
			? inv.PutInSlot( preferredSlot, new ItemStack( hp.Equipped, 1 ) )
			: inv.TryAdd( hp.Equipped, 1 );
		if ( !ok ) { inv.Notify( "Inventory full - make room first", true ); return false; }

		hp.Equipped = null;
		hp.Apply();
		Changed();
		return true;
	}

	/// <summary>Move a module between two of this ship's slots (swapping if both are filled).</summary>
	public void SwapSlots( Hardpoint a, Hardpoint b )
	{
		if ( !Net.IsAuthority ) return;
		if ( a is null || b is null || a == b ) return;
		(a.Equipped, b.Equipped) = (b.Equipped, a.Equipped);
		a.Apply(); b.Apply();
		Changed();
	}

	public bool LoadFuelFromInventory( PlayerInventory inv, int slot )
	{
		if ( !Net.IsAuthority ) return false;
		var stack = inv.Slots[slot];
		if ( stack?.Item != Items.Fuel ) { if ( stack is not null ) inv.Notify( "Only Fuel goes in the fuel tank", true ); return false; }
		int n = Math.Min( stack.Count, FuelCapacity - FuelCount );
		if ( n <= 0 ) { inv.Notify( "Fuel tank is full", true ); return false; }
		inv.TakeSlot( slot );
		if ( stack.Count - n > 0 ) inv.PutInSlot( slot, new ItemStack( stack.Item, stack.Count - n ) );
		FuelCount += n;
		Changed();
		return true;
	}

	public bool UnloadFuel( PlayerInventory inv, int preferredSlot = -1 )
	{
		if ( !Net.IsAuthority ) return false;
		if ( FuelCount <= 0 ) return false;
		int n = Math.Min( FuelCount, inv.SpaceFor( Items.Fuel ) );
		if ( n <= 0 ) { inv.Notify( "Inventory full - make room first", true ); return false; }
		if ( !(preferredSlot >= 0 && inv.Slots[preferredSlot] is null && inv.PutInSlot( preferredSlot, new ItemStack( Items.Fuel, n ) )) )
			inv.Add( Items.Fuel, n );
		FuelCount -= n;
		Changed();
		return true;
	}

	/// <summary>Host side: take every fitted module and all the fuel out (the ship's lost; they scatter).</summary>
	public List<ItemStack> TakeAllItems()
	{
		var items = AllItems();
		foreach ( var hp in Hardpoints.Where( h => h.Equipped is not null ) ) { hp.Equipped = null; hp.Apply(); }
		FuelCount = 0;
		Changed();
		return items;
	}

	/// <summary>Everything this ship holds as items (for scattering on death).</summary>
	public List<ItemStack> AllItems()
	{
		var list = Hardpoints.Where( h => h.Equipped is not null ).Select( h => new ItemStack( h.Equipped, 1 ) ).ToList();
		if ( FuelCount > 0 && Items.Fuel is not null ) list.Add( new ItemStack( Items.Fuel, FuelCount ) );
		return list;
	}

	/// <summary>Host side: something changed. Publish the fittings and refresh.</summary>
	void Changed()
	{
		foreach ( var hp in Hardpoints ) hp.Publish();
		Version++;
		Ship?.RefreshWeapons();
	}
}
