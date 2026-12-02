// Milestone 6 test: park by the trade station, spacewalk to its airlock, board, sell to the trader for credits,
// leave (still tethered to your own ship) and get back aboard. PLAY MODE (WalkableShip), via run_csharp.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) { ai.Enabled = false; ai.Ship.WorldPosition = new Vector3( 0, 0, -200000 ); }

var station = scene.GetAllComponents<SpaceBox.Ship>().First( s => s.IsStatic );
var stationLock = station.GetComponentInChildren<SpaceBox.Airlock>();
var col = station.GetComponent<BoxCollider>();
r["station"] = new { station.DisplayName, Size = col.Scale.ToString(), Door = stationLock.OutsidePoint.ToString() };

// Park the home ship tail-first near the station door.
var ship = pilot.HomeShip;
ship.WorldRotation = Rotation.FromYaw( 180 );
ship.WorldPosition = stationLock.OutsidePoint + new Vector3( -1000, 0, 0 );
ship.SetMotion( Vector3.Zero, 0 );
await Task.Delay( 200 );
var homeLock = ship.GetComponentInChildren<SpaceBox.Airlock>();
r["door to door distance"] = MathF.Round( homeLock.OutsidePoint.WithZ( 0 ).Distance( stationLock.OutsidePoint.WithZ( 0 ) ) );

inv.Clear(); inv.GiveStarterKit();
inv.Add( SpaceBox.Items.Rock, 30 ); inv.Add( SpaceBox.Items.Metal, 4 );

// Out of our ship, float to the station door, go in
ch.PlaceAt( homeLock.GameObject ); homeLock.Interact( ch );
await Task.Delay( 100 );
ch.WorldPosition = stationLock.OutsidePoint + new Vector3( -60, 0, 0 );
await Task.Delay( 200 );
r["prompt at station door"] = ch.Focus?.GetPrompt( ch );
ch.Focus?.Interact( ch );
await Task.Delay( 200 );
r["inside station"] = new { ch.IsEva, In = ch.Ship?.DisplayName, ShipEquipmentPanelHidden = !pilot.IsAboardShip };

// Walk up to the trader and sell
var trader = station.GetComponentInChildren<SpaceBox.Trader>();
var tpos = ch.Interior.ToShipLocal( trader.GameObject ).Position;
ch.LocalPosition = new Vector3( tpos.x - 110, 0, ch.Interior.FloorHeight );
await Task.Delay( 150 );
r["prompt at counter"] = ch.Focus?.GetPrompt( ch );
ch.Focus?.Interact( ch );
await Task.Delay( 100 );
int earned = trader.Sell( inv, SpaceBox.Items.Rock, 30 ) + trader.Sell( inv, SpaceBox.Items.Metal, 4 );
await Task.Delay( 300 );
var shot = new Bitmap( 1280, 720 ); scene.Camera.RenderToBitmap( shot );
r["sold"] = new { Earned = earned, inv.Credits, RockLeft = inv.Count( SpaceBox.Items.Rock ), TradeOpen = ch.OpenTrader == trader };

// Leave the station: tether should be back on our own ship; then go home
ch.OpenTrader = null;
ch.PlaceAt( stationLock.GameObject );
stationLock.Interact( ch );
await Task.Delay( 200 );
r["left station"] = new { ch.IsEva, TetheredTo = ch.Ship?.DisplayName };
ch.WorldPosition = homeLock.OutsidePoint + new Vector3( 60, 0, 0 );
await Task.Delay( 200 );
r["prompt at home door"] = ch.Focus?.GetPrompt( ch ) + " / " + ch.Focus?.Ship?.DisplayName;
ch.Focus?.Interact( ch );
await Task.Delay( 200 );
r["home"] = new { ch.IsEva, In = ch.Ship?.DisplayName, pilot.IsAboardShip };

foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) ai.Enabled = true;
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return shot;
