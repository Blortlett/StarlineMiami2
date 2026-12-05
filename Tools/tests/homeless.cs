// Homeless squatters in the Ring SE slums: no ordinary civilian lives in a ruin (any hall); every SE ruin has 2-3 homeless,
// unarmed while calm; walking into the house sets one off (chance forced to 1 here), it draws the bat, chases and swings;
// past its ~15 m leash it puts the bat away and walks home; hurt, it never flees; killed, it drops $10 cash that goes
// into credits when walked over. Run in PLAY MODE (offline or as host).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var inv = SpaceBox.PlayerInventory.Local;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null ) return "Need play mode";

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await GameTask.DelayRealtimeSeconds( 8f );     // hall activates, spawner fills it a few a frame
var station = me.Ship;
var spawner = scene.GetAllComponents<SpaceBox.CivilianSpawner>().First();
var civs = spawner.Civilians.Where( c => c.Ship == station ).ToList();
var homeless = civs.Where( c => c.IsHomeless ).ToList();
var se = SpaceBox.StationHouse.In( station ).Where( h => h.Hall == "Ring SE" ).ToList();
var ruins = se.Where( SpaceBox.CivilianSpawner.IsRuin ).ToList();
lines.Add( $"SE: {se.Count} houses, {ruins.Count} ruins; {civs.Count} civilians awake-or-not, {homeless.Count} homeless" );

// Nobody ordinary at home in a ruin; homeless only in ruins, 2-3 each.
var badHome = civs.Where( c => !c.IsHomeless && c.HomeHouse.IsValid() && SpaceBox.CivilianSpawner.IsRuin( c.HomeHouse ) ).ToList();
if ( badHome.Count > 0 ) fails.Add( $"{badHome.Count} ordinary civilians living in ruins" );
foreach ( var h in ruins.Where( h => !h.Occupied ) )
{
	int n = homeless.Count( c => c.HomeHouse == h );
	if ( n < 2 || n > 3 ) fails.Add( $"{h.DisplayName} has {n} homeless" );
}
if ( homeless.Any( c => c.HomeHouse.IsValid() && !SpaceBox.CivilianSpawner.IsRuin( c.HomeHouse ) ) ) fails.Add( "homeless outside a ruin" );
if ( homeless.Any( c => c.HeldWeapon is not null ) ) fails.Add( "calm homeless holding something" );
if ( homeless.Any( c => c.Street.Hall != "Ring SE" ) ) fails.Add( "homeless outside Ring SE" );

// Aggro: pick a ruin near the road, force the chance, walk the player into it.
var target = homeless.Where( c => c.HomeHouse.IsValid() && c.HomeHouse.FrontDoor >= 0 ).OrderBy( c => (c.HomeHouse.Center2 - new Vector2( me.LocalPosition.x, me.LocalPosition.y )).Length ).FirstOrDefault();
if ( target is null ) { fails.Add( "no homeless to test" ); lines.Add( "FAIL: " + string.Join( "; ", fails ) ); return string.Join( "\n", lines ); }
var house = target.HomeHouse;
foreach ( var c in homeless.Where( c => c.HomeHouse == house ) ) c.HomelessAggroChance = c == target ? 1f : 0f;
var outside = house.OutsidePoint( 200f );
me.LocalPosition = new Vector3( outside.x, outside.y, me.LocalPosition.z );
await GameTask.DelayRealtimeSeconds( 1.5f );
var room = house.RoomPoint( 0 );
me.LocalPosition = new Vector3( room.x, room.y, me.LocalPosition.z );
float hurt = 0f;     // keep the player alive (the bat does 25 a swing): total up what it took
for ( int i = 0; i < 16; i++ )
{
	float before = me.Health;
	await GameTask.DelayRealtimeSeconds( 0.25f );
	hurt += before - me.Health;
	me.Health = me.MaxHealth;
}
lines.Add( $"in {house.DisplayName}: target {target.Civ}, holding {target.HeldWeapon?.DisplayName ?? "-"}, player hurt {hurt:0}, swings {target.ShotsFired}" );
if ( target.Civ != SpaceBox.NpcCharacter.CivRole.Aggro ) fails.Add( "didn't aggro at chance 1" );
if ( target.HeldWeapon != SpaceBox.Items.BaseballBat ) fails.Add( "no bat out" );
if ( target.ShotsFired == 0 ) fails.Add( "never swung" );
var others = homeless.Where( c => c.HomeHouse == house && c != target ).ToList();
if ( others.Any( c => c.Civ == SpaceBox.NpcCharacter.CivRole.Aggro ) ) fails.Add( "a chance-0 housemate aggroed" );

// Leash: stand well away down the road; it should give up and go home with the bat away.
me.Health = me.MaxHealth;
var street = target.Street;
var far = street.Point( street.AngleOf( house.Center2 ) + 2500f / street.Center, street.Center );
me.LocalPosition = new Vector3( far.x, far.y, me.LocalPosition.z );
float maxFromHouse = 0f;
for ( int i = 0; i < 40; i++ )
{
	await GameTask.DelayRealtimeSeconds( 0.25f );
	var p = new Vector2( target.LocalPosition.x, target.LocalPosition.y );
	float d = house.RoomAt( p ) >= 0 ? 0f : Enumerable.Range( 0, house.Doors.Count ).Where( house.IsOutsideDoor ).Min( k => (house.DoorPoint( k ) - p).Length );
	maxFromHouse = MathF.Max( maxFromHouse, d );
	me.Health = me.MaxHealth;
}
// It walks home at a stroll (~80 u/s), so from the leash point that can take ~15 s.
var tp = new Vector2( target.LocalPosition.x, target.LocalPosition.y );
for ( int i = 0; i < 50 && house.RoomAt( tp ) < 0; i++ )
{
	await GameTask.DelayRealtimeSeconds( 0.5f );
	tp = new Vector2( target.LocalPosition.x, target.LocalPosition.y );
}
lines.Add( $"after leash: {target.Civ}, holding {target.HeldWeapon?.DisplayName ?? "-"}, max {maxFromHouse:0} from house, back inside {house.RoomAt( tp ) >= 0} (at {tp.x:0},{tp.y:0}, house centre {house.Center2.x:0},{house.Center2.y:0})" );
if ( target.Civ != SpaceBox.NpcCharacter.CivRole.Home ) fails.Add( "didn't go home" );
if ( target.HeldWeapon is not null ) fails.Add( "bat still out at home" );
if ( maxFromHouse > 700f ) fails.Add( $"chased {maxFromHouse:0} from home" );
if ( house.RoomAt( tp ) < 0 ) fails.Add( "not back in the house" );

// Hurt it: fights back, never flees. Kill it: $10 cash drop -> credits.
me.LocalPosition = new Vector3( outside.x, outside.y, me.LocalPosition.z );
await GameTask.DelayRealtimeSeconds( 1f );
target.ApplyDamage( 10f, me.GameObject );
await GameTask.DelayRealtimeSeconds( 0.3f );
lines.Add( $"hurt: {target.Civ}" );
if ( target.Civ == SpaceBox.NpcCharacter.CivRole.Flee ) fails.Add( "fled" );
if ( target.Civ != SpaceBox.NpcCharacter.CivRole.Aggro ) fails.Add( "didn't fight back when hurt" );
target.ApplyDamage( 500f, me.GameObject );
await GameTask.DelayRealtimeSeconds( 0.3f );
var drops = station.GetComponentsInChildren<SpaceBox.Pickup>().Where( p => (new Vector2( p.LocalPosition.x, p.LocalPosition.y ) - new Vector2( target.LocalPosition.x, target.LocalPosition.y )).Length < 80f ).ToList();
lines.Add( "drops: " + string.Join( ", ", drops.Select( p => $"{p.Item?.DisplayName} x{p.Count}" ) ) );
if ( drops.Count != 1 || drops[0].Item != SpaceBox.Items.Cash || drops[0].Count != 10 ) fails.Add( "drop isn't exactly $10 cash" );
int credits0 = inv.Credits;
if ( drops.Count > 0 )
{
	me.LocalPosition = drops[0].LocalPosition.WithZ( me.LocalPosition.z );
	await GameTask.DelayRealtimeSeconds( 1.2f );
}
lines.Add( $"credits {credits0} -> {inv.Credits}" );
if ( inv.Credits - credits0 != 10 ) fails.Add( "cash didn't become 10 credits" );

lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
