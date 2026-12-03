// Milestone 5 test: death -> ship lost, cargo (inventory + fitted modules + fuel) scattered, respawn in a fresh
// starter Fighter with the starter kit. Both ways to die. PLAY MODE (WalkableShip), via run_csharp.
// Since plan-npc-life-boarding M2: 40% of it is destroyed - each stack drops floor(count x 0.6) and a single
// item drops with a 60% chance ("Ok" checks exactly that per item).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
if ( pilot?.HomeShip is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) { ai.Enabled = false; ai.Ship.WorldPosition = new Vector3( 0, 0, -200000 ); }
int Pickups() => scene.GetAllComponents<SpaceBox.Pickup>().Count();
// What we carry (inventory + ship), and what should drop of it: stacks keep floor(count x 0.6), singles 0 or 1.
System.Collections.Generic.List<SpaceBox.ItemStack> Carried( SpaceBox.Ship s ) =>
	inv.Slots.Where( x => x is not null ).Select( x => x.Clone() )
		.Concat( s.IsValid() ? s.GetComponent<SpaceBox.ShipLoadout>().AllItems() : Enumerable.Empty<SpaceBox.ItemStack>() ).ToList();
object DropReport( System.Collections.Generic.List<SpaceBox.ItemStack> had, System.Collections.Generic.HashSet<SpaceBox.Pickup> old )
{
	var dropped = scene.GetAllComponents<SpaceBox.Pickup>().Where( p => !old.Contains( p ) ).GroupBy( p => p.Item ).ToDictionary( g => g.Key, g => g.Sum( p => p.Count ) );
	var rows = had.GroupBy( x => x.Item ).Select( g =>
	{
		int min = g.Sum( x => x.Count == 1 ? 0 : (int)MathF.Floor( x.Count * 0.6f + 0.0001f ) );
		int max = g.Sum( x => x.Count == 1 ? 1 : (int)MathF.Floor( x.Count * 0.6f + 0.0001f ) );
		int got = dropped.TryGetValue( g.Key, out var n ) ? n : 0;
		return new { Item = g.Key.DisplayName, Had = g.Sum( x => x.Count ), Expect = min == max ? $"{min}" : $"{min}..{max}", Dropped = got, Ok = got >= min && got <= max };
	} ).ToList();
	return new { AllOk = rows.All( x => x.Ok ), Items = rows };
}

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
var had1 = Carried( ship ); var old1 = scene.GetAllComponents<SpaceBox.Pickup>().ToHashSet();

// 1) Ship destroyed
ship.ApplyDamage( 100000, ship.WorldPosition );
await Task.Delay( 200 );
r["1 after ship destroyed"] = new { pilot.IsDead, ShipGone = !ship.IsValid(), PickupsScattered = Pickups() - p0, Inventory = inv.Slots.Count( s => s is not null ) };
r["1 drops (60%)"] = DropReport( had1, old1 );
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
var had2 = Carried( fresh ); var old2 = scene.GetAllComponents<SpaceBox.Pickup>().ToHashSet();
ch.ApplyDamage( 500 );
await Task.Delay( 200 );
r["2 killed on a spacewalk"] = new { pilot.IsDead, ShipGone = !fresh.IsValid(), PickupsScattered = Pickups() - p1 };
r["2 drops (60%)"] = DropReport( had2, old2 );
await Task.Delay( (int)(pilot.RespawnDelay * 1000) + 500 );
r["2 respawned"] = new { pilot.IsDead, Ship = pilot.HomeShip?.DisplayName, Kit = string.Join( ",", inv.Slots.Where( s => s is not null ).Select( s => s.Item.DisplayName ) ) };

foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) ai.Enabled = true;
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return "done";
