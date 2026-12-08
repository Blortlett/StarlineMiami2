// Drugs (fictional): Alien Cloves / Space Rocks / Moon Juice, tiers 1-3, 1 g each, 28 g stack (an ounce). The drug
// dealer's DRUGS tab sells each by the gram (20/40/60) or the ounce (300/600/900); traders don't buy them back.
// Buys a gram and an ounce of each and leaves the shop open on Moon Juice for a screenshot. Run in PLAY MODE (offline or as host).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null ) return "Need play mode";

var want = new (SpaceBox.ItemDefinition Item, int Tier, int Gram, int Ounce)[]
{
	(SpaceBox.Items.AlienCloves, 1, 20, 300),
	(SpaceBox.Items.SpaceRocks, 2, 40, 600),
	(SpaceBox.Items.MoonJuice, 3, 60, 900),
};
foreach ( var w in want )
{
	var i = w.Item;
	if ( i is null ) { fails.Add( "a drug .item didn't load" ); continue; }
	lines.Add( $"{i.DisplayName}: kind {i.Kind} tier {i.Tier} stack {i.MaxStack} {i.BuyPrice}/g {i.StackBuyPrice}/oz sell {i.SellPrice} icon {i.IconImage}" );
	if ( !i.IsDrug || i.Tier != w.Tier || i.MaxStack != 28 || i.BuyPrice != w.Gram || i.StackBuyPrice != w.Ounce || i.SellPrice != 0 ) fails.Add( $"{i.DisplayName} wrong data" );
	if ( Texture.Load( i.IconImage, false ) is null ) fails.Add( $"{i.DisplayName} icon missing" );
}
if ( fails.Count > 0 ) return string.Join( "\n", lines ) + "\nFAIL: " + string.Join( "; ", fails );

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await GameTask.DelayRealtimeSeconds( 8f );
var spawner = scene.GetAllComponents<SpaceBox.CivilianSpawner>().First();
var d = spawner.Civilians.FirstOrDefault( c => c.IsCrew && !c.IsDead && c.NetDealer == SpaceBox.BlackMarket.Drugs );
if ( d is null ) return "FAIL: no drug dealer";
var shop = d.GetComponent<SpaceBox.BlackMarketDealer>();
var drugsTab = shop.Stock.Categories.First( c => c.Name == "DRUGS" );
lines.Add( "DRUGS tab: " + string.Join( ", ", drugsTab.Items.Select( i => i.DisplayName ) ) );
if ( !want.All( w => drugsTab.Items.Contains( w.Item ) ) ) fails.Add( "drug missing from DRUGS tab" );

var at = new Vector2( d.LocalPosition.x, d.LocalPosition.y );
var toRoad = (d.Street.Point( d.Street.AngleOf( at ), d.Street.Center ) - at).Normal;
var stand = at + toRoad * 70f;
me.LocalPosition = new Vector3( stand.x, stand.y, me.LocalPosition.z );
await GameTask.DelayRealtimeSeconds( 0.5f );
var inv = pilot.Inventory;
foreach ( var w in want ) while ( inv.Has( w.Item, 1 ) ) inv.Remove( w.Item, inv.Count( w.Item ) );
inv.AddCredits( 5000 );
foreach ( var w in want )
{
	int c0 = inv.Credits;
	inv.RequestBuyItem( d.GameObject, w.Item.ResourcePath );
	await GameTask.DelayRealtimeSeconds( 0.2f );
	int c1 = inv.Credits;
	inv.RequestBuyItemStack( d.GameObject, w.Item.ResourcePath );
	await GameTask.DelayRealtimeSeconds( 0.2f );
	int c2 = inv.Credits;
	lines.Add( $"{w.Item.DisplayName}: gram cost {c0 - c1}, ounce cost {c1 - c2}, now hold {inv.Count( w.Item )} g" );
	if ( c0 - c1 != w.Gram || c1 - c2 != w.Ounce || inv.Count( w.Item ) != 29 ) fails.Add( $"{w.Item.DisplayName} buy wrong" );
}

if ( shop.Open ) shop.Interact( me );
lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
