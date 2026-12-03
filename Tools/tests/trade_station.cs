// Trade station test (Station_01 with ship docks): fly the home ship into Dock 1 (and, as a control, at a solid part of
// the ring), the hull hides over the dock, step off onto the dock, sell to the trader, board again from the dock's
// airlock; then the spacewalk way in: park outside, float to the dock's outer door, enter. PLAY MODE (WalkableShip), via run_csharp.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) { ai.Enabled = false; ai.Ship.WorldPosition = new Vector3( 0, 0, -200000 ); }

async Task Seconds( float s ) { var t0 = Time.Now; while ( Time.Now - t0 < s ) { cancellationToken.ThrowIfCancellationRequested(); await Task.Delay( 10 ); } }

var station = scene.GetAllComponents<SpaceBox.Ship>().First( s => s.IsStatic );
var interior = station.GetComponentInChildren<SpaceBox.ShipInterior>();
var dock = station.GetComponentsInChildren<SpaceBox.DockZone>().First( d => d.GameObject.Name.StartsWith( "Dock 1" ) );
var dockLock = dock.GetComponentInChildren<SpaceBox.Airlock>();
var door = dockLock.OutsidePoint;   // the dock airlock's outer door, over the dock's mouth
var pad = dock.WorldPosition.WithZ( 0 ) + (door - dock.WorldPosition).WithZ( 0 ).Normal * -1100f;   // roughly over the middle pad
r["station"] = new { station.DisplayName, station.Radius, Docks = station.GetComponentsInChildren<SpaceBox.DockZone>().Count(), DoorFromCentre = MathF.Round( (door - station.WorldPosition).WithZ( 0 ).Length ) };

var ship = pilot.HomeShip;
var loadout = ship.GetComponent<SpaceBox.ShipLoadout>();
loadout.FuelCount = 50;
var homeLock = ship.GetComponentInChildren<SpaceBox.Airlock>();
var cam = scene.Camera;

// 1) Control: fly straight at a solid stretch of the ring (45 degrees round from Dock 1's mouth): it stops at the hull.
var outward = (door - station.WorldPosition).WithZ( 0 ).Normal;
var sideDir = Rotation.FromYaw( 45 ) * outward;
ship.WorldPosition = station.WorldPosition + sideDir * (station.Radius + 3000);
ship.WorldRotation = Rotation.LookAt( -sideDir );
ship.SetMotion( Vector3.Zero, 0 );
var bot = ship.GameObject.Components.Create<SpaceBox.ScriptedPilot>();
bot.Possess( ship );
ship.Mode = SpaceBox.FlightMode.Strafe;
bot.Input = new SpaceBox.ShipInput { Throttle = 1, AimPoint = station.WorldPosition };
await Seconds( 6f );
r["1 into the ring (should stop at the hull)"] = new { FromCentre = MathF.Round( (ship.WorldPosition - station.WorldPosition).WithZ( 0 ).Length ), RingOuter = station.Radius };

// 2) Fly into Dock 1 through its mouth and stop over the middle pad.
ship.WorldPosition = station.WorldPosition + outward * (station.Radius + 3000);
ship.WorldRotation = Rotation.LookAt( -outward );
ship.SetMotion( Vector3.Zero, 0 );
bot.Input = new SpaceBox.ShipInput { Throttle = 0.6f, AimPoint = station.WorldPosition };
for ( int i = 0; i < 1500 && (ship.WorldPosition - pad).WithZ( 0 ).Length > 400; i++ ) await Task.Delay( 10 );
bot.Input = new SpaceBox.ShipInput { AimPoint = station.WorldPosition };
await Seconds( 3f );
bot.Release(); bot.Destroy();
await Task.Delay( 100 );
r["2 flew into the dock"] = new { InDock = dock.Contains( ship.WorldPosition ), PadMiss = MathF.Round( (ship.WorldPosition - pad).WithZ( 0 ).Length ), Speed = MathF.Round( ship.Speed ), HullHidden = cam.RenderExcludeTags.Has( interior.HideTag ) };

// 3) Step off: the home airlock opens onto the dock, no spacewalk.
inv.Clear(); inv.GiveStarterKit();
inv.Add( SpaceBox.Items.Rock, 30 ); inv.Add( SpaceBox.Items.Metal, 4 );
ch.TeleportAboard( ship );
await Task.Delay( 200 );
ch.PlaceAt( homeLock.GameObject );
await Task.Delay( 150 );
r["3 prompt at home airlock"] = ch.Focus?.GetPrompt( ch );
homeLock.Interact( ch );
await Task.Delay( 200 );
r["3 stepped off"] = new { ch.IsEva, In = ch.Ship?.DisplayName, OnDock = dock.Contains( ch.WorldPosition ), Z = MathF.Round( ch.WorldPosition.z ), HullHidden = cam.RenderExcludeTags.Has( interior.HideTag ) };

// 4) To the trader (teleported: it's ~13,000 units of walking) and sell.
var trader = station.GetComponentInChildren<SpaceBox.Trader>();
var tloc = ch.Interior.ToShipLocal( trader.GameObject );
var front = tloc.Position + tloc.Rotation.Forward.WithZ( 0 ).Normal * 110f;   // across the counter from the trader
ch.LocalPosition = new Vector3( front.x, front.y, ch.Interior.FloorHeight );
await Task.Delay( 150 );
r["4 prompt at counter"] = ch.Focus?.GetPrompt( ch );
ch.Focus?.Interact( ch );
await Task.Delay( 100 );
int earned = trader.Sell( inv, SpaceBox.Items.Rock, 30 ) + trader.Sell( inv, SpaceBox.Items.Metal, 4 );
await Task.Delay( 300 );
var shot = new Bitmap( 1280, 720 ); cam.RenderToBitmap( shot );
r["4 sold"] = new { Earned = earned, inv.Credits, RockLeft = inv.Count( SpaceBox.Items.Rock ), TradeOpen = ch.OpenTrader == trader, HullHidden = cam.RenderExcludeTags.Has( interior.HideTag ) };
ch.OpenTrader = null;

// 5) Back to the dock and aboard from the dock's airlock.
ch.PlaceAt( dockLock.GameObject );
await Task.Delay( 150 );
r["5 prompt at dock airlock"] = ch.Focus?.GetPrompt( ch );
dockLock.Interact( ch );
await Task.Delay( 200 );
r["5 back aboard"] = new { ch.IsEva, In = ch.Ship?.GameObject.Name, pilot.IsAboardShip };

// 6) The spacewalk way in: home ship parked tail-in just outside the ring, float to the dock's outer door.
ship.WorldRotation = Rotation.LookAt( outward );
ship.WorldPosition = station.WorldPosition + outward * (station.Radius + 1270);
ship.SetMotion( Vector3.Zero, 0 );
await Task.Delay( 200 );
ch.PlaceAt( homeLock.GameObject ); homeLock.Interact( ch );
await Task.Delay( 100 );
r["6 spacewalk"] = new { ch.IsEva, TetheredTo = ch.Ship?.DisplayName };
ch.WorldPosition = door + outward * 60;
await Task.Delay( 200 );
r["6 prompt at dock outer door"] = ch.Focus?.GetPrompt( ch ) + " / " + ch.Focus?.Ship?.DisplayName;
ch.Focus?.Interact( ch );
await Task.Delay( 200 );
r["6 in through the dock"] = new { ch.IsEva, In = ch.Ship?.DisplayName, AtDockAirlock = MathF.Round( ch.WorldPosition.WithZ( 0 ).Distance( dockLock.WorldPosition.WithZ( 0 ) ) ) };

// Home again for whatever runs next.
ch.TeleportAboard( ship );
foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) ai.Enabled = true;
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return shot;
