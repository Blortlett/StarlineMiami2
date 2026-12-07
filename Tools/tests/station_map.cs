// Station map (M). PLAY MODE (Station start, offline), a few seconds after play_start.
// Expect:
//  - on foot aboard the station: the map opens, takes the keyboard (Typing) and blocks aiming (MenuOpen);
//  - the map panel is up in the HUD and the wheel (sent to its viewport) zooms it;
//  - a waypoint shows the HUD arrow once the map closes, and walking onto it clears it;
//  - the map closes as soon as you're not on the station.
var scene = Game.ActiveScene;
var me = SpaceBox.PlayerCharacter.Local;
if ( me is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
async Task Settle( float s ) => await GameTask.DelayRealtimeSeconds( s );
var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance;

r["on station"] = me.OnStation;
me.MapOpen = true;
await Settle( 0.5f );
r["open"] = me.MapOpen;
r["typing / menu"] = $"{me.Typing} / {me.MenuOpen}";

var hud = scene.GetAllComponents<SpaceBox.PlayerHud>().First();
var mapType = typeof( SpaceBox.StationMap );
var map = hud.Panel.Descendants.FirstOrDefault( p => p.GetType() == mapType );
r["map panel"] = map is not null;
if ( map is not null )
{
	var zoom = mapType.GetField( "_zoom", flags );
	zoom.SetValue( null, 0.06f );
	var view = (SpaceBox.StationMapView)mapType.GetField( "View", flags ).GetValue( map );
	view.OnMouseWheel( new Vector2( 0, -1 ) );
	r["wheel up zooms in"] = (float)zoom.GetValue( null ) > 0.06f;
	view.OnMouseWheel( new Vector2( 0, 1 ) );
	r["wheel down zooms back"] = MathF.Abs( (float)zoom.GetValue( null ) - 0.06f ) < 0.001f;
}

var here = new Vector2( me.LocalPosition.x, me.LocalPosition.y );
SpaceBox.NavDestination.Set( me.Interior, here + new Vector2( 600, 0 ) );
me.MapOpen = false;
await Settle( 0.3f );
var markers = hud.GetType().GetField( "NavMarker", flags )?.GetValue( hud );
r["hud nav marker"] = markers is not null;

me.LocalPosition = new Vector3( here.x + 590, here.y, me.LocalPosition.z );
await Settle( 0.3f );
r["arrived clears waypoint"] = !SpaceBox.NavDestination.IsSet;
me.LocalPosition = new Vector3( here.x, here.y, me.LocalPosition.z );
return r;
