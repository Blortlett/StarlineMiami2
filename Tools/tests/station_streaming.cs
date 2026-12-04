// World streaming on the trade station (play mode, offline): which sections are loaded where you stand, that halls fill
// with civilians only while you're near and empty after, and that with nobody near the station nothing is loaded at all.
// Shortens the streamer's idle time so it runs in under a minute.
var scene = Game.ActiveScene;
var pilot = scene.GetAllComponents<SpaceBox.PlayerPilot>().First( p => !p.IsProxy );
var me = SpaceBox.PlayerCharacter.Local;
var station = scene.GetAllComponents<SpaceBox.Ship>().First( s => s.IsStatic );
var it = station.GetComponentInChildren<SpaceBox.ShipInterior>();
var streamer = it.GetComponent<SpaceBox.SectionStreamer>();
var spawner = scene.GetAllComponents<SpaceBox.CivilianSpawner>().First();
streamer.IdleTime = 3f;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
string Loaded() => string.Join( ",", it.Sections.Where( s => s.IsLoaded ).Select( s => s.GameObject.Name.Replace( "Section ", "" ) ) );
string Civs() => string.Join( ",", spawner.Civilians.GroupBy( c => c.Street?.Hall ?? "?" ).Select( g => $"{g.Key}:{g.Count()}" ) );
void Check( bool ok, string what ) { if ( !ok ) fails.Add( what ); }

async Task Settle( float s ) => await GameTask.DelayRealtimeSeconds( s );

// Hub: only the hub (and maybe the start of a spoke), no ring sections, and no civilians once the halls go idle.
pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Hub );
await Settle( 8f );
lines.Add( $"hub: loaded [{Loaded()}] civs [{Civs()}]" );
Check( it.Sections.First( s => s.GameObject.Name == "Section Hub" ).IsLoaded, "hub not loaded at the hub" );
Check( !it.Sections.Any( s => s.IsLoaded && !string.IsNullOrEmpty( s.Hall ) ), "ring sections loaded at the hub" );
Check( spawner.Civilians.Count == 0, "civilians alive with everyone in the hub" );

// Slums: Ring SE sections drawn, Ring SE populated, nothing from the other halls.
pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await Settle( 6f );
lines.Add( $"slums: loaded [{Loaded()}] civs [{Civs()}]" );
Check( it.Sections.Where( s => s.IsLoaded ).All( s => s.Hall == "Ring SE" ), "non-slum sections loaded in the slums" );
Check( spawner.Civilians.Count > 0 && spawner.Civilians.All( c => c.Street?.Hall == "Ring SE" ), "slums not (only) populated" );
var hubDrop = it.Sections.First( s => s.GameObject.Name == "Section Hub" ).IsLoaded;
Check( !hubDrop, "hub still loaded in the slums" );

// Walls work with nothing drawn: a circle on the hub wall at 0 degrees ("Hub Wall 0 A") is pushed out while the hub is unloaded.
var probe = it.ResolveCircle( new Vector2( 2462, 912 ), 16 );
Check( (probe - new Vector2( 2462, 912 )).Length > 1f, "hub wall didn't push while the hub isn't loaded" );

// Nobody near the station: float the player far off (still counted as aboard, so the view test runs and finds nothing).
var back = me.WorldPosition;
me.GameObject.SetParent( null, true );
me.WorldPosition = station.WorldPosition + new Vector3( 300000, 0, 0 );
await Settle( 9f );
lines.Add( $"far away: loaded [{Loaded()}] civs [{Civs()}] active {streamer.AnyActive}" );
Check( !it.Sections.Any( s => s.IsLoaded ), "sections loaded with nobody near" );
Check( spawner.Civilians.Count == 0, "civilians alive with nobody near" );
Check( !streamer.AnyActive, "station active with nobody near" );

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Hub );
await Settle( 2f );
lines.Add( $"back at the hub: loaded [{Loaded()}]" );
streamer.IdleTime = 20f;

var res = (fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails )) + "\n" + string.Join( "\n", lines );
Log.Info( res ); return res;
