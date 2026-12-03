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

	/// <summary>The hold of a ship whose cargo window the caller may use (next to its hold, and allowed to open it).</summary>
	ShipCargo OpenableCargo( GameObject shipObject )
	{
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
		else MoveBetween( cargo, from, this, to );
	}

	/// <summary>Take All from a ship's hold.</summary>
	[Rpc.Host]
	public void RequestTakeAll( GameObject shipObject )
	{
		if ( !Net.CallerOwns( this ) || OpenableCargo( shipObject ) is not ShipCargo cargo ) return;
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

	// ───────────────────────────── Death ─────────────────────────────

	/// <summary>
	/// You died (see <see cref="PlayerPilot.Die(bool)"/>): the host empties your pockets and, if <paramref name="shipLost"/>,
	/// your ship's fitted modules, fuel and hold; 40% is destroyed and the rest scatters at <paramref name="at"/>
	/// (<see cref="CargoLoss"/>). Then the starter kit (a top-up, so asking twice gives nothing).
	/// </summary>
	[Rpc.Host]
	public void RequestDeathDrop( Vector3 at, bool shipLost, GameObject homeShipObject )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var items = Clear();
		var ship = homeShipObject?.GetComponent<Ship>();
		if ( shipLost && ship.IsValid() && (ship.IsClaimedBy( Network.OwnerId ) || !Networking.IsActive) )
		{
			if ( ship.GetComponent<ShipLoadout>() is ShipLoadout loadout ) items.AddRange( loadout.TakeAllItems() );
			if ( ship.GetComponent<ShipCargo>() is ShipCargo hold ) items.AddRange( hold.Clear() );
		}
		CargoLoss.Scatter( Scene, at, CargoLoss.Apply( items ) );
		GiveStarterKit();
	}

	/// <summary>Knocked out aboard an NPC ship: everything you carry goes into its hold; what doesn't fit floats outside.</summary>
	[Rpc.Host]
	public void RequestKnockOut( GameObject shipObject )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var ship = shipObject?.GetComponent<Ship>();
		var cargo = ship.IsValid() ? ship.GetComponent<ShipCargo>() : null;
		if ( !cargo.IsValid() || ship.IsClaimed ) return;
		var overflow = new List<ItemStack>();
		foreach ( var st in Clear() )
		{
			int left = cargo.Add( st.Item, st.Count );
			if ( left > 0 ) overflow.Add( new ItemStack( st.Item, left ) );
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
