// Warzone gangs (Ring NE / Ring SW): 4 squads of 3-5 per hall roaming the whole road (leader with a rifle). They shoot a
// player on sight, never hurt another squad's members, and each drops its weapon, $60-80 and drugs. Killing one is no
// crime. Run in PLAY MODE (offline or as host).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var wanted = pilot?.GetComponent<SpaceBox.Wanted>();
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null ) return "Need play mode";
wanted?.Clear();

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.WarzoneNE );
await GameTask.DelayRealtimeSeconds( 8f );
var spawner = scene.GetAllComponents<SpaceBox.CivilianSpawner>().First();
var gang = spawner.Civilians.Where( c => c.IsWarGang && !c.IsDead && c.Street?.Hall == "Ring NE" ).ToList();
var squads = gang.GroupBy( c => c.Squad ).ToList();
lines.Add( $"Ring NE: {gang.Count} gang in {squads.Count} squads: " + string.Join( ", ", squads.Select( g => $"{g.Count()} [{string.Join( "/", g.Select( m => m.Weapon?.DisplayName ) )}]" ) ) );
if ( squads.Count != 4 ) fails.Add( $"{squads.Count} squads, want 4" );
if ( squads.Any( g => g.Count() < 3 || g.Count() > 5 ) ) fails.Add( "squad size outside 3-5" );
if ( squads.Any( g => g.Key.Leader?.Weapon != SpaceBox.Items.RustyRifle ) ) fails.Add( "a leader without the rifle" );
var street = gang.First().Street;
Vector2 P2( SpaceBox.NpcCharacter c ) => new Vector2( c.LocalPosition.x, c.LocalPosition.y );
var spread = squads.Select( g => street.AngleOf( P2( g.Key.Leader ) ) ).OrderBy( a => a ).ToList();
lines.Add( $"road {street.Lo:0.000}..{street.Hi:0.000}, squads at " + string.Join( ", ", spread.Select( a => a.ToString( "0.000" ) ) ) );

// Patrol: stand out of everyone's sight (far off the hall) and watch the leaders: none should be fighting.
// (We can't stand in the hall unseen, so check from the start they're not yet fighting each other.)
if ( gang.Any( c => c.IsWarFighting ) && gang.All( c => (c.LocalPosition - me.LocalPosition).WithZ( 0 ).Length > 1500f ) ) fails.Add( "fighting with no player near" );

// Squads don't hurt each other.
var a1 = squads[0].First(); var b1 = squads[1].First();
float hp = b1.Health;
b1.ApplyDamage( 10f, a1.GameObject );
lines.Add( $"other squad's hit: {hp:0} -> {b1.Health:0}" );
if ( b1.Health < hp ) fails.Add( "squads hurt each other" );

// On sight: stand on the road just ahead of a squad leader.
var sq = squads[0].Key;
var lead = sq.Leader;
var lp = P2( lead );
var spot = street.Point( street.AngleOf( lp ) + 400f / street.Center, lp.Length );
me.LocalPosition = new Vector3( spot.x, spot.y, me.LocalPosition.z );
float myHp0 = me.Health;
await GameTask.DelayRealtimeSeconds( 3f );
lines.Add( $"in view of {sq.Name}: fighting {sq.Target == me}, squad engaged {squads[0].Count( m => m.IsWarFighting )}/{squads[0].Count()}, other squads fighting {squads.Skip( 1 ).Count( g => g.Key.Target is not null )}, my health {myHp0:0} -> {me.Health:0}" );
if ( sq.Target != me ) fails.Add( "squad didn't go for a player in sight" );
if ( me.Health >= myHp0 ) fails.Add( "nobody shot the player" );
me.Health = me.MaxHealth;

// Kill one: drops + no crime.
var victim = squads[0].First( m => !m.IsDead );
var vp = victim.WorldPosition;
var before = scene.GetAllComponents<SpaceBox.Pickup>().ToHashSet();
var w = victim.Weapon;
victim.ApplyDamage( 1000f, me.GameObject );
await GameTask.DelayRealtimeSeconds( 0.5f );
var dropped = scene.GetAllComponents<SpaceBox.Pickup>().Where( p => !before.Contains( p ) && (p.WorldPosition - vp).WithZ( 0 ).Length < 200f ).ToList();
lines.Add( "dropped: " + string.Join( ", ", dropped.Select( p => $"{p.Item?.DisplayName} x{p.Count}" ) ) + $"; stars {wanted?.Stars}" );
var cash = dropped.FirstOrDefault( p => p.Item == SpaceBox.Items.Cash );
if ( cash is null || cash.Count < 60 || cash.Count > 80 ) fails.Add( "cash not 60-80" );
if ( !dropped.Any( p => p.Item == w ) ) fails.Add( "weapon not dropped" );
if ( !dropped.Any( p => p.Item?.Kind == SpaceBox.ItemKind.Drug ) ) fails.Add( "no drugs dropped" );
if ( (wanted?.Stars ?? 0) > 0 ) fails.Add( "killing a warzone gang member was a crime" );

me.Health = me.MaxHealth;
pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Hub );
return string.Join( "\n", lines ) + "\n" + (fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ));
