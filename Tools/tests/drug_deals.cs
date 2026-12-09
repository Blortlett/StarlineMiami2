// Drug deals with residents (fictional game content). Run in PLAY MODE (offline or as host).
// Expect:
//  - residents roll a deal before each conversation (about 40% ask, about 50% would buy if pitched);
//  - a resident that asks opens with the ask; handing it over takes the grams and pays 1.5x the gram price;
//  - offering drugs to a willing resident gets an ask, and the sale pays the same way;
//  - offering drugs to an unwilling one raises the wanted level by one and it runs off.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var inv = SpaceBox.PlayerInventory.Local;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null ) return "Need play mode";
if ( me.InConversation ) me.EndConversation();

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await GameTask.DelayRealtimeSeconds( 8f );
var station = me.Ship;
var wanted = pilot.GetComponent<SpaceBox.Wanted>();
wanted.Clear();
Vector2 Me2() => new Vector2( me.LocalPosition.x, me.LocalPosition.y );
Vector2 P2( SpaceBox.NpcCharacter n ) => new Vector2( n.LocalPosition.x, n.LocalPosition.y );
var civs = SpaceBox.CharacterBase.All.OfType<SpaceBox.NpcCharacter>()
	.Where( n => n.IsValid() && n.Ship == station && !n.IsDead && n.CanTalk && n.TalkSpeaker == SpaceBox.DialogueSpeaker.Civilian ).ToList();
if ( civs.Count < 3 ) return $"FAIL: only {civs.Count} calm residents";
int asks = civs.Count( c => !string.IsNullOrEmpty( c.DrugAskItem ) ), pitches = civs.Count( c => !string.IsNullOrEmpty( c.PitchItem ) );
lines.Add( $"{civs.Count} residents: {asks} would ask, {pitches} would buy if pitched" );
if ( asks == 0 || asks == civs.Count ) fails.Add( "ask roll looks wrong" );

var rocks = SpaceBox.Items.SpaceRocks;
async System.Threading.Tasks.Task<SpaceBox.DialogueSession> TalkTo( SpaceBox.NpcCharacter n )
{
	var at = P2( n ) + (new Vector2( 0, 0 ) - P2( n )).Normal * 80f;
	me.LocalPosition = new Vector3( at.x, at.y, me.LocalPosition.z );
	await GameTask.DelayRealtimeSeconds( 0.5f );
	me.StartConversation( n );
	await GameTask.DelayRealtimeSeconds( 0.6f );
	var s = me.Talk;
	if ( s is not null ) { s.Advance(); while ( !s.OnLastPage ) { s.Advance(); s.Advance(); } s.Advance(); s.Tick(); }
	return s;
}
int Pick( SpaceBox.DialogueSession s, string prefix ) => s.Options.FindIndex( o => o.Text.StartsWith( prefix ) );

// ── 1. They ask: 3 g of Space Rocks (60 CR/g -> 180 CR).
var a = civs[0];
a.SetDrugDeal( rocks.ResourcePath, 3, null, 0 );
inv.Remove( rocks, inv.Count( rocks ) );
inv.Add( rocks, 5 );
int cr = inv.Credits;
var s1 = await TalkTo( a );
if ( s1 is null ) fails.Add( "ask: no conversation" );
else
{
	lines.Add( $"ask: \"{s1.PageText}\" | " + string.Join( " / ", s1.Options.Select( o => o.Text + (o.Blocked is null ? "" : $" ({o.Blocked})") ) ) );
	int i = Pick( s1, "Hand over" );
	if ( i < 0 ) fails.Add( "ask: no sell answer" ); else s1.Choose( i );
	await GameTask.DelayRealtimeSeconds( 0.6f );
	lines.Add( $"  sold: credits +{inv.Credits - cr}, rocks left {inv.Count( rocks )}" );
	if ( inv.Credits - cr != 180 || inv.Count( rocks ) != 2 ) fails.Add( "ask: wrong payment or grams" );
	me.EndConversation();
}

// ── Blocked sale: not enough grams.
await GameTask.DelayRealtimeSeconds( 0.4f );
a.SetDrugDeal( rocks.ResourcePath, 3, null, 0 );
var sB = await TalkTo( a );
var blocked = sB?.Options.FirstOrDefault( o => o.Text.StartsWith( "Hand over" ) )?.Blocked;
lines.Add( $"short of grams: {blocked ?? "not blocked"}" );
if ( blocked is null ) fails.Add( "sale not blocked with 2 g" );
me.EndConversation();

// ── 2. Pitch, willing: 2 g of Alien Cloves (20 CR/g -> 60 CR).
var b = civs[1];
var cloves = SpaceBox.Items.AlienCloves;
b.SetDrugDeal( null, 0, cloves.ResourcePath, 2 );
inv.Add( cloves, 2 );
cr = inv.Credits;
var s2 = await TalkTo( b );
if ( s2 is null ) fails.Add( "pitch: no conversation" );
else
{
	int i = Pick( s2, "[Quietly]" );
	if ( i < 0 ) fails.Add( "pitch: no 'looking to buy' answer" );
	else
	{
		s2.Choose( i );
		await GameTask.DelayRealtimeSeconds( 0.3f );
		s2.Advance(); while ( !s2.OnLastPage ) { s2.Advance(); s2.Advance(); } s2.Advance(); s2.Tick();
		lines.Add( $"pitch yes: \"{s2.PageText}\"" );
		int j = Pick( s2, "Hand over" );
		if ( j < 0 ) fails.Add( "pitch: no sell answer" ); else s2.Choose( j );
		await GameTask.DelayRealtimeSeconds( 0.6f );
		lines.Add( $"  sold: credits +{inv.Credits - cr}" );
		if ( inv.Credits - cr != 60 ) fails.Add( "pitch: wrong payment" );
	}
	me.EndConversation();
}

// ── 3. Pitch, scared: wanted +1 and it runs.
var c = civs[2];
c.SetDrugDeal( null, 0, null, 0 );
wanted.Clear();
var s3 = await TalkTo( c );
if ( s3 is null ) fails.Add( "scared: no conversation" );
else
{
	int i = Pick( s3, "[Quietly]" );
	if ( i >= 0 ) s3.Choose( i );
	await GameTask.DelayRealtimeSeconds( 1f );
	lines.Add( $"pitch no: \"{s3.PageText}\" -> wanted {wanted.Stars}, npc talking {c.IsTalking}, can talk {c.CanTalk}" );
	if ( wanted.Stars != 1 ) fails.Add( "scared: wanted not raised to 1" );
	if ( c.CanTalk ) fails.Add( "scared: NPC didn't run" );
	me.EndConversation();
}
wanted.Clear();

lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
