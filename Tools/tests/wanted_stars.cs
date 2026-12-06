// Wanted stars: what each crime is worth, per-level timers, cop kills promoting 2 -> 3, ship kills = 3, police
// spotting you restarting the timer, hiding indoors, reinforcements at 2 stars (and their despawn), death wiping it.
// Run in PLAY MODE (offline/host).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var w = pilot?.GetComponent<SpaceBox.Wanted>();
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null || w is null ) return "Need play mode";
void Check( bool ok, string what ) { if ( !ok ) fails.Add( what ); }
string S() => $"{w.Stars}* {w.WantedFor:0}s";
w.Clear();

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await GameTask.DelayRealtimeSeconds( 8f );
var spawner = scene.GetAllComponents<SpaceBox.CivilianSpawner>().First();
var npcs = spawner.Civilians.Where( c => !c.IsDead ).ToList();
var civ = npcs.First( c => c.IsCivilian && !c.IsHomeless );
var bum = npcs.First( c => c.IsHomeless );
var crew = npcs.First( c => c.IsCrew );
var cop = npcs.First( c => c.IsPolice );

// ── Crime values (judged directly, nobody actually dies).
w.ReportCrime( bum.GameObject, true ); w.ReportCrime( crew.GameObject, true );
lines.Add( $"homeless + gang kills: {S()}" ); Check( w.Stars == 0, "homeless/gang kill gave stars" );
w.ReportCrime( civ.GameObject, false );
Check( w.Stars == 0, "hurting a civilian gave stars" );
w.ReportCrime( civ.GameObject, true );
lines.Add( $"civilian kill: {S()}" ); Check( w.Stars == 1 && MathF.Abs( w.WantedFor - 45f ) < 1f, "civilian kill isn't 1* 45s" );
w.WantedFor = 20f; w.ReportCrime( civ.GameObject, true );
Check( w.Stars == 1 && w.WantedFor > 44f, "second civilian kill didn't refresh the timer" );
w.ReportCrime( cop.GameObject, true );
lines.Add( $"cop kill: {S()}" ); Check( w.Stars == 2 && MathF.Abs( w.WantedFor - 90f ) < 1f, "cop kill isn't 2* 90s" );
w.ReportCrime( civ.GameObject, true ); Check( w.Stars == 2, "civilian kill lowered 2*" );
w.ReportCrime( cop.GameObject, true ); w.ReportCrime( cop.GameObject, true );
lines.Add( $"2 more cop kills: {S()}" ); Check( w.Stars == 2, "promoted to 3* too early" );
w.ReportCrime( cop.GameObject, true );
lines.Add( $"3rd cop kill at 2*: {S()}" ); Check( w.Stars == 3 && MathF.Abs( w.WantedFor - 300f ) < 1f, "3 cop kills at 2* isn't 3* 300s" );
w.Clear();
var npcShip = scene.GetAllComponents<SpaceBox.Ship>().FirstOrDefault( s => !s.IsStatic && s != pilot.HomeShip && s.GetComponent<SpaceBox.AIPilot>( true ) is not null );
if ( npcShip is not null )
{
	w.ReportCrime( npcShip.GameObject, true );
	lines.Add( $"ship destroyed ({npcShip.GameObject.Name}): {S()}" ); Check( w.Stars == 3, "ship kill isn't 3*" );
}
else lines.Add( "no NPC ship to test the ship kill" );
w.Clear();

// ── Indoors vs street.
var street = cop.Street;
var house = SpaceBox.StationHouse.In( me.Ship ).First( h => h.Hall == street.Hall && h.Rooms.Count > 0 && h.RoomBoxes.Count > 0 );
var room = house.RoomPoint( 0 );
me.LocalPosition = new Vector3( room.x, room.y, me.LocalPosition.z );
bool inHouse = SpaceBox.StationHouse.IsIndoors( me );
me.LocalPosition = new Vector3( street.MidPoint.x, street.MidPoint.y, me.LocalPosition.z );
bool onRoad = SpaceBox.StationHouse.IsIndoors( me );
lines.Add( $"indoors in house {house.Number}: {inHouse}; on the road: {onRoad}" );
Check( inHouse && !onRoad, "indoors check wrong" );

// ── Spotted: on the road in sight of an officer, the timer restarts.
var hallCops = npcs.Where( c => c.IsPolice ).ToList();
var near = hallCops.OrderBy( c => (c.LocalPosition - me.LocalPosition).WithZ( 0 ).Length ).First();
var np = new Vector2( near.LocalPosition.x, near.LocalPosition.y );
var spot = street.Point( street.AngleOf( np ) + 400f / street.Center, street.Center );
me.LocalPosition = new Vector3( spot.x, spot.y, me.LocalPosition.z );
w.Raise( 1 ); w.WantedFor = 10f;
for ( int i = 0; i < 8; i++ ) { await GameTask.DelayRealtimeSeconds( 0.25f ); me.Health = me.MaxHealth; }
lines.Add( $"1* in sight of {near.GameObject.Name}: {S()}, chasing {near.IsPoliceChasing}" );
Check( w.WantedFor > 40f, "being seen didn't restart the timer" );

// ── Hide indoors: they lose you, and nobody refreshes the timer.
me.LocalPosition = new Vector3( room.x, room.y, me.LocalPosition.z );
for ( int i = 0; i < 16; i++ ) { await GameTask.DelayRealtimeSeconds( 0.25f ); me.Health = me.MaxHealth; }
lines.Add( $"4 s indoors: chasing {hallCops.Count( c => c.IsPoliceChasing )}, {S()}" );
Check( !hallCops.Any( c => c.IsPoliceChasing ), "police still chasing a player indoors" );
Check( w.WantedFor < 42f, "timer refreshed while indoors" );

// ── 2 stars: reinforcements every 12 s, out of view, already after you.
w.ReportCrime( cop.GameObject, true );
for ( int i = 0; i < 28; i++ ) { await GameTask.DelayRealtimeSeconds( 0.5f ); me.Health = me.MaxHealth; w.WantedFor = 90f; }
var backup = SpaceBox.CivilianSpawner.ReinforcementsFor( pilot );
float closest = backup.Count > 0 ? backup.Min( c => (c.WorldPosition - me.WorldPosition).WithZ( 0 ).Length ) : 0f;
lines.Add( $"14 s at 2* indoors: {backup.Count} backup, nearest {closest:0} away, chasing {backup.Count( c => c.IsPoliceChasing )}" );
Check( backup.Count == 1, $"{backup.Count} backup after 14 s, want 1" );

// Out on the road: backup comes straight for you.
me.LocalPosition = new Vector3( street.MidPoint.x, street.MidPoint.y, me.LocalPosition.z );
for ( int i = 0; i < 12; i++ ) { await GameTask.DelayRealtimeSeconds( 0.5f ); me.Health = me.MaxHealth; }
backup = SpaceBox.CivilianSpawner.ReinforcementsFor( pilot );
var dists = backup.Select( c => (c.WorldPosition - me.WorldPosition).WithZ( 0 ).Length ).ToList();
lines.Add( $"6 s on the road: {backup.Count} backup, chasing {backup.Count( c => c.IsPoliceChasing )}, distances {string.Join( ", ", dists.Select( d => d.ToString( "0" ) ) )}" );
Check( backup.Count >= 1 && backup.All( c => c.IsPoliceChasing ), "backup not chasing on the road" );

// ── Death wipes it; backup goes a minute later.
me.LocalPosition = new Vector3( room.x, room.y, me.LocalPosition.z );
pilot.Die( shipLost: false );
lines.Add( $"after death: {S()}" ); Check( w.Stars == 0, "death didn't clear wanted" );
await GameTask.DelayRealtimeSeconds( 1f );
int left = SpaceBox.CivilianSpawner.ReinforcementsFor( pilot ).Count;
typeof( SpaceBox.Wanted ).GetProperty( "SinceClean" ).SetValue( w, (RealTimeSince)61f );
await GameTask.DelayRealtimeSeconds( 1.5f );
int after = SpaceBox.CivilianSpawner.ReinforcementsFor( pilot ).Count;
lines.Add( $"backup: {left} right after, {after} once clean for 61 s" );
Check( after == 0, "backup didn't despawn" );

return (fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails )) + "\n" + string.Join( "\n", lines );
