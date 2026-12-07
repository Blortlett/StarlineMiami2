// Slum street radios (Code/Interior/Radio.cs): 10 in Ring SE, spread down the main road on alternating kerbs, all 4 songs
// used. Walking up to one plays its song (loud next to it, silent past its Range), bounces its model and shows its waves;
// walking away stops it. PLAY MODE (offline or as host). Teleports the local player; returns a JSON summary.
// Expect: count 10, tracks 4, near: playing, Level 1, Waves 1, body scale moving; mid: Level between 0 and 1; far: not playing.
var pilot = SpaceBox.PlayerPilot.Local;
var me = pilot?.Character;
if ( me is null ) return "Need play mode";
if ( !me.IsOnFoot ) pilot.LeaveHelm();
var r = new System.Collections.Generic.Dictionary<string, object>();
var fails = new System.Collections.Generic.List<string>();

var radios = SpaceBox.Radio.All( Game.ActiveScene ).OrderBy( x => x.GameObject.Name ).ToList();
r["count"] = radios.Count;
r["tracks"] = radios.Select( x => x.Track ).Distinct().Count();
if ( radios.Count != 10 ) fails.Add( "not 10 radios" );
// Even spread: angle round the station of each, sorted, and the gaps between them.
var angles = radios.Select( x => MathF.Atan2( x.LocalPosition.y, x.LocalPosition.x ).RadianToDegree() ).OrderBy( a => a ).ToList();
var gaps = angles.Zip( angles.Skip( 1 ), ( a, b ) => b - a ).ToList();
r["gaps (deg)"] = string.Join( ", ", gaps.Select( g => g.ToString( "0.0" ) ) );

var radio = radios[radios.Count / 2];
var body = radio.GameObject.Children.First( c => c.Name == "Body" );
var dir = (radio.LocalPosition.WithZ( 0 ).Normal);     // out from the station centre
var side = radio.LocalPosition.WithZ( 0 ).Length < 15200f ? 1f : -1f;   // towards the road

async Task<object> At( string label, float dist )
{
	var p = radio.LocalPosition + dir * side * dist;
	me.LocalPosition = new Vector3( p.x, p.y, me.LocalPosition.z );
	await GameTask.DelayRealtimeSeconds( 1.0f );
	var scales = new System.Collections.Generic.List<float>();
	for ( int i = 0; i < 10; i++ ) { scales.Add( body.LocalScale.z ); await GameTask.DelayRealtimeSeconds( 0.05f ); }
	return new { radio.IsPlaying, Level = MathF.Round( radio.Level, 2 ), Waves = MathF.Round( radio.Waves, 2 ), Time = MathF.Round( radio.SongTime, 1 ), Bounce = MathF.Round( scales.Max() - scales.Min(), 3 ) };
}

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
r["near"] = await At( "near", 90f );
r["mid"] = await At( "mid", radio.Range * 0.6f );
r["far"] = await At( "far", radio.Range + 300f );
r["very far"] = await At( "very far", radio.ShowWithin + 300f );
r["back near"] = await At( "near", 90f );
r["fails"] = fails;
return System.Text.Json.JsonSerializer.Serialize( r );
