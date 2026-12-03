// Milestone 3 test: build mode, Smeltery, Crafting Station, crafting, refunds. PLAY MODE (WalkableShip, Fighter), via run_csharp.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var ch = pilot?.Character;
var inv = SpaceBox.PlayerInventory.Local;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
var rock = SpaceBox.Items.Rock; var fuel = SpaceBox.Items.Fuel; var metal = SpaceBox.Items.Metal;
var build = ch.Build;
var interior = ch.Interior;
ch.PlaceAt( interior.SpawnPoint );

inv.Clear(); inv.GiveStarterKit();
inv.Add( rock, 150 );
int walls0 = interior.Walls.Count;

// 1) Build a Smeltery against the hall side
build.Toggle();
build.Selected = build.Buildables.First( b => b.DisplayName == "Smeltery" );
build.ScriptedCell = new Vector2( -110, 60 );
await Task.Delay( 100 );
r["1 can place smeltery"] = $"{build.CanPlace} {build.Blocked}";
build.PlaceHere();
await Task.Delay( 200 );
r["1 placed"] = new { Rock = inv.Count( rock ), Pieces = interior.GetComponentsInChildren<SpaceBox.PlacedPiece>().Count(), WallsAdded = interior.Walls.Count - walls0 };

// 2) Invalid spots
build.ScriptedCell = new Vector2( -110, 100 );   // through the hull wall
await Task.Delay( 60 );
r["2 into a wall"] = $"{build.CanPlace} {build.Blocked}";
build.ScriptedCell = new Vector2( -100, 0 );     // blocking the walkway / spawn
await Task.Delay( 60 );
r["2 on the walkway"] = $"{build.CanPlace} {build.Blocked}";

// 3) Smelt: fuel and metal
var smeltery = interior.GetComponentsInChildren<SpaceBox.CraftingBench>().First();
smeltery.Interact( ch );
var smeltFuel = smeltery.Recipes.First( x => x.Output == fuel );
var smeltMetal = smeltery.Recipes.First( x => x.Output == metal );
for ( int i = 0; i < 6; i++ ) smeltFuel.TryCraft( inv );
for ( int i = 0; i < 25; i++ ) smeltMetal.TryCraft( inv );
r["3 smelted"] = new { Open = ch.OpenBench == smeltery, Rock = inv.Count( rock ), Fuel = inv.Count( fuel ), Metal = inv.Count( metal ) };

// 4) Build a Crafting Station, craft a Mining Laser and some ammo
build.Selected = build.Buildables.First( b => b.DisplayName == "Crafting Station" );
build.ScriptedCell = new Vector2( 20, 60 );
await Task.Delay( 100 );
r["4 can place crafting station"] = $"{build.CanPlace} {build.Blocked}";
build.PlaceHere();
await Task.Delay( 200 );
var station = interior.GetComponentsInChildren<SpaceBox.CraftingBench>().First( b => b.Station == SpaceBox.CraftStation.CraftingStation );
var laser = station.Recipes.First( x => x.Output?.DisplayName == "Mining Laser" );
var pulse = station.Recipes.First( x => x.Output?.DisplayName == "Pulse Laser" );
r["4 craft mining laser"] = laser.TryCraft( inv ) + $" lasers={inv.Count( laser.Output )} metal={inv.Count( metal )} fuel={inv.Count( fuel )}";
r["4 craft pulse laser (too expensive)"] = pulse.TryCraft( inv );

// 5) Remove the Smeltery: declined when full, refunded with room
build.ScriptedCell = new Vector2( -110, 60 );
// "Full" must leave no room for the 5 Rock refund: fill the empty slots, then top up the part-full Rock stacks
// (without the top-up the refund merges into the Rock stack and the removal succeeds).
inv.Add( SpaceBox.Items.Get( "items/gatling_rounds.item" ), 100000 );
int rockTopUp = inv.SpaceFor( rock );
inv.Add( rock, rockTopUp );
await Task.Delay( 60 );
build.RemoveHere();
await Task.Delay( 200 );
r["5 remove with full inventory"] = $"pieces={interior.GetComponentsInChildren<SpaceBox.PlacedPiece>().Count()} room for rock={inv.SpaceFor( rock )}";
inv.Remove( SpaceBox.Items.Get( "items/gatling_rounds.item" ), inv.Count( SpaceBox.Items.Get( "items/gatling_rounds.item" ) ) );
inv.Remove( rock, rockTopUp );
int rockBefore = inv.Count( rock );
build.RemoveHere();
await Task.Delay( 200 );
r["5 remove with room"] = $"pieces={interior.GetComponentsInChildren<SpaceBox.PlacedPiece>().Count()} rock {rockBefore}->{inv.Count( rock )}";

// Put the Smeltery back for the picture
build.Selected = build.Buildables.First( b => b.DisplayName == "Smeltery" );
build.PlaceHere();
build.Selected = build.Buildables.First( b => b.DisplayName == "Crafting Station" );
build.ScriptedCell = new Vector2( 60, -60 );
await Task.Delay( 400 );
var shot = new Bitmap( 1280, 720 ); scene.Camera.RenderToBitmap( shot );
build.ScriptedCell = null;
build.Toggle();
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return shot;
