// The solar system (plan-sectors milestones 3-4). Run in play mode (offline, Station start) with sbox-cli run_csharp.
// Checks: four sectors in order from the star, only the starter loaded at first; Haven's traffic comes from its own
// spawner; numpad 1 (AdminTeleportPirates) loads Blight and puts you in the pirate station's first bay, with the
// sector's own look; Haven unloads behind you and takes its NPC ships with it; numpad 8 brings you back to Haven's hub;
// Ridgeway's copy of the trade station has its own ids.
var scene = Game.ActiveScene;
var streamer = SpaceBox.SectorStreamer.Of( scene );
var sectors = SpaceBox.SectorStreamer.Sectors;
var lines = new System.Collections.Generic.List<string>();
bool ok = true;
void Check( bool cond, string what ) { if ( !cond ) ok = false; lines.Add( (cond ? "ok " : "FAIL ") + what ); }
string Loaded() => string.Join( ",", streamer.LoadedSectors.Select( s => s.DisplayName ) );

Check( string.Join( ",", sectors.Select( s => s.DisplayName ) ) == "Cinder,Haven,Ridgeway,Blight", $"sectors {string.Join( ",", sectors.Select( s => s.DisplayName ) )}" );
Check( Loaded() == "Haven", $"loaded at start: {Loaded()}" );
var haven = sectors.First( s => s.IsStarter );
var havenRoot = streamer.RootOf( haven );
var spawner = havenRoot.GetComponent<SpaceBox.NpcSpawner>();
await GameTask.DelayRealtimeSeconds( 1f );
var havenNpcs = spawner.Entries.SelectMany( e => spawner.AliveFor( e ) ).ToList();
Check( spawner.IsValid() && havenNpcs.Count == 7, $"haven traffic {havenNpcs.Count} ({string.Join( ",", spawner.Entries )})" );
Check( scene.GetAllComponents<SpaceBox.NpcSpawner>().Count() == 1, "one spawner (haven's)" );

// Numpad 1: to the pirate station.
var pilot = SpaceBox.PlayerPilot.Local;
var me = pilot.Character;
var sunBefore = streamer.Sun?.WorldRotation.Angles().yaw;
Check( pilot.AdminTeleportPirates(), "admin teleport to the pirates" );
var blight = sectors.First( s => s.Pirates && s.DisplayName == "Blight" );
Check( streamer.IsLoaded( blight ), $"blight loaded: {Loaded()}" );
var pirate = me.Ship;
Check( pirate.IsValid() && pirate.GameObject.Name == "Blight Pirate Station" && streamer.SectorOf( pirate.GameObject ) == blight, $"aboard {pirate?.GameObject.Name}" );
var bays = pirate.GetComponentsInChildren<SpaceBox.DockZone>().ToList();
Check( bays.Count == 2, $"bays {bays.Count}" );
Check( bays.Count > 0 && bays[0].Contains( me.WorldPosition ), "standing in bay 1" );
Check( blight.Contains( me.WorldPosition ), $"in blight at {me.WorldPosition}" );
await GameTask.DelayRealtimeSeconds( 0.5f );
Check( streamer.Current == blight, $"current sector {streamer.Current?.DisplayName}" );
Check( streamer.Backdrop?.MaterialOverride?.ResourcePath == "materials/scifi_space/nebula_03.vmat", $"backdrop {streamer.Backdrop?.MaterialOverride?.ResourcePath}" );
Check( streamer.Sun is not null && MathF.Abs( streamer.Sun.WorldRotation.Angles().yaw - sunBefore.Value ) > 1f, $"sun yaw {sunBefore:0} -> {streamer.Sun?.WorldRotation.Angles().yaw:0}" );

// Walk a little: the bay's walls hold.
var start = me.LocalPosition;
me.ScriptedMove = new Vector2( 0, 1 );
await GameTask.DelayRealtimeSeconds( 3f );
me.ScriptedMove = Vector2.Zero;
Check( me.LocalPosition.Distance( start ) > 100 && bays[0].Contains( me.WorldPosition ) || me.Interior.Floors.Count > 0, $"walked {me.LocalPosition.Distance( start ):0} in the bay" );

// Haven unloads behind us, with its traffic.
var t = RealTime.Now;
while ( streamer.IsLoaded( haven ) && RealTime.Now - t < 20 ) await GameTask.DelayRealtimeSeconds( 0.5f );
Check( !streamer.IsLoaded( haven ), $"haven unloaded after {RealTime.Now - t:0.0} s; loaded {Loaded()}" );
Check( havenNpcs.All( s => !s.IsValid() ), $"haven's NPC ships gone ({havenNpcs.Count( s => s.IsValid() )} left)" );

// Numpad 8: back to Haven's hub (the starter station, loaded again).
Check( pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Hub ), "admin teleport to the hub" );
Check( me.Ship.IsValid() && me.Ship.GameObject.Name == "Haven Station", $"aboard {me.Ship?.GameObject.Name}" );
Check( streamer.IsLoaded( haven ), "haven loaded again" );

// Ridgeway: a second trade station with its own ids.
var ridgeway = sectors.First( s => s.DisplayName == "Ridgeway" );
var rRoot = streamer.Ensure( ridgeway );
streamer.Destination = ridgeway;   // keep it while we look
await GameTask.DelayRealtimeSeconds( 0.5f );
var rStation = rRoot.GetComponentsInChildren<SpaceBox.Ship>().FirstOrDefault( s => s.IsStatic );
var hStation = me.Ship;
Check( rStation.IsValid() && rStation.GameObject.Id != hStation.GameObject.Id, $"ridgeway station {rStation?.GameObject.Name}" );
Check( rStation.IsValid() && SpaceBox.StationHouse.In( rStation ).Count() == SpaceBox.StationHouse.In( hStation ).Count(), $"houses {SpaceBox.StationHouse.In( rStation ).Count()}" );
Check( rRoot.GetComponentsInChildren<SpaceBox.PoliceStation>().Any(), "ridgeway has police" );
streamer.Destination = null;
return (ok ? "PASS " : "FAIL ") + string.Join( " | ", lines );
