using System;

namespace SpaceBox;

/// <summary>
/// Everything a player can do to items and credits, as requests to the host. The client calls these from the HUD, build
/// mode and so on; they run on the host (<c>[Rpc.Host]</c>; offline they just run), which checks the caller owns this
/// inventory and is really where they say they are (aboard that ship, next to that trader or bench, flying or standing in
/// their own ship), then does the change. Results reach the player through the synced contents, and messages through
/// <see cref="Notify"/>.
///
/// What a request can't fake: what's in your pockets, the price of things, a recipe's inputs, a ship's fitted modules
/// and fuel, who owns a ship, how much an asteroid gives (see <see cref="AsteroidField.RequestMine"/>).
/// </summary>
public partial class PlayerInventory
{
	/// <summary>This inventory's player's character (a proxy on the host for a remote player).</summary>
	PlayerCharacter Body => Net.CharacterOf( Scene, Network.OwnerId );

	PlayerPilot Pilot => GetComponent<PlayerPilot>();

	/// <summary>Is <paramref name="ch"/> standing next to <paramref name="it"/>, aboard the same ship? Looser than the
	/// HUD's focus range, for lag.</summary>
	static bool Near( PlayerCharacter ch, Interactable it, float slack = 1.75f )
	{
		if ( !ch.IsValid() || !it.IsValid() || ch.IsEva || !ch.Interior.IsValid() || it.Ship != ch.Ship ) return false;
		var p = ch.Interior.ToShipLocal( it.GameObject ).Position;
		return new Vector2( p.x - ch.LocalPosition.x, p.y - ch.LocalPosition.y ).Length <= it.Range * slack + 40f;
	}

	/// <summary>The caller's own ship's loadout, if they're aboard it or flying it.</summary>
	ShipLoadout OwnLoadout( GameObject shipObject )
	{
		var ship = shipObject?.GetComponent<Ship>();
		if ( !ship.IsValid() || ship.IsDead ) return null;
		var me = Network.OwnerId;
		bool mine = ship.IsClaimedBy( me ) || (!Networking.IsActive && Pilot?.HomeShip == ship);
		var ch = Body;   // at the helm the character is still aboard (hidden), so this covers flying it too
		bool there = ch.IsValid() && !ch.IsEva && ch.Ship == ship;
		return mine && there ? ship.GetComponent<ShipLoadout>() : null;
	}

	/// <summary>The hold of a ship whose cargo window the caller may use (next to its hold, and allowed to open it), or the
	/// caller's own house crate.</summary>
	ShipCargo OpenableCargo( GameObject shipObject )
	{
		// Your own house crate (the container on your player object): only while you stand at your house's crate.
		if ( shipObject.IsValid() && shipObject.GetComponent<ShipCargo>() is ShipCargo own && own == Pilot?.HomeCrate )
		{
			var me = Body;
			return Interactable.All.OfType<HouseCrate>().Any( c => c.CargoFor( me ) == own && c.CanOpen( me ) && Near( me, c ) ) ? own : null;
		}
		// A lootbox's contents: while you stand at that box.
		if ( shipObject.IsValid() && shipObject.GetComponent<LootContents>() is LootContents loot )
		{
			var box = loot.Box;
			var me = Body;
			return box.IsValid() && box.CargoFor( me ) == loot.Cargo && box.CanOpen( me ) && Near( me, box ) ? loot.Cargo : null;
		}
		var ship = shipObject?.GetComponent<Ship>();
		var hold = ship.IsValid() ? ship.GetComponentInChildren<CargoHold>() : null;
		var ch = Body;
		if ( !hold.IsValid() || !hold.CanOpen( ch ) || !Near( ch, hold ) ) return null;
		return hold.Cargo;
	}

	// ───────────────────────────── Moving items ─────────────────────────────

	[Rpc.Host]
	public void RequestMove( int from, int to )
	{
		if ( Net.CallerOwns( this ) ) Move( from, to );
	}

	/// <summary>Rearrange a ship's hold.</summary>
	[Rpc.Host]
	public void RequestCargoMove( GameObject shipObject, int from, int to )
	{
		if ( Net.CallerOwns( this ) && OpenableCargo( shipObject ) is ShipCargo cargo ) cargo.Move( from, to );
	}

	/// <summary>Drag between your inventory and a ship's hold (either way).</summary>
	[Rpc.Host]
	public void RequestCargoTransfer( GameObject shipObject, bool intoCargo, int from, int to )
	{
		if ( !Net.CallerOwns( this ) || OpenableCargo( shipObject ) is not ShipCargo cargo ) return;
		if ( intoCargo ) MoveBetween( this, from, cargo, to );
		else if ( cargo.Slots.ElementAtOrDefault( from )?.Item?.IsCash == true ) BankCash( cargo, from );
		else MoveBetween( cargo, from, this, to );
	}

	/// <summary>Open a lootbox you're standing at: the first time, the host fills it from its loot table.</summary>
	[Rpc.Host]
	public void RequestOpenLootbox( GameObject boxObject )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var box = boxObject?.GetComponent<Lootbox>();
		if ( !box.IsValid() || !box.CanOpen( Body ) || !Near( Body, box ) ) return;
		box.HostOpen();
		// Going through someone's loot crate counts as robbing the place (owner storage crates excluded).
		if ( box is not HouseCrate { IsStorage: true } ) MailServer.Fire( GetComponent<PlayerPilot>(), "loot_house" );
	}

	/// <summary>Host: cash taken out of a container goes straight into your credits, never a slot (like a cash pickup).
	/// <paramref name="slot"/> -1 = every cash stack in it.</summary>
	void BankCash( ItemContainer from, int slot = -1 )
	{
		int total = 0;
		for ( int i = 0; i < from.Slots.Length; i++ )
			if ( (slot < 0 || i == slot) && from.Slots[i]?.Item?.IsCash == true ) total += from.TakeSlot( i )?.Count ?? 0;
		if ( total <= 0 ) return;
		AddCredits( total );
		Notify( $"+${total}" );
	}

	/// <summary>Take All from a ship's hold.</summary>
	[Rpc.Host]
	public void RequestTakeAll( GameObject shipObject )
	{
		if ( !Net.CallerOwns( this ) || OpenableCargo( shipObject ) is not ShipCargo cargo ) return;
		BankCash( cargo );
		int moved = cargo.TakeAllInto( this );
		if ( moved > 0 ) Notify( $"Took {moved} items" );
		if ( !cargo.IsEmpty ) Notify( "Your inventory is full", true );
	}

	// ───────────────────────────── Trading and crafting ─────────────────────────────

	[Rpc.Host]
	public void RequestSell( GameObject traderObject, string itemPath, int count )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var trader = traderObject?.GetComponent<Trader>();
		if ( !Near( Body, trader ) ) return;
		trader.Sell( this, ResourceLibrary.Get<ItemDefinition>( itemPath ), count );
	}

	/// <summary>Buy one item from a black market dealer you're standing at.</summary>
	[Rpc.Host]
	public void RequestBuyItem( GameObject dealerObject, string itemPath )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var dealer = dealerObject?.GetComponent<BlackMarketDealer>();
		if ( !Near( Body, dealer ) ) return;
		dealer.Sell( this, ResourceLibrary.Get<ItemDefinition>( itemPath ) );
	}

	/// <summary>Buy a whole stack (a drug's ounce) from a black market dealer you're standing at.</summary>
	[Rpc.Host]
	public void RequestBuyItemStack( GameObject dealerObject, string itemPath )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var dealer = dealerObject?.GetComponent<BlackMarketDealer>();
		if ( !Near( Body, dealer ) ) return;
		dealer.Sell( this, ResourceLibrary.Get<ItemDefinition>( itemPath ), stack: true );
	}

	/// <summary>Use a security bypass on outside doorway <paramref name="door"/> of the house <paramref name="houseObject"/>
	/// you're standing at (<see cref="DoorBypass"/>): unlocks it for everyone and uses one bypass up.</summary>
	[Rpc.Host]
	public void RequestBypassDoor( GameObject houseObject, int door )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var house = houseObject?.GetComponent<StationHouse>();
		var locks = HouseLocks.Of( Scene );
		var body = Body;
		if ( !house.IsValid() || locks is null || !body.IsValid() || body.IsEva || body.Ship != house.Ship || !house.IsOutsideDoor( door ) ) return;
		if ( !locks.IsDoorLocked( house, door ) || locks.AllowsThrough( house, door, body ) ) return;
		if ( (house.DoorPoint( door ) - new Vector2( body.LocalPosition.x, body.LocalPosition.y )).Length > 220f ) { Notify( "Walk up to the door", true ); return; }
		if ( !Remove( Items.SecurityBypass, 1 ) ) { Notify( "You need a security bypass", true ); return; }
		locks.SetDoorLock( house, door, false );
		Notify( "Door unlocked" );
	}

	/// <summary>Use up one consumable (<see cref="ItemDefinition.IsConsumable"/>: bandage, burger) for its heal. The
	/// hold-to-use wait is the player's machine's (<see cref="PlayerCharacter"/>); the host checks you're alive, carry
	/// one and aren't already at full health.</summary>
	[Rpc.Host]
	public void RequestConsume( string itemPath )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var item = ResourceLibrary.Get<ItemDefinition>( itemPath );
		var body = Body;
		if ( item is not { IsConsumable: true } || !body.IsValid() || body.Health <= 0f ) return;
		if ( body.Health + body.PendingHeal >= body.MaxHealth - 0.5f ) { Notify( "Already at full health", true ); return; }
		if ( !Remove( item, 1 ) ) { Notify( $"No {item.DisplayName} left", true ); return; }
		body.Heal( item.HealAmount, item.HealDuration );
	}

	/// <summary>Craft at a bench (Smeltery / Crafting Station) you're standing at.</summary>
	[Rpc.Host]
	public void RequestCraft( GameObject benchObject, string recipePath )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var bench = benchObject?.GetComponent<CraftingBench>();
		var recipe = ResourceLibrary.Get<RecipeDefinition>( recipePath );
		if ( recipe is null || !bench.IsValid() || recipe.Station != bench.Station || !Near( Body, bench ) ) return;
		recipe.TryCraft( this );
	}

	// ───────────────────────────── Ship loadout ─────────────────────────────

	Hardpoint HardpointAt( ShipLoadout loadout, int index ) => loadout?.Hardpoints.ElementAtOrDefault( index );

	[Rpc.Host]
	public void RequestEquip( GameObject shipObject, int hardpoint, int slot )
	{
		if ( Net.CallerOwns( this ) && OwnLoadout( shipObject ) is ShipLoadout l && HardpointAt( l, hardpoint ) is Hardpoint hp )
			l.EquipFromInventory( hp, this, slot );
	}

	[Rpc.Host]
	public void RequestUnequip( GameObject shipObject, int hardpoint, int preferredSlot )
	{
		if ( Net.CallerOwns( this ) && OwnLoadout( shipObject ) is ShipLoadout l && HardpointAt( l, hardpoint ) is Hardpoint hp )
			l.Unequip( hp, this, preferredSlot );
	}

	[Rpc.Host]
	public void RequestSwapHardpoints( GameObject shipObject, int a, int b )
	{
		if ( Net.CallerOwns( this ) && OwnLoadout( shipObject ) is ShipLoadout l )
			l.SwapSlots( HardpointAt( l, a ), HardpointAt( l, b ) );
	}

	[Rpc.Host]
	public void RequestLoadFuel( GameObject shipObject, int slot )
	{
		if ( Net.CallerOwns( this ) && OwnLoadout( shipObject ) is ShipLoadout l ) l.LoadFuelFromInventory( this, slot );
	}

	[Rpc.Host]
	public void RequestUnloadFuel( GameObject shipObject, int preferredSlot )
	{
		if ( Net.CallerOwns( this ) && OwnLoadout( shipObject ) is ShipLoadout l ) l.UnloadFuel( this, preferredSlot );
	}

	// ───────────────────────────── Building ─────────────────────────────

	/// <summary>Place a build-mode piece at a ship-local point in the ship you're standing in. The client checked the spot
	/// (walls, floor, walkways); the host checks you're there and pays for it from your inventory.</summary>
	[Rpc.Host]
	public void RequestBuild( GameObject shipObject, string recipePath, Vector2 position, float yaw )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var ship = shipObject?.GetComponent<Ship>();
		var recipe = ResourceLibrary.Get<RecipeDefinition>( recipePath );
		var ch = Body;
		if ( recipe is null || recipe.Station != CraftStation.Build || !ship.IsValid() || !ch.IsValid() || ch.IsEva || ch.Ship != ship ) return;
		if ( (new Vector2( ch.LocalPosition.x, ch.LocalPosition.y ) - position).Length > BuildMode.MaxReach ) return;
		if ( !Exchange( recipe.Inputs, null ) ) { Notify( "Not enough materials", true ); return; }
		BuildMode.SpawnPiece( ch.Interior, recipe, position, yaw );
		Notify( $"Built {recipe.DisplayName}" );
	}

	/// <summary>Remove a placed piece in the ship you're standing in, refunding its materials.</summary>
	[Rpc.Host]
	public void RequestRemovePiece( GameObject pieceObject )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var piece = pieceObject?.GetComponent<PlacedPiece>();
		var ch = Body;
		if ( !piece.IsValid() || !ch.IsValid() || ch.IsEva || piece.GetComponentInParent<Ship>() != ch.Ship ) return;
		var refund = piece.Recipe?.Inputs ?? new List<ItemAmount>();
		if ( !Exchange( null, refund ) ) { Notify( "Inventory full - empty some space to remove this", true ); return; }
		piece.GameObject.Destroy();
		Notify( $"Removed {piece.Recipe?.DisplayName} (materials refunded)" );
	}

	// ───────────────────────────── Death (decided by the host) ─────────────────────────────
	// The host kills you (it owns health: CharacterBase.ApplyDamage, Ship.TakeDamage), so the host also empties your
	// pockets right then. Your own machine only plays it out (PlayerPilot.Die / KnockOut); skipping that saves nothing.

	/// <summary>This player's claimed ship, if it's still alive (host view; offline, the local player's).</summary>
	Ship HomeShip => Scene.GetAllComponents<Ship>().FirstOrDefault( s => s.IsClaimedBy( Network.OwnerId ) && !s.IsDead );

	/// <summary>The NPC ship <paramref name="ch"/> would be knocked out aboard if killed now (null = a normal death).
	/// The host and the player's machine use this same rule.</summary>
	public static Ship KnockOutShip( PlayerCharacter ch, Ship home )
	{
		var ship = ch.IsValid() && !ch.IsEva ? ch.Ship : null;
		bool npcShip = ship.IsValid() && ship != home && !ship.IsStatic && !ship.IsClaimed && ship.GetComponent<ShipCargo>().IsValid();
		return npcShip && home.IsValid() && !home.IsDead ? ship : null;
	}

	/// <summary>Host: this player's character was killed. Aboard an NPC ship that's a knock-out (everything you carry goes
	/// into its hold, and you wake up healed); anywhere else you die and your pockets scatter (<see cref="DeathDrop"/>).</summary>
	internal void HostCharacterKilled( PlayerCharacter ch )
	{
		if ( KnockOutShip( ch, HomeShip ) is Ship npc )
		{
			KnockOutInto( npc );
			ch.Health = ch.MaxHealth;
			ch.ExpectAboard( HomeShip );   // their machine moves them home next: not a cheat
			return;
		}
		DeathDrop( ch.WorldPosition, null );
	}

	/// <summary>Host: this player's claimed ship was destroyed, and they die with it.</summary>
	internal void HostShipLost( Ship ship )
	{
		var ch = Body;
		DeathDrop( ch.IsValid() && ch.IsEva ? ch.WorldPosition : ship.WorldPosition, ship );
	}

	/// <summary>
	/// Empty your pockets and, if <paramref name="lostShip"/> is set, that ship's fitted modules, fuel and hold; 40% is
	/// destroyed and the rest scatters at <paramref name="at"/> (<see cref="CargoLoss"/>). Then the starter kit (a top-up).
	/// </summary>
	void DeathDrop( Vector3 at, Ship lostShip )
	{
		var items = Clear();
		if ( lostShip.IsValid() )
		{
			if ( lostShip.GetComponent<ShipLoadout>() is ShipLoadout loadout ) items.AddRange( loadout.TakeAllItems() );
			if ( lostShip.GetComponent<ShipCargo>() is ShipCargo hold ) items.AddRange( hold.Clear() );
		}
		CargoLoss.Scatter( Scene, at, CargoLoss.Apply( items ) );
		GiveStarterKit();
	}

	/// <summary>Everything you carry goes into <paramref name="ship"/>'s hold; what doesn't fit floats outside.</summary>
	void KnockOutInto( Ship ship )
	{
		var cargo = ship.GetComponent<ShipCargo>();
		var overflow = new List<ItemStack>();
		foreach ( var st in Clear() )
		{
			int left = cargo.Add( st.Item, st.Count, loaded: st.Loaded );
			if ( left > 0 ) overflow.Add( new ItemStack( st.Item, left, st.Loaded ) );
		}
		if ( overflow.Count > 0 )
			CargoLoss.Scatter( Scene, ship.GetComponentInChildren<Airlock>()?.OutsidePoint ?? ship.WorldPosition, overflow );
	}

	// ───────────────────────────── Admin ─────────────────────────────

	/// <summary>The playtest kit (numpad 5). Only while the host is running in the editor.</summary>
	[Rpc.Host]
	public void RequestAdminKit()
	{
		if ( !Net.CallerOwns( this ) ) return;
		if ( !Game.IsEditor ) { Notify( "Admin kit: only when the host runs in the editor", true ); return; }
		Pilot?.GiveAdminKitNow();
	}
}
