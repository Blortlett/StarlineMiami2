// Pirate station people: every hallway house holds 1-2 pirates OR 1-2 scientists (houses split evenly), the lab is ~75%
// scientists and the rest pirates. Pirates patrol, carry rusty guns and fight a player they see; scientists work, ignore a
// player walking near, and run (then cower) at a gunshot. Run in PLAY MODE (offline/host) from scenes/space.scene.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null ) return "Need play mode";
if ( !pilot.AdminTeleportPirates() ) return "FAIL: admin teleport to the pirate station";
await GameTask.DelayRealtimeSeconds( 6f );

var spawner = scene.GetAllComponents<SpaceBox.PirateStationSpawner>().FirstOrDefault();
if ( spawner is null ) return "FAIL: no PirateStationSpawner";
var all = spawner.Spawned.Where( n => n.IsValid() ).ToList();
var ship = me.Ship;
var zones = SpaceBox.PatrolZone.In( ship ).ToList();
var houses = zones.Where( z => z.Kind == "house" ).ToList();
var lab = zones.First( z => z.IsLab );
int pirateHouses = 0, sciHouses = 0;
foreach ( var h in houses )
{
	var people = all.Where( n => n.Zone == h ).ToList();
	bool p = people.Any( n => n.IsPirate ), s = people.Any( n => n.IsScientist );
	if ( p && s ) fails.Add( $"{h.GameObject.Name}: mixed" );
	if ( people.Count is < 1 or > 2 ) fails.Add( $"{h.GameObject.Name}: {people.Count} people" );
	if ( p ) pirateHouses++; else if ( s ) sciHouses++;
}
lines.Add( $"{houses.Count} houses: {pirateHouses} pirate, {sciHouses} scientist" );
if ( Math.Abs( pirateHouses - sciHouses ) > 1 ) fails.Add( "houses not split evenly" );
var inLab = all.Where( n => n.Zone == lab ).ToList();
int labSci = inLab.Count( n => n.IsScientist );
lines.Add( $"lab ({lab.RoomCount} rooms): {inLab.Count} people, {labSci} scientists ({100f * labSci / Math.Max( 1, inLab.Count ):0}%)" );
if ( MathF.Abs( (float)labSci / inLab.Count - 0.75f ) > 0.06f ) fails.Add( "lab isn't ~75% scientists" );
var guns = all.Where( n => n.IsPirate ).GroupBy( n => n.Weapon?.DisplayName ).Select( g => $"{g.Key} x{g.Count()}" );
lines.Add( "pirate guns: " + string.Join( ", ", guns ) );
if ( all.Any( n => n.IsPirate && !(n.Weapon?.DisplayName?.StartsWith( "Rusty" ) ?? false) ) ) fails.Add( "a pirate without a rusty gun" );
if ( all.Any( n => n.IsScientist && n.Weapon is not null ) ) fails.Add( "an armed scientist" );
foreach ( var ws in zones.Where( z => z.Kind == "workshop" ) )
{
	var people = all.Where( n => n.Zone == ws ).ToList();
	lines.Add( $"{ws.GameObject.Name} ({ws.RoomCount} rooms): {people.Count} pirates, {people.Count( n => n.IsScientist )} scientists" );
	if ( people.Count == 0 || people.Any( n => !n.IsPirate ) ) fails.Add( $"{ws.GameObject.Name}: want pirates only" );
}
var ruins = zones.First( z => z.IsOpen );
var rp = all.Where( n => n.Zone == ruins ).ToList();
float minGap = float.MaxValue;
for ( int i = 0; i < rp.Count; i++ ) for ( int j = i + 1; j < rp.Count; j++ ) minGap = MathF.Min( minGap, (rp[i].PiratePost.Value - rp[j].PiratePost.Value).Length );
lines.Add( $"ruins: {rp.Count} pirates ({ruins.Spots( 0 ).Count} spots), closest posts {minGap:0} apart" );
if ( rp.Count != 5 || rp.Any( n => !n.IsPirate ) ) fails.Add( "ruins: want 5 pirates" );
if ( minGap < 900f ) fails.Add( "ruins pirates too bunched" );
var spots = Enumerable.Range( 0, lab.RoomCount ).Select( r => lab.Spots( r ) ).ToList();
lines.Add( $"lab spots per room [{string.Join( " ", spots.Select( s => s.Count ) )}], work spots {spots.Sum( s => s.Count( x => x.Facing is not null ) )}" );
foreach ( var h in houses ) for ( int r = 0; r < h.RoomCount; r++ ) if ( h.Spots( r ).Count < 2 ) lines.Add( $"  {h.GameObject.Name} room {r}: {h.Spots( r ).Count} spot(s)" );

// Routes: every leg of a walk between spots of neighbouring rooms should be a straight, clear line.
var it = ship.GetComponentInChildren<SpaceBox.ShipInterior>();
int legs = 0, blocked = 0;
var byKind = new System.Collections.Generic.Dictionary<string, (int legs, int blocked)>();
foreach ( var z in zones.Where( z => !z.IsOpen ) )    // open ground: pirates only walk to spots they can see
	for ( int r = 0; r < z.RoomCount; r++ )
		foreach ( var n in z.Neighbours( r ).Append( r ) )
			foreach ( var s0 in z.Spots( r ).Take( 3 ) )
				foreach ( var s1 in z.Spots( n ).Take( 3 ) )
				{
					var route = z.Route( r, n, s0.At, s1.At );
					var prev = s0.At;
					foreach ( var w in route )
					{
						bool hit = it.ClipSegment( prev, w ).Hit;
						legs++; if ( hit ) blocked++; prev = w;
						byKind.TryGetValue( z.Kind, out var e ); byKind[z.Kind] = (e.legs + 1, e.blocked + (hit ? 1 : 0));
					}
				}
lines.Add( $"route legs {legs}, blocked {blocked} ({100f * blocked / Math.Max( 1, legs ):0.0}%): " + string.Join( ", ", byKind.Select( k => $"{k.Key} {k.Value.blocked}/{k.Value.legs}" ) ) );
if ( blocked > legs * 0.03f ) fails.Add( "too many blocked route legs" );

// Stand next to a lab scientist for 12 s with the pirates blind and deaf (no shots): scientists don't run from a player.
var pirates = all.Where( n => n.IsPirate ).ToList();
foreach ( var p in pirates ) { p.SightRange = 0f; p.PirateHearing = 0f; }
float Keep() { me.Health = me.MaxHealth; return 0; }
Vector2 P( SpaceBox.CharacterBase c ) => new( c.LocalPosition.x, c.LocalPosition.y );
var labSciList = inLab.Where( n => n.IsScientist ).ToList();
var target = labSciList[0];
var tp = P( target );
me.LocalPosition = new Vector3( tp.x + 60f, tp.y, me.LocalPosition.z );
var start = all.ToDictionary( n => n, P );
for ( int i = 0; i < 24; i++ ) { Keep(); await GameTask.DelayRealtimeSeconds( 0.5f ); }
var near = all.Where( n => n.IsValid() && (P( n ) - P( me )).Length < 5000f ).ToList();
int moved = near.Count( n => (P( n ) - start[n]).Length > 80f );
lines.Add( $"12 s in the lab: {moved}/{near.Count} nearby moved; scared {all.Count( n => n.IsScientistScared )}; pirates fighting {all.Count( n => n.IsPirateFighting )}" );
if ( moved == 0 ) fails.Add( "nobody walks about" );
if ( all.Any( n => n.IsScientistScared ) ) fails.Add( "a scientist ran from a player just walking about" );

// The ruins pirates walk about their patch (stand among them, still blind).
var rmid = ruins.RoomMiddle( 0 );
me.LocalPosition = new Vector3( rmid.x, rmid.y, me.LocalPosition.z );
var rstart = rp.ToDictionary( n => n, P );
float maxOff = 0f;
for ( int i = 0; i < 30; i++ ) { Keep(); await GameTask.DelayRealtimeSeconds( 0.5f ); foreach ( var n in rp ) maxOff = MathF.Max( maxOff, (P( n ) - n.PiratePost.Value).Length ); }
lines.Add( $"ruins 15 s: {rp.Count( n => (P( n ) - rstart[n]).Length > 80f )}/{rp.Count} moved, furthest from its post {maxOff:0}" );
if ( rp.All( n => (P( n ) - rstart[n]).Length < 80f ) ) fails.Add( "ruins pirates don't move" );
if ( maxOff > 800f ) fails.Add( "a ruins pirate wandered off its patch" );
me.LocalPosition = new Vector3( tp.x + 60f, tp.y, me.LocalPosition.z );
foreach ( var p in pirates.Where( p => p.IsValid() ) ) { p.SightRange = 1100f; p.PirateHearing = 900f; }
// A gunshot where we stand: scientists in earshot run to the far side of their zone and cower; pirates in earshot come.
var shot = P( me );
SpaceBox.NpcCharacter.HeardGunshot( me, ship, me.LocalPosition );
var earshot = all.Where( n => n.IsValid() && n.IsScientist && (P( n ) - shot).Length < n.ScientistHearing ).ToList();
var dist0 = earshot.ToDictionary( n => n, n => (P( n ) - shot).Length );
lines.Add( $"gunshot: {earshot.Count} scientists in earshot, scared {earshot.Count( n => n.IsScientistScared )}; pirates fighting {all.Count( n => n.IsValid() && n.IsPirateFighting )}" );
if ( earshot.Count == 0 || earshot.Any( n => !n.IsScientistScared ) ) fails.Add( "scientists in earshot didn't get scared" );
for ( int i = 0; i < 20; i++ ) { Keep(); await GameTask.DelayRealtimeSeconds( 0.5f ); }
var further = earshot.Count( n => n.IsValid() && (P( n ) - shot).Length > dist0[n] + 150f );
lines.Add( $"10 s later: {further}/{earshot.Count} further from the shot, crouched {earshot.Count( n => n.IsValid() && n.Crouching )}" );
if ( further < earshot.Count / 2 ) fails.Add( "scientists didn't run away" );
me.Health = me.MaxHealth;

return string.Join( "\n", lines ) + "\n" + (fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ));
