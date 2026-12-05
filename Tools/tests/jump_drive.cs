// Jump drive (plan-sectors milestone 5). Run in play mode (offline, Station start) with sbox-cli run_csharp.
// Checks: a starter ship at Haven's edge, the player aboard; no jump to the sector you're in or without the fuel; a jump to
// Ridgeway takes its fuel, spools, turns to face it and travels in a straight line (no collider, stars streak, no other
// sector loads on the way, Ridgeway loads before arrival), arrives just inside Ridgeway with the pilot still aboard;
// Haven unloads behind.
var scene = Game.ActiveScene;
var streamer = SpaceBox.SectorStreamer.Of( scene );
var sectors = SpaceBox.SectorStreamer.Sectors;
var haven = sectors.First( s => s.DisplayName == "Haven" );
var ridgeway = sectors.First( s => s.DisplayName == "Ridgeway" );
var lines = new System.Collections.Generic.List<string>();
bool ok = true;
void Check( bool cond, string what ) { if ( !cond ) ok = false; lines.Add( (cond ? "ok " : "FAIL ") + what ); }
string Loaded() => string.Join( ",", streamer.LoadedSectors.Select( s => s.DisplayName ) );

var pilot = SpaceBox.PlayerPilot.Local;
if ( pilot.Ship is not null ) pilot.LeaveHelm();
pilot.SwapHomeShip( 0 );
await GameTask.DelayRealtimeSeconds( 0.5f );
var ship = pilot.HomeShip;
ship.WorldPosition = new Vector3( -20000, -30000, ship.WorldPosition.z );
ship.WorldRotation = Rotation.Identity;
ship.SetMotion( Vector3.Zero, 0 );
pilot.Character.MoveAboard( ship );
await GameTask.DelayRealtimeSeconds( 0.3f );
pilot.Character.PlaceAt( ship.GetComponentInChildren<SpaceBox.Helm>().StandPoint );   // aboard (the helm itself isn't needed)
Check( pilot.Character.Ship == ship, $"aboard the {ship.DisplayName}" );

var loadout = ship.GetComponent<SpaceBox.ShipLoadout>();
loadout.FuelCount = 2;
Check( ship.JumpBlocked( haven ) is string here && here.Contains( "already" ), $"haven blocked: {ship.JumpBlocked( haven )}" );
Check( ship.JumpBlocked( ridgeway ) is string poor && poor.Contains( "fuel" ), $"no fuel blocked: {ship.JumpBlocked( ridgeway )}" );
loadout.FuelCount = 50;
var arrival = SpaceBox.Ship.JumpArrival( ridgeway, ship.WorldPosition );
float dist = ship.WorldPosition.Distance( arrival );
int cost = SpaceBox.Ship.JumpFuelCost( dist );
float travel = SpaceBox.Ship.JumpTravelTime( dist );
Check( cost >= 8 && cost <= 14, $"cost {cost} for {dist / 1000:0}k, travel {travel:0.0} s" );
Check( ship.StartJump( ridgeway ) is null, "jump started" );
Check( loadout.FuelCount == 50 - cost, $"fuel {loadout.FuelCount}" );
Check( ship.JumpPhase == SpaceBox.JumpPhase.Spool && streamer.Destination == ridgeway, $"spooling, destination {streamer.Destination?.DisplayName}" );

var t = RealTime.Now;
while ( ship.JumpPhase != SpaceBox.JumpPhase.Travel && RealTime.Now - t < 8 ) await GameTask.DelayRealtimeSeconds( 0.1f );
Check( ship.JumpPhase == SpaceBox.JumpPhase.Travel, $"travelling after {RealTime.Now - t:0.0} s" );
var dir = (arrival - ship.WorldPosition).WithZ( 0 ).Normal;
Check( ship.Forward.Dot( dir ) > 0.999f, $"facing it ({ship.Forward.Dot( dir ):0.0000})" );
var start = ship.WorldPosition;

// On the way.
await GameTask.DelayRealtimeSeconds( travel * 0.5f );
var mid = ship.WorldPosition;
var off = (mid - start).WithZ( 0 );
float sideways = (off - dir * off.Dot( dir )).Length;
Check( ship.JumpPhase == SpaceBox.JumpPhase.Travel && off.Length > dist * 0.3f && sideways < 50f, $"halfway: {off.Length / 1000:0}k along, {sideways:0} off the line, speed {ship.Speed:0}" );
Check( ship.GetComponent<BoxCollider>( true )?.Enabled == false, "no collider" );
var star = scene.GetAllComponents<SpaceBox.Starfield>().SelectMany( f => f.GameObject.Children ).FirstOrDefault();
Check( star is not null && star.WorldScale.x > star.WorldScale.y * 3f, $"stars streak {star?.WorldScale.x / star?.WorldScale.y:0.0}x" );
Check( streamer.IsLoaded( ridgeway ), $"ridgeway loaded on the way: {Loaded()}" );
Check( !sectors.Any( s => s != haven && s != ridgeway && streamer.IsLoaded( s ) ), $"nothing else loaded: {Loaded()}" );

t = RealTime.Now;
while ( ship.IsJumping && RealTime.Now - t < travel + 5 ) await GameTask.DelayRealtimeSeconds( 0.1f );
Check( !ship.IsJumping, $"arrived {RealTime.Now - t:0.0} s after halfway" );
Check( ship.WorldPosition.Distance( arrival ) < 500f && ridgeway.Contains( ship.WorldPosition ), $"at the arrival point ({ship.WorldPosition.Distance( arrival ):0} off), in ridgeway" );
var local = pilot.Character.LocalPosition;
Check( pilot.Character.Ship == ship && pilot.Character.GameObject.Parent == ship.GetComponentInChildren<SpaceBox.ShipInterior>().GameObject, $"still aboard, local {local}" );
Check( ship.GetComponent<BoxCollider>( true )?.Enabled == true && ship.Speed > 100f && ship.Speed < ship.MaxSpeed, $"solid again, coasting at {ship.Speed:0}" );
Check( streamer.Current == ridgeway, $"current sector {streamer.Current?.DisplayName}" );

t = RealTime.Now;
while ( streamer.IsLoaded( haven ) && RealTime.Now - t < 20 ) await GameTask.DelayRealtimeSeconds( 0.5f );
Check( !streamer.IsLoaded( haven ), $"haven unloaded: {Loaded()}" );
return (ok ? "PASS " : "FAIL ") + string.Join( " | ", lines );
