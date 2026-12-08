// Black market dealers in the Ring SE alleys: one per alley block (the two alleys facing each other across the road) -
// a weapons/armor dealer and a drugs/tools dealer, each one of its gang. Buying a Rusty Pistol takes its BuyPrice and adds
// one to the inventory; no trade while the gang is fighting. Leaves the weapons shop open for a screenshot.
// Run in PLAY MODE (offline or as host).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null ) return "Need play mode";

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await GameTask.DelayRealtimeSeconds( 8f );
var spawner = scene.GetAllComponents<SpaceBox.CivilianSpawner>().First();
var dealers = spawner.Civilians.Where( c => c.IsCrew && !c.IsDead && !string.IsNullOrEmpty( c.NetDealer ) ).ToList();
lines.Add( $"{dealers.Count} dealers: " + string.Join( "; ", dealers.Select( d => $"{d.NetDealer} in {d.Crew.Name} @{d.Crew.Center.x:0},{d.Crew.Center.y:0}" ) ) );
if ( dealers.Count != 2 ) fails.Add( $"{dealers.Count} dealers, want 2" );
if ( !dealers.Any( d => d.NetDealer == SpaceBox.BlackMarket.Weapons ) || !dealers.Any( d => d.NetDealer == SpaceBox.BlackMarket.Drugs ) ) fails.Add( "want one weapons + one drugs dealer" );
if ( dealers.Count == 2 )
{
	var road = dealers[0].Street;
	float apart = MathF.Abs( road.AngleOf( dealers[0].Crew.Center ) - road.AngleOf( dealers[1].Crew.Center ) ) * road.Center;
	lines.Add( $"dealers {apart:0} apart along the road" );
	if ( apart < 1500f ) fails.Add( "both dealers in the same block" );
}
foreach ( var d in dealers )
	if ( d.GetComponent<SpaceBox.BlackMarketDealer>() is not SpaceBox.BlackMarketDealer c || !c.Open ) fails.Add( $"{d.NetDealer} dealer has no open shop" );

var w = dealers.FirstOrDefault( d => d.NetDealer == SpaceBox.BlackMarket.Weapons );
if ( w is null ) { lines.Add( "FAIL: " + string.Join( "; ", fails ) ); return string.Join( "\n", lines ); }
var shop = w.GetComponent<SpaceBox.BlackMarketDealer>();
lines.Add( "weapons stock: " + string.Join( " | ", shop.Stock.Categories.Select( c => $"{c.Name}: {string.Join( ", ", c.Items.Select( i => $"{i.DisplayName} {i.BuyPrice}" ) )}" ) ) );

// Walk up to it and buy a pistol.
var at = new Vector2( w.LocalPosition.x, w.LocalPosition.y );
var toRoad = (w.Street.Point( w.Street.AngleOf( at ), w.Street.Center ) - at).Normal;
var stand = at + toRoad * 70f;
me.LocalPosition = new Vector3( stand.x, stand.y, me.LocalPosition.z );
await GameTask.DelayRealtimeSeconds( 0.5f );
var inv = pilot.Inventory;
inv.AddCredits( 1000 );
await GameTask.DelayRealtimeSeconds( 0.2f );
int cr0 = inv.Credits, n0 = inv.Count( SpaceBox.Items.RustyPistol );
inv.RequestBuyItem( w.GameObject, SpaceBox.Items.RustyPistol.ResourcePath );
await GameTask.DelayRealtimeSeconds( 0.5f );
lines.Add( $"bought pistol: credits {cr0} -> {inv.Credits}, pistols {n0} -> {inv.Count( SpaceBox.Items.RustyPistol )}" );
if ( inv.Credits != cr0 - SpaceBox.Items.RustyPistol.BuyPrice || inv.Count( SpaceBox.Items.RustyPistol ) != n0 + 1 ) fails.Add( "buy didn't charge/give" );
if ( SpaceBox.Items.BaseballBat.BuyPrice > 0 || shop.Stock.Sells( SpaceBox.Items.BaseballBat ) ) fails.Add( "bat for sale" );

// Focus + prompt.
lines.Add( $"focus: {me.Focus?.GetType().Name} '{me.Focus?.GetPrompt( me )}'" );

// Gang fighting: no trade.
w.Crew.Members.First( m => m != w ).ApplyDamage( 1f, me.GameObject );
await GameTask.DelayRealtimeSeconds( 0.3f );
lines.Add( $"gang fighting: shop open {shop.Open}, refusal '{shop.Refusal( me )}'" );
if ( shop.Open ) fails.Add( "trades while fighting" );

// Calm them down (far away), come back, open the shop for a look.
var far = w.Street.Point( w.Street.AngleOf( at ) + 3000f / w.Street.Center, w.Street.Center );
me.LocalPosition = new Vector3( far.x, far.y, me.LocalPosition.z );
for ( int i = 0; i < 40 && !shop.Open; i++ ) { await GameTask.DelayRealtimeSeconds( 0.5f ); me.Health = me.MaxHealth; }
lines.Add( $"calmed down: shop open {shop.Open}" );
if ( !shop.Open ) fails.Add( "never reopened" );
at = new Vector2( w.LocalPosition.x, w.LocalPosition.y );
stand = at + toRoad * 70f;
me.LocalPosition = new Vector3( stand.x, stand.y, me.LocalPosition.z );
await GameTask.DelayRealtimeSeconds( 0.3f );
if ( shop.Open ) shop.Interact( me );
lines.Add( $"panel open: {me.OpenDealer == shop}" );

lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
