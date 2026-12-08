// Player armor: three fixed slots (head, torso, legs) after the bag. Only matching armor goes in each; bag fills never
// touch them; wearing armor dresses the body over the avatar and adds protection; swapping works; death empties them.
// With `die` (default) it also checks a hit is cut by protection and that death drops the armor; without it, it leaves
// the inventory open with armor worn, for a screenshot.
// Run in PLAY MODE (offline or as host).
bool die = true;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null ) return "Need play mode";
var inv = pilot.Inventory;
var I = typeof( SpaceBox.Items );
int Head = SpaceBox.PlayerInventory.ArmorSlotIndex( SpaceBox.ArmorSlot.Head );
int Torso = SpaceBox.PlayerInventory.ArmorSlotIndex( SpaceBox.ArmorSlot.Torso );
int Legs = SpaceBox.PlayerInventory.ArmorSlotIndex( SpaceBox.ArmorSlot.Legs );
int SlotOf( SpaceBox.ItemDefinition it ) => System.Array.FindIndex( inv.Slots, s => s?.Item == it );

// Fill the bag a bit; armor slots must stay empty.
var wornBefore = new[] { Head, Torso, Legs }.Select( i => inv.Slots[i]?.Item ).ToArray();
foreach ( var it in new[] { SpaceBox.Items.WarHelmet, SpaceBox.Items.RacingHelmet, SpaceBox.Items.ProtectiveCoat, SpaceBox.Items.Trackpants } )
	if ( inv.Count( it ) == 0 ) inv.Add( it, 1 );
await GameTask.DelayRealtimeSeconds( 0.3f );
if ( !new[] { Head, Torso, Legs }.Select( i => inv.Slots[i]?.Item ).SequenceEqual( wornBefore ) ) fails.Add( "Add filled an armor slot" );
// Start bare: worn pieces back to the bag.
foreach ( var i in new[] { Head, Torso, Legs } )
	if ( inv.Slots[i] is not null ) inv.RequestMove( i, System.Array.FindIndex( inv.Slots, s => s is null ) );
await GameTask.DelayRealtimeSeconds( 0.3f );

// Wrong slot is refused.
int coat = SlotOf( SpaceBox.Items.ProtectiveCoat );
inv.RequestMove( coat, Head );
await GameTask.DelayRealtimeSeconds( 0.3f );
if ( inv.Slots[Head] is not null ) fails.Add( "coat went into the head slot" );

// Right slots.
inv.RequestMove( SlotOf( SpaceBox.Items.WarHelmet ), Head );
inv.RequestMove( SlotOf( SpaceBox.Items.ProtectiveCoat ), Torso );
inv.RequestMove( SlotOf( SpaceBox.Items.Trackpants ), Legs );
await GameTask.DelayRealtimeSeconds( 0.5f );
lines.Add( $"worn: {string.Join( ", ", inv.WornArmor.Select( a => a.DisplayName ) )}; protection {inv.ArmorProtection} (character {me.ArmorProtection})" );
if ( inv.Worn( SpaceBox.ArmorSlot.Head ) != SpaceBox.Items.WarHelmet || inv.Worn( SpaceBox.ArmorSlot.Torso ) != SpaceBox.Items.ProtectiveCoat || inv.Worn( SpaceBox.ArmorSlot.Legs ) != SpaceBox.Items.Trackpants ) fails.Add( "equip failed" );
if ( me.ArmorProtection != 30f ) fails.Add( $"protection {me.ArmorProtection}, want 30" );

// Swap a helmet in from the bag: the old one goes back to that bag slot.
int racing = SlotOf( SpaceBox.Items.RacingHelmet );
inv.RequestMove( racing, Head );
await GameTask.DelayRealtimeSeconds( 0.3f );
lines.Add( $"swap: head {inv.Worn( SpaceBox.ArmorSlot.Head )?.DisplayName}, bag slot {racing} {inv.Slots[racing]?.Item?.DisplayName}" );
if ( inv.Worn( SpaceBox.ArmorSlot.Head ) != SpaceBox.Items.RacingHelmet || inv.Slots[racing]?.Item != SpaceBox.Items.WarHelmet ) fails.Add( "helmet swap failed" );
// A non-armor item can't be swapped into an armor slot's place: dragging the helmet onto a gun in the hotbar must refuse.
int gunSlot = System.Array.FindIndex( inv.Slots, s => s?.Item is not null && !s.Item.IsArmor );
if ( gunSlot >= 0 )
{
	inv.RequestMove( Head, gunSlot );
	await GameTask.DelayRealtimeSeconds( 0.3f );
	if ( inv.Worn( SpaceBox.ArmorSlot.Head ) != SpaceBox.Items.RacingHelmet ) fails.Add( $"swapped {inv.Worn( SpaceBox.ArmorSlot.Head )?.DisplayName} into the head slot" );
}

// Dressing: the body wears the armor clothing, and the avatar's clothes for those slots are gone.
await GameTask.DelayRealtimeSeconds( 0.5f );
var dresser = me.GetComponentInChildren<Dresser>( true );
var worn = dresser?.Clothing.Select( e => e.Clothing ).Where( c => c is not null ).ToList() ?? new();
lines.Add( "body wears: " + string.Join( ", ", worn.Select( c => $"{c.ResourceName}({c.Category})" ) ) );
foreach ( var a in inv.WornArmor )
	foreach ( var c in a.ArmorClothing )
		if ( !worn.Contains( c ) ) fails.Add( $"{c.ResourceName} not worn" );
var shoes = worn.Where( c => c.Category is Clothing.ClothingCategory.Shoes or Clothing.ClothingCategory.Boots or Clothing.ClothingCategory.Trainers or Clothing.ClothingCategory.Footwear ).ToList();
if ( shoes.Count != 1 ) fails.Add( $"{shoes.Count} pairs of shoes" );
var hats = worn.Where( c => c.Category.ToString().StartsWith( "Hat" ) ).ToList();
if ( hats.Count != 1 ) fails.Add( $"{hats.Count} hats" );

if ( die )
{
	// Hit by someone standing in the same station/ship (a hand-weapon hit): cut by protection. Then a killing blow:
	// the armor drops with everything else.
	var npc = Game.ActiveScene.GetAllComponents<SpaceBox.NpcCharacter>().FirstOrDefault( n => n.IsValid() && !n.IsDead && n.Ship == me.Ship );
	if ( npc is null ) fails.Add( "no NPC aboard to hit us" );
	else
	{
		me.Health = me.MaxHealth;
		float before = me.Health, raw = 20f, expect = raw * (1f - me.ArmorProtection / 100f);
		me.ApplyDamage( raw, npc.GameObject );
		await GameTask.DelayRealtimeSeconds( 0.2f );
		lines.Add( $"a {raw} hit took {before - me.Health:0.##} (want {expect:0.##})" );
		if ( MathF.Abs( (before - me.Health) - expect ) > 0.01f ) fails.Add( "damage not cut by armor" );
		int drops0 = Game.ActiveScene.GetAllComponents<SpaceBox.Pickup>().Count();
		me.ApplyDamage( 5000, npc.GameObject );
		await GameTask.DelayRealtimeSeconds( 0.5f );
		lines.Add( $"dead {pilot.IsDead}; worn after death: [{string.Join( ", ", inv.WornArmor.Select( a => a.DisplayName ) )}]; pickups +{Game.ActiveScene.GetAllComponents<SpaceBox.Pickup>().Count() - drops0}" );
		if ( inv.WornArmor.Any() ) fails.Add( "armor kept through death" );
	}
}
else inv.IsOpen = true;
lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
