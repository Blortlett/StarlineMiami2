// Flood fill the slum hall (Ring SE, -71..-19 degrees) on a 50-unit grid from the road: every free cell should be
// reachable (no sealed rooms); also re-walk dock to dock along the road.
var scene = Game.ActiveScene;
var station = scene.GetAllComponents<SpaceBox.Ship>().First( s => s.IsStatic );
var it = station.GetComponentInChildren<SpaceBox.ShipInterior>();
it.Rebuild();
Vector2 P( float deg, float r ) => new Vector2( MathF.Cos( deg * MathF.PI / 180 ) * r, MathF.Sin( deg * MathF.PI / 180 ) * r );
const float step = 50f;
var free = new System.Collections.Generic.Dictionary<(int, int), bool>();
bool InHall( Vector2 p ) { var r = p.Length; var a = MathF.Atan2( p.y, p.x ) * 180 / MathF.PI; return r > 14030 && r < 16370 && a > -71 && a < -19; }
bool Free( (int, int) c )
{
	if ( free.TryGetValue( c, out var f ) ) return f;
	var p = new Vector2( c.Item1 * step, c.Item2 * step );
	f = InHall( p ) && (it.ResolveCircle( p, 16 ) - p).Length < 0.5f;
	free[c] = f; return f;
}
var start = P( -45, 15200 );
var s0 = ((int)MathF.Round( start.x / step ), (int)MathF.Round( start.y / step ));
var seen = new System.Collections.Generic.HashSet<(int, int)> { s0 };
var q = new System.Collections.Generic.Queue<(int, int)>(); q.Enqueue( s0 );
while ( q.Count > 0 )
{
	var c = q.Dequeue();
	foreach ( var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) } )
	{
		var n = (c.Item1 + dx, c.Item2 + dy);
		if ( seen.Contains( n ) || !Free( n ) ) continue;
		if ( it.ClipSegment( new Vector2( c.Item1 * step, c.Item2 * step ), new Vector2( n.Item1 * step, n.Item2 * step ) ).Hit ) continue;
		seen.Add( n ); q.Enqueue( n );
	}
}
// Every free cell in the hall's box.
int total = 0, sealedCells = 0; var sealedAt = new System.Collections.Generic.List<string>();
for ( int x = 0; x <= (int)(16450 / step) + 1; x++ )
	for ( int y = -(int)(16450 / step) - 1; y <= 0; y++ )
	{
		if ( !Free( (x, y) ) ) continue;
		total++;
		if ( !seen.Contains( (x, y) ) ) { sealedCells++; if ( sealedAt.Count < 6 ) { var p = new Vector2( x * step, y * step ); sealedAt.Add( $"r{p.Length:0} a{MathF.Atan2( p.y, p.x ) * 180 / MathF.PI:0.0}" ); } }
	}
int roadBlocked = 0; Vector2 prev = P( -90, 14700 );
for ( float a = -88; a <= -2; a += 2 ) { var p = P( a, 15200 ); if ( it.ClipSegment( prev, p ).Hit ) roadBlocked++; prev = p; }
if ( it.ClipSegment( prev, P( 0, 14700 ) ).Hit ) roadBlocked++;
// Every room centre of every slum house should be reachable (a pocket behind furniture is fine, a cut-off room isn't).
var cutOff = new System.Collections.Generic.List<string>();
foreach ( var h in scene.GetAllComponents<SpaceBox.StationHouse>().Where( h => h.Hall == "Ring SE" ) )
	for ( int i = 0; i < h.Rooms.Count; i++ )
	{
		var rc = new Vector2( h.Rooms[i].x, h.Rooms[i].y );
		bool ok = false;
		for ( int dx = -2; dx <= 2 && !ok; dx++ ) for ( int dy = -2; dy <= 2 && !ok; dy++ )
			ok = seen.Contains( ((int)MathF.Round( rc.x / step ) + dx, (int)MathF.Round( rc.y / step ) + dy) );
		if ( !ok ) cutOff.Add( $"H{h.Number}R{i}" );
	}
var res = $"rooms cut off {cutOff.Count} {string.Join( " ", cutOff )}; walls {it.Walls.Count}; free cells {total}, reached {seen.Count}, sealed {sealedCells} {string.Join( ", ", sealedAt )}; road dock->dock blocked {roadBlocked}";
Log.Info( res ); return res;
