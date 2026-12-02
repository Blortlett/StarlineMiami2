// Milestone 5 test: death -> ship lost, cargo (inventory + fitted modules + fuel) scattered, respawn in a fresh
// starter Fighter with the starter kit. Both ways to die. PLAY MODE (WalkableShip), via run_csharp.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
if ( pilot?.HomeShip is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) { ai.Enabled = false; ai.Ship.WorldPosition = new Vector3( 0, 0, -200000 ); }
int Pickups() => scene.GetAllComponents<SpaceBox.Pickup>().Count();

// Load up: cargo, a fitted pulse laser and some fuel
var ship = pilot.HomeShip;
var loadout = ship.GetComponent<SpaceBox.ShipLoadout>();
inv.Clear(); inv.GiveStarterKit();
inv.Add( SpaceBox.Items.Rock, 40 ); inv.Add( SpaceBox.Items.Metal, 12 );
var pulse = SpaceBox.Items.Get( "items/pulse_laser.item" );
inv.Add( pulse, 1 ); loadout.EquipFromInventory( loadout.SlotsIn( SpaceBox.FireGroup.Primary ).First(), inv, Array.FindIndex( inv.Slots, s => s?.Item == pulse ) );
inv.Add( SpaceBox.Items.Fuel, 8 ); loadout.LoadFuelFromInventory( inv, Array.FindIndex( inv.Slots, s => s?.Item == SpaceBox.Items.Fuel ) );
ship.WorldPosition = new Vector3( 3000, 3000, 0 );
int p0 = Pickups();

// 1) Ship destroyed
ship.ApplyDamage( 100000, ship.WorldPosition );
await Task.Delay( 200 );
r["1 after ship destroyed"] = new { pilot.IsDead, ShipGone = !ship.IsValid(), PickupsScattered = Pickups() - p0, Inventory = inv.Slots.Count( s => s is not null ) };
await Task.Delay( (int)(pilot.RespawnDelay * 1000) + 500 );
var fresh = pilot.HomeShip;
r["1 respawned"] = new { pilot.IsDead, Ship = fresh?.DisplayName, NewShip = fresh != ship, Fuel = fresh?.GetComponent<SpaceBox.ShipLoadout>()?.FuelCount, SlotsEmpty = fresh?.GetComponent<SpaceBox.ShipLoadout>()?.Hardpoints.All( h => h.Equipped is null ), Kit = string.Join( ",", inv.Slots.Where( s => s is not null ).Select( s => s.Item.DisplayName ) ), OnFoot = pilot.IsOnFoot };

// 2) Killed on a spacewalk (ship intact) -> ship still lost
var ch = pilot.Character;
fresh.ApplyDamage( 0, fresh.WorldPosition );
var airlock = fresh.GetComponentInChildren<SpaceBox.Airlock>();
ch.PlaceAt( airlock.GameObject ); airlock.Interact( ch );
inv.Add( SpaceBox.Items.Fuel, 5 );
await Task.Delay( 200 );
int p1 = Pickups();
ch.ApplyDamage( 500 );
await Task.Delay( 200 );
r["2 killed on a spacewalk"] = new { pilot.IsDead, ShipGone = !fresh.IsValid(), PickupsScattered = Pickups() - p1 };
await Task.Delay( (int)(pilot.RespawnDelay * 1000) + 500 );
r["2 respawned"] = new { pilot.IsDead, Ship = pilot.HomeShip?.DisplayName, Kit = string.Join( ",", inv.Slots.Where( s => s is not null ).Select( s => s.Item.DisplayName ) ) };

foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) ai.Enabled = true;
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return "done";
