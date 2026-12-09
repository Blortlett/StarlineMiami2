// Consumables: the drug dealer's CONSUMABLES tab sells a Bandage (hold left click 1.5 s: +25 at once) and a Burger
// (click: +40 over 10 s, shown as PendingHeal). Any damage while a burger heals cuts off what's left.
// Buys both, uses them with ScriptedUse, checks the numbers. Run in PLAY MODE (offline or as host).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null ) return "Need play mode";

var bandage = SpaceBox.Items.Bandage;
var burger = SpaceBox.Items.Burger;
if ( bandage is null || burger is null ) return "FAIL: consumable .item didn't load";
lines.Add( $"Bandage: kind {bandage.Kind} heal {bandage.HealAmount} over {bandage.HealDuration} hold {bandage.UseTime} price {bandage.BuyPrice}" );
lines.Add( $"Burger: kind {burger.Kind} heal {burger.HealAmount} over {burger.HealDuration} hold {burger.UseTime} price {burger.BuyPrice}" );
if ( !bandage.IsConsumable || bandage.HealAmount != 25 || bandage.UseTime != 1.5f ) fails.Add( "bandage data" );
if ( !burger.IsConsumable || burger.HealAmount != 40 || burger.HealDuration <= 0f || burger.UseTime != 0f ) fails.Add( "burger data" );

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await GameTask.DelayRealtimeSeconds( 8f );
var spawner = scene.GetAllComponents<SpaceBox.CivilianSpawner>().First();
var d = spawner.Civilians.FirstOrDefault( c => c.IsCrew && !c.IsDead && c.NetDealer == SpaceBox.BlackMarket.Drugs );
if ( d is null ) return "FAIL: no drug dealer";
var shop = d.GetComponent<SpaceBox.BlackMarketDealer>();
var tab = shop.Stock.Categories.FirstOrDefault( c => c.Name == "CONSUMABLES" );
lines.Add( "CONSUMABLES tab: " + (tab is null ? "missing" : string.Join( ", ", tab.Items.Select( i => i?.DisplayName ) )) );
if ( tab is null || !tab.Items.Contains( bandage ) || !tab.Items.Contains( burger ) ) fails.Add( "tab" );

var at = new Vector2( d.LocalPosition.x, d.LocalPosition.y );
var toRoad = (d.Street.Point( d.Street.AngleOf( at ), d.Street.Center ) - at).Normal;
var stand = at + toRoad * 70f;
me.LocalPosition = new Vector3( stand.x, stand.y, me.LocalPosition.z );
await GameTask.DelayRealtimeSeconds( 0.5f );
var inv = pilot.Inventory;
foreach ( var i in new[] { bandage, burger } ) if ( inv.Has( i, 1 ) ) inv.Remove( i, inv.Count( i ) );
inv.AddCredits( 1000 );
inv.RequestBuyItem( d.GameObject, bandage.ResourcePath );
inv.RequestBuyItem( d.GameObject, burger.ResourcePath );
await GameTask.DelayRealtimeSeconds( 0.3f );
lines.Add( $"bought: {inv.Count( bandage )} bandage, {inv.Count( burger )} burger" );
if ( inv.Count( bandage ) != 1 || inv.Count( burger ) != 1 ) fails.Add( "buy" );
// Walk away from the dealer so nothing else happens.
me.LocalPosition = new Vector3( stand.x + toRoad.x * 200f, stand.y + toRoad.y * 200f, me.LocalPosition.z );

int SlotOf( SpaceBox.ItemDefinition item ) => Array.FindIndex( inv.Slots, s => s?.Item == item );
void Hold( SpaceBox.ItemDefinition item )
{
	int s = SlotOf( item );
	if ( s >= SpaceBox.PlayerInventory.HotbarSize ) { inv.Move( s, SpaceBox.PlayerInventory.HotbarSize - 1 ); s = SpaceBox.PlayerInventory.HotbarSize - 1; }
	inv.ActiveHotbar = s;
}

// Bandage: hold 1.5 s → +25 at once.
float regen0 = me.HealthRegen;
me.HealthRegen = 0f;
me.Health = 50f;
Hold( bandage );
me.ScriptedUse = true;
await GameTask.DelayRealtimeSeconds( 0.75f );
float mid = me.Health; float prog = me.UseProgress;
await GameTask.DelayRealtimeSeconds( 1.0f );
me.ScriptedUse = false;
await GameTask.DelayRealtimeSeconds( 0.2f );
lines.Add( $"bandage: halfway health {mid:0.#} progress {prog:0.##}, after {me.Health:0.#}, left {inv.Count( bandage )}" );
if ( mid != 50f || prog < 0.3f || MathF.Abs( me.Health - 75f ) > 0.5f || inv.Count( bandage ) != 0 ) fails.Add( "bandage use" );

// Burger: one click → pending 40, heals over time; a hit cuts it off.
me.Health = 30f;
Hold( burger );
me.ScriptedUse = true;
await GameTask.DelayRealtimeSeconds( 0.1f );
me.ScriptedUse = false;
await GameTask.DelayRealtimeSeconds( 0.2f );
float p0 = me.PendingHeal, h0 = me.Health;
await GameTask.DelayRealtimeSeconds( 3f );
float p1 = me.PendingHeal, h1 = me.Health;
lines.Add( $"burger: pending {p0:0.#} at health {h0:0.#}; 3 s later pending {p1:0.#} health {h1:0.#}; left {inv.Count( burger )}" );
if ( p0 < 35f || h1 <= h0 + 8f || MathF.Abs( (h1 + p1) - (h0 + p0) ) > 1f || inv.Count( burger ) != 0 ) fails.Add( "burger heal" );
me.ApplyDamage( 5f, d.GameObject );
await GameTask.DelayRealtimeSeconds( 0.2f );
float h2 = me.Health;
await GameTask.DelayRealtimeSeconds( 1f );
lines.Add( $"hit for 5: health {h2:0.#}, pending {me.PendingHeal:0.#}, 1 s later {me.Health:0.#}" );
if ( me.PendingHeal != 0f || MathF.Abs( me.Health - h2 ) > 0.1f || h2 < h1 - 6f ) fails.Add( "damage cutoff" );

me.HealthRegen = regen0;
me.Health = me.MaxHealth;
lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
