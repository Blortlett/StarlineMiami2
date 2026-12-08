// Security bypass: sold by the drugs/tools dealer (TOOLS, 120 CR). Standing outside someone else's locked front door,
// nothing is offered without a bypass; with one, the door offers "Hold 'E' to unlock", and using it unlocks that doorway
// and uses the bypass up. Run in PLAY MODE (offline or as host).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null ) return "Need play mode";

var bypass = SpaceBox.Items.SecurityBypass;
if ( bypass is null ) return "FAIL: items/security_bypass.item not loaded (restart the editor?)";
lines.Add( $"{bypass.DisplayName}: BuyPrice {bypass.BuyPrice}" );
if ( bypass.BuyPrice != 120 ) fails.Add( $"price {bypass.BuyPrice}, want 120" );
var tools = SpaceBox.BlackMarket.For( SpaceBox.BlackMarket.Drugs ).Categories.First( c => c.Name == "TOOLS" );
if ( !tools.Items.Contains( bypass ) ) fails.Add( "not in the drug dealer's TOOLS" );

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await GameTask.DelayRealtimeSeconds( 8f );
var inv = pilot.Inventory;
while ( inv.Has( bypass, 1 ) ) inv.Remove( bypass, 1 );

var doors = scene.GetAllComponents<SpaceBox.Door>().ToList();
var sys = scene.GetSystem<SpaceBox.DoorSystem>();
var door = doors.FirstOrDefault( d => d.Outer && d.HouseRef.IsValid() && d.DoorIndex >= 0 && sys.IsShutTo( d, me ) );
if ( door is null ) return "FAIL: no locked front door loaded near the slums";
var house = door.HouseRef;
var spot = house.DoorPoint( door.DoorIndex );
var stand = spot + (spot - house.Center2).Normal * 45f;
me.LocalPosition = new Vector3( stand.x, stand.y, me.LocalPosition.z );
await GameTask.DelayRealtimeSeconds( 0.5f );
lines.Add( $"at {house.DisplayName} {house.DoorName( door.DoorIndex )}: focus without bypass = {me.Focus?.GetType().Name ?? "none"}" );
if ( me.Focus is SpaceBox.DoorBypass ) fails.Add( "door offers unlock without a bypass" );

inv.TryAdd( bypass, 1 );
await GameTask.DelayRealtimeSeconds( 0.3f );
lines.Add( $"with bypass: focus = {me.Focus?.GetType().Name ?? "none"}, prompt = '{me.Focus?.GetPrompt( me )}'" );
if ( me.Focus is not SpaceBox.DoorBypass b ) fails.Add( "no unlock prompt with a bypass" );
else
{
	b.Interact( me );
	await GameTask.DelayRealtimeSeconds( 0.5f );
	var locks = SpaceBox.HouseLocks.Of( scene );
	bool open = !locks.IsDoorLocked( house, door.DoorIndex );
	lines.Add( $"after use: door locked = {!open}, bypasses left = {inv.Count( bypass )}, focus = {me.Focus?.GetType().Name ?? "none"}" );
	if ( !open ) fails.Add( "door still locked" );
	if ( inv.Count( bypass ) != 0 ) fails.Add( "bypass not used up" );
	locks.SetDoorLock( house, door.DoorIndex, true );     // put it back
}

lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
