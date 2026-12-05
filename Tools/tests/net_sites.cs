// Multiplayer test for runtime-built sites (plan-sectors milestone 1). Needs a real session:
//   sbox-cli --call network_start_hosting ; sbox-cli --call network_spawn_instance   (wait until network_status shows 2)
// Then run this on the host. It builds a second copy of the trade station under Haven on every machine (as a sector
// loading mid-game will), puts two NPCs and the host's player in it, and asks every machine for a NetDiag report.
// Expect: the client lists both stations with the same ids as the host, every character attached ("netparent ...
// attached" = all), and each character id at the same position on both (compare the "at:" lists).
var site = new Guid( "77777777-1111-4222-8333-555555555555" );
SpaceBox.NetDiag.BuildTestSite( site, new Vector3( 34000, 6000, -40000 ) );
await GameTask.DelayRealtimeSeconds( 2f );
var station = Game.ActiveScene.GetAllComponents<SpaceBox.Ship>().First( s => s.GameObject.Name == "Test Station" && s.WorldPosition.z < -1000 );
var it = station.GetComponentInChildren<SpaceBox.ShipInterior>();
// NPCs standing in the new station: one in the hub, one on a dock (parented to the station root, as civilians are).
var a = SpaceBox.NpcCharacter.Spawn( it, new Vector3( -300, 200, 0 ) );
var b = SpaceBox.NpcCharacter.Spawn( it, new Vector3( -15000, 0, 0 ) );
// And move the host's player into it (parented to its Interior).
SpaceBox.PlayerPilot.Local.Character.MoveAboard( station );
await GameTask.DelayRealtimeSeconds( 3f );
SpaceBox.NetDiag.RequestReports();
await GameTask.DelayRealtimeSeconds( 3f );
return string.Join( " || ", SpaceBox.NetDiag.Reports );
