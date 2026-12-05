// Sector streaming (plan-sectors milestone 2). Run in play mode (offline, Station start) with sbox-cli run_csharp.
// Checks: the starter sector (Haven) loads on start with the station where it used to be; mining a rock, flying far
// enough away that Haven unloads, and coming back keeps the rock's mined state; the player is kept (not destroyed).
var scene = Game.ActiveScene;
var streamer = SpaceBox.SectorStreamer.Of( scene );
var haven = SpaceBox.SectorStreamer.Starter;
var lines = new System.Collections.Generic.List<string>();
bool ok = true;
void Check( bool cond, string what ) { if ( !cond ) ok = false; lines.Add( (cond ? "ok " : "FAIL ") + what ); }

Check( haven is not null && haven.DisplayName == "Haven", $"starter sector {haven?.DisplayName}" );
Check( streamer.IsLoaded( haven ), "haven loaded on start" );
var station = scene.GetAllComponents<SpaceBox.Ship>().FirstOrDefault( s => s.IsStatic && s.GameObject.Name == "Haven Station" );
Check( station.IsValid() && station.WorldPosition.Distance( new Vector3( 34000, 6000, 0 ) ) < 1, $"station at {station?.WorldPosition}" );
Check( station.IsValid() && streamer.SectorOf( station.GameObject ) == haven, "station is in haven" );

var stationId = station.GameObject.Id;
var field = scene.GetAllComponents<SpaceBox.AsteroidField>().FirstOrDefault();
var fieldId = field.GameObject.Id;
var rock = field.RockById( 5 );
var inv = scene.GetAllComponents<SpaceBox.PlayerInventory>().FirstOrDefault();
await GameTask.DelayRealtimeSeconds( 0.2f );
int before = rock.Remaining;
rock.Mine( 5f, inv );
int mined = rock.Remaining;
var rock2 = field.RockById( 6 );
for ( int i = 0; i < 200 && !rock2.IsDepleted; i++ ) { rock2.Mine( 20f, inv ); inv.Remove( SpaceBox.Items.Rock, inv.Count( SpaceBox.Items.Rock ) ); }
Check( mined < before && rock2.IsDepleted, $"mined rock 5 {before}->{mined}, rock 6 depleted {rock2.IsDepleted}" );

// Fly the player far off: Haven should unload after the delay.
var pilot = SpaceBox.PlayerPilot.Local;
var me = pilot.Character;
var home = me.GameObject.Parent;
var homeLocal = me.LocalPosition;
me.GameObject.SetParent( null, true );
me.WorldPosition = new Vector3( 400000, 0, 0 );
scene.Camera.WorldPosition = new Vector3( 400000, 0, 6000 );
var t = RealTime.Now;
while ( streamer.IsLoaded( haven ) && RealTime.Now - t < 20 ) await GameTask.DelayRealtimeSeconds( 0.5f );
Check( !streamer.IsLoaded( haven ), $"haven unloaded after {RealTime.Now - t:0.0} s" );
Check( !station.IsValid() && !scene.Directory.FindByGuid( fieldId ).IsValid(), "station and field gone" );
Check( me.IsValid(), "player kept" );
Check( SpaceBox.AsteroidField.Memory.ContainsKey( fieldId ), $"field remembered {(SpaceBox.AsteroidField.Memory.TryGetValue( fieldId, out var mem ) ? mem.Count : 0)} rocks" );

// Come back.
me.WorldPosition = new Vector3( 0, 0, 0 );
scene.Camera.WorldPosition = new Vector3( 0, 0, 6000 );
t = RealTime.Now;
while ( !streamer.IsLoaded( haven ) && RealTime.Now - t < 5 ) await GameTask.DelayRealtimeSeconds( 0.1f );
await GameTask.DelayRealtimeSeconds( 0.5f );
Check( streamer.IsLoaded( haven ), "haven reloaded" );
var field2 = scene.Directory.FindByGuid( fieldId )?.GetComponent<SpaceBox.AsteroidField>();
Check( field2.IsValid(), "field back with the same id" );
var r5 = field2?.RockById( 5 );
var r6 = field2?.RockById( 6 );
Check( r5 is not null && r5.Remaining == mined, $"rock 5 remaining {r5?.Remaining} (was {mined})" );
Check( r6 is not null && r6.IsDepleted, $"rock 6 still depleted {r6?.IsDepleted}" );
var station2 = scene.GetAllComponents<SpaceBox.Ship>().FirstOrDefault( s => s.IsStatic && s.GameObject.Name == "Haven Station" );
Check( station2.IsValid() && station2.GameObject.Id == stationId, "station back with the same id" );

// Put the player back aboard.
var interior = station2?.GetComponentInChildren<SpaceBox.ShipInterior>();
if ( interior.IsValid() ) { me.GameObject.SetParent( interior.GameObject, false ); me.LocalPosition = homeLocal; }
return (ok ? "PASS " : "FAIL ") + string.Join( " | ", lines );
