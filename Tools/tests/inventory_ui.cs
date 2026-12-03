// Inventory UI move logic (the same handlers the slots' mouse events call): drag between bag slots,
// click-pick + click-place, drag fuel into the ship's tank, drag a module into a weapon slot and back.
// PLAY MODE, aboard your ship, via run_csharp. Leaves the inventory as it found it apart from the test items.
var hud = Game.ActiveScene.GetAllComponents<SpaceBox.PlayerHud>().First();
var inv = SpaceBox.PlayerInventory.Local;
var pilot = SpaceBox.PlayerPilot.Local;
var loadout = pilot.HomeShip.GetComponent<SpaceBox.ShipLoadout>();
var r = new System.Collections.Generic.Dictionary<string, object>();
inv.IsOpen = true;
await Task.Delay( 100 );
SpaceBox.PlayerHud.SlotRef Bag( int i ) => new( SpaceBox.PlayerHud.SlotKind.Inventory, i );

// Drag: press on one slot, release on another
inv.Clear(); inv.GiveStarterKit();
inv.PutInSlot( 10, new SpaceBox.ItemStack( SpaceBox.Items.Rock, 7 ) );
hud.SlotDown( Bag( 10 ) ); hud.SlotUp( Bag( 15 ) );
r["drag rock 10 -> 15"] = $"{inv.Slots[10]?.Item?.DisplayName ?? "empty"} / {inv.Slots[15]?.Item?.DisplayName} x{inv.Slots[15]?.Count}";

// Click mode: press+release on the same slot picks up, then a press elsewhere places
hud.SlotDown( Bag( 15 ) ); hud.SlotUp( Bag( 15 ) );
r["click picked up"] = hud.Held is not null;
hud.SlotDown( Bag( 2 ) ); hud.SlotUp( Bag( 2 ) );
r["click placed in hotbar 3"] = $"{inv.Slots[2]?.Item?.DisplayName} x{inv.Slots[2]?.Count}, held={hud.Held is not null}";

// Fuel into the tank
inv.PutInSlot( 20, new SpaceBox.ItemStack( SpaceBox.Items.Fuel, 12 ) );
int tank0 = loadout.FuelCount;
hud.SlotDown( Bag( 20 ) ); hud.SlotUp( new( SpaceBox.PlayerHud.SlotKind.Fuel ) );
r["drag 12 fuel into tank"] = $"tank {tank0} -> {loadout.FuelCount}, slot 20 {inv.Slots[20]?.Count ?? 0}";

// Module into a weapon slot and back out
var laser = SpaceBox.Items.Get( "items/mining_laser.item" );
inv.PutInSlot( 21, new SpaceBox.ItemStack( laser, 1 ) );
var hp = loadout.SlotsIn( SpaceBox.FireGroup.Primary ).First( h => h.Equipped is null );
hud.SlotDown( Bag( 21 ) ); hud.SlotUp( new( SpaceBox.PlayerHud.SlotKind.Weapon, -1, hp ) );
r["drag mining laser into FIRE 1"] = $"{hp.Equipped?.DisplayName}, weapon={hp.Weapon?.DisplayName}";
hud.SlotDown( new( SpaceBox.PlayerHud.SlotKind.Weapon, -1, hp ) ); hud.SlotUp( Bag( 22 ) );
r["drag it back to the bag"] = $"slot empty={hp.Equipped is null}, bag 22={inv.Slots[22]?.Item?.DisplayName}";

// Tidy up test items
loadout.UnloadFuel( inv ); inv.Remove( SpaceBox.Items.Fuel, 12 ); inv.Remove( laser, 1 ); inv.Remove( SpaceBox.Items.Rock, 7 );
inv.IsOpen = false;
return r;
