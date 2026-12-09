// Footsteps: every walking character plays a random LowMetal footstep as each foot lands (citizen animgraph event).
// PLAY MODE. Watches the slum NPCs for 4s and counts steps for the ones walking vs standing.
// Expect: sound loaded, moving NPCs ~2-3 steps/s each, standing NPCs 0. (Player uses the same code path.)
// Only characters this machine draws count: off-screen bodies are culled (CharacterCulling) and fire no animation events.
var pilot = SpaceBox.PlayerPilot.Local;
var me = pilot?.Character;
if ( me is null ) return "Need play mode";
if ( !me.IsOnFoot ) pilot.LeaveHelm();
pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await GameTask.DelayRealtimeSeconds( 1f );

var chars = SpaceBox.CharacterBase.All.Where( c => c.IsValid() && c != me ).ToList();
var before = chars.ToDictionary( c => c, c => c.FootstepCount );
var movingFrames = chars.ToDictionary( c => c, c => 0 );
int frames = 0;
var t = new RealTimeSince(); t = 0;
while ( t < 8f )
{
	foreach ( var c in chars ) if ( c.IsValid() && !c.BodyCulled && c.WorldVelocity.WithZ( 0 ).Length > 20f ) movingFrames[c]++;
	frames++;
	await GameTask.Yield();
}
var moving = chars.Where( c => c.IsValid() && movingFrames[c] > frames * 0.6f ).ToList();
var still = chars.Where( c => c.IsValid() && movingFrames[c] == 0 ).ToList();
var r = new System.Collections.Generic.Dictionary<string, object>
{
	["sound loaded"] = ResourceLibrary.Get<SoundEvent>( "sounds/footsteps/footstep.sound" ) is not null,
	["npcs"] = chars.Count,
	["moving npcs"] = moving.Count,
	["moving npc steps/s each"] = moving.Count == 0 ? 0 : moving.Sum( c => c.FootstepCount - before[c] ) / (8f * moving.Count),
	["still npcs"] = still.Count,
	["still npc steps"] = still.Sum( c => c.FootstepCount - before[c] ),
};
return System.Text.Json.JsonSerializer.Serialize( r );
