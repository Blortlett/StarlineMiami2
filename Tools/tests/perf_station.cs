// Frame time on foot at a few spots in the station (play mode, the local player). Run before and after streaming changes.
// For each spot: admin-teleport there, settle, then average the frame time (CPU) and GPU frame time over ~3 s.
var scene = Game.ActiveScene;
var pilot = scene.GetAllComponents<SpaceBox.PlayerPilot>().First( p => !p.IsProxy );
var station = scene.GetAllComponents<SpaceBox.Ship>().First( s => s.IsStatic );
var it = station.GetComponentInChildren<SpaceBox.ShipInterior>();
var lines = new System.Collections.Generic.List<string>();
int Count<T>() where T : Component => scene.GetAllComponents<T>().Count( c => c.Active );
lines.Add( $"objects {scene.GetAllObjects( true ).Count()}, active renderers {Count<ModelRenderer>()}, lights {Count<PointLight>()}, walls {it.Walls.Count}, npcs {scene.GetAllComponents<SpaceBox.NpcCharacter>().Count()}" );
foreach ( var spot in new[] { SpaceBox.PlayerPilot.AdminSpot.Hub, SpaceBox.PlayerPilot.AdminSpot.Dock, SpaceBox.PlayerPilot.AdminSpot.Housing, SpaceBox.PlayerPilot.AdminSpot.Slums, SpaceBox.PlayerPilot.AdminSpot.WarzoneNE } )
{
	pilot.AdminTeleport( spot );
	await GameTask.DelayRealtimeSeconds( 2f );
	double cpu = 0, gpu = 0, worst = 0; int n = 0; float last = Time.Now;
	var sw = System.Diagnostics.Stopwatch.StartNew();
	while ( sw.Elapsed.TotalSeconds < 3 )
	{
		await GameTask.Yield();
		if ( Time.Now == last ) continue;      // same frame
		last = Time.Now;
		var ft = Sandbox.Diagnostics.PerformanceStats.FrameTime * 1000;   // seconds -> ms
		cpu += ft; gpu += Sandbox.Diagnostics.PerformanceStats.GpuFrametime; worst = Math.Max( worst, ft ); n++;
	}
	var loaded = it.Sections.Where( s => s.IsLoaded ).Select( s => s.GameObject.Name.Replace( "Section ", "" ) ).ToList();
	lines.Add( $"{spot}: {n / sw.Elapsed.TotalSeconds:0} fps, frame {cpu / n:0.0} ms (worst {worst:0.0}), gpu {gpu / n:0.0} ms; renderers {Count<ModelRenderer>()}, npcs {scene.GetAllComponents<SpaceBox.NpcCharacter>().Count()}; loaded {loaded.Count}: {string.Join( ", ", loaded )}" );
}
// Wall collision cost: one ResolveCircle at the slum road, averaged.
var p0 = new Vector2( 10000, -10000 );
var t = System.Diagnostics.Stopwatch.StartNew();
for ( int i = 0; i < 200; i++ ) it.ResolveCircle( p0, 16 );
lines.Add( $"ResolveCircle {t.Elapsed.TotalMilliseconds / 200 * 1000:0} us each" );
var res = string.Join( "\n", lines );
Log.Info( res ); return res;
