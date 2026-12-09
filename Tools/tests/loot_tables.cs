// Loot tables (editor, no play mode): rolls each house table many times and checks the rules.
// Small lootbox: 2-3 different stacks + one tier 1 armor piece. Big house crate: 4 different stacks, half the time one
// of them a single rusty gun, + one tier 2 armor piece.
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
void Check( bool ok, string what ) { if ( !ok && !fails.Contains( what ) ) fails.Add( what ); }
SpaceBox.LootTable Load( string path )
{
	var t = ResourceLibrary.Get<SpaceBox.LootTable>( path );
	if ( t is null || t.Entries.Count == 0 )
	{
		t ??= new SpaceBox.LootTable();
		t.LoadFromJson( System.IO.File.ReadAllText( Project.Current.GetAssetsPath() + "/" + path ) );
		lines.Add( $"{path}: read from file (restart the editor to load it properly)" );
	}
	return t;
}
var rng = new System.Random( 1 );
const int N = 4000;
foreach ( var (path, tier, lo, hi, gun) in new[] { ("loot/house_lootbox.loot", 1, 2, 3, false), ("loot/house_crate.loot", 2, 4, 4, true) } )
{
	var t = Load( path );
	int guns = 0; var counts = new System.Collections.Generic.Dictionary<string, int>();
	for ( int i = 0; i < N; i++ )
	{
		var r = t.Roll( rng );
		var armor = r.Where( s => s.Item.Kind == SpaceBox.ItemKind.Armor ).ToList();
		var rest = r.Where( s => s.Item.Kind != SpaceBox.ItemKind.Armor ).ToList();
		Check( armor.Count == 1, $"{path}: not exactly one armor piece" );
		Check( armor.All( a => (a.Item.BuyPrice >= 400) == (tier == 2) ), $"{path}: wrong armor tier" );
		Check( rest.Count >= lo && rest.Count <= hi, $"{path}: {rest.Count} stacks" );
		Check( rest.Select( s => s.Item ).Distinct().Count() == rest.Count, $"{path}: repeated item" );
		var g = rest.Where( s => s.Item.Kind == SpaceBox.ItemKind.HandWeapon ).ToList();
		Check( g.Count <= 1 && g.All( x => x.Count == 1 && x.Item.ResourceName.StartsWith( "rusty_" ) ), $"{path}: bad gun" );
		if ( !gun ) Check( g.Count == 0, $"{path}: gun in small box" );
		guns += g.Count;
		foreach ( var s in r ) counts[s.Item.ResourceName] = (counts.TryGetValue( s.Item.ResourceName, out var c0 ) ? c0 : 0) + 1;
	}
	lines.Add( $"{path}: guns {guns * 100 / N}% | " + string.Join( ", ", counts.OrderByDescending( c => c.Value ).Select( c => $"{c.Key} {c.Value * 100 / N}%" ) ) );
	if ( gun ) Check( guns > N * 0.45 && guns < N * 0.55, $"{path}: gun rate off" );
}
lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
