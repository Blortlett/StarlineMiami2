// Milestone 1 test: inventory, hotbar, ship slots and fuel. Run in PLAY MODE (WalkableShip) via sbox-cli run_csharp.
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
if ( pilot is null || inv is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
var rock = SpaceBox.Items.Rock; var fuel = SpaceBox.Items.Fuel; var metal = SpaceBox.Items.Metal;
var pulse = SpaceBox.Items.Get( "items/pulse_laser.item" );
var gat = SpaceBox.Items.Get( "items/gatling_cannon.item" );

r["spawn ship"] = pilot.HomeShip?.DisplayName;
r["starter kit in hotbar 1"] = inv.Slots[0]?.Item?.DisplayName;
var loadout = pilot.HomeShip.GetComponent<SpaceBox.ShipLoadout>();
r["fighter slots (group1/group2) + fuel"] = $"{loadout.SlotsIn( SpaceBox.FireGroup.Primary ).Count()}/{loadout.SlotsIn( SpaceBox.FireGroup.Secondary ).Count()}, fuel {loadout.FuelCount}, all empty={loadout.Hardpoints.All( h => h.Equipped is null )}";

// Stacking and overflow
inv.Clear(); inv.GiveStarterKit();
int left = inv.Add( rock, 120 );
r["add 120 rock -> stacks, leftover"] = $"{string.Join( ",", inv.Slots.Where( s => s?.Item == rock ).Select( s => s.Count ) )} left {left}";
r["space for rock"] = inv.SpaceFor( rock );
int fill = inv.Add( metal, 10000 );
r["fill with metal: leftover, can add 1 rock?"] = $"{fill}, {inv.CanAdd( rock, 1 )}";
r["exchange 3 rock -> 1 fuel when full (should be false)"] = inv.CanExchange( new SpaceBox.ItemAmount[] { new() { Item = rock, Count = 3 } }, new SpaceBox.ItemAmount[] { new() { Item = fuel, Count = 1 } } );
inv.Clear(); inv.GiveStarterKit();
inv.Add( rock, 30 );
r["exchange 3 rock -> 1 fuel with room"] = inv.Exchange( new SpaceBox.ItemAmount[] { new() { Item = rock, Count = 3 } }, new SpaceBox.ItemAmount[] { new() { Item = fuel, Count = 1 } } ) + $" rock={inv.Count( rock )} fuel={inv.Count( fuel )}";

// Move: merge and swap
inv.Clear(); inv.GiveStarterKit();
inv.Add( rock, 30 ); inv.Add( rock, 0 );
int a = Array.FindIndex( inv.Slots, s => s?.Item == rock );
inv.PutInSlot( 20, new SpaceBox.ItemStack( rock, 25 ) );
inv.Move( 20, a );
r["merge 25 into 30 (max 50)"] = $"{inv.Slots[a].Count} + {inv.Slots[20]?.Count ?? 0}";
inv.Move( 0, a );
r["swap hand miner with rock stack"] = $"{inv.Slots[0]?.Item?.DisplayName} / {inv.Slots[a]?.Item?.DisplayName}";

// Ship equipment
inv.Clear(); inv.GiveStarterKit();
inv.Add( pulse, 1 ); inv.Add( gat, 1 ); inv.Add( fuel, 30 );
var hp = loadout.SlotsIn( SpaceBox.FireGroup.Primary ).First();
int ps = Array.FindIndex( inv.Slots, s => s?.Item == pulse );
r["equip pulse laser"] = loadout.EquipFromInventory( hp, inv, ps ) + $" weapon={hp.Weapon?.DisplayName} inv pulse={inv.Count( pulse )}";
await Task.Delay( 50 );
r["ship weapons after refresh"] = string.Join( ",", pilot.HomeShip.Weapons.Where( w => w.IsValid() ).Select( w => $"{w.DisplayName}/{w.Group}" ) );
int gs = Array.FindIndex( inv.Slots, s => s?.Item == gat );
r["swap in gatling (pulse returns)"] = loadout.EquipFromInventory( hp, inv, gs ) + $" weapon={hp.Weapon?.DisplayName} ammo={hp.Weapon?.AmmoItem?.DisplayName} inv pulse={inv.Count( pulse )}";
r["unequip gatling"] = loadout.Unequip( hp, inv ) + $" inv gatling={inv.Count( gat )} slot empty={hp.Equipped is null}";
int fs = Array.FindIndex( inv.Slots, s => s?.Item == fuel );
r["load fuel"] = loadout.LoadFuelFromInventory( inv, fs ) + $" tank={loadout.FuelCount} inv fuel={inv.Count( fuel )}";

// Leave things tidy for play: empty tank and slots again, starter kit only.
loadout.UnloadFuel( inv );
inv.Clear(); inv.GiveStarterKit();
inv.Add( rock, 23 ); inv.Add( metal, 7 ); inv.Add( pulse, 1 );
inv.IsOpen = true;
await Task.Delay( 600 );
var bmp = new Bitmap( 1280, 720 ); Game.ActiveScene.Camera.RenderToBitmap( bmp );
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {kv.Value}" ) ) );
return bmp;
