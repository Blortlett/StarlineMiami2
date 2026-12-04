// Blackjack dealer in the Bar & Casino. PLAY MODE (Station start), a few seconds after play_start. Returns a result object.
// Expect:
//  - the station has a BlackjackDealer; opening it sets OpenBlackjack (and MenuOpen);
//  - a bet below the minimum or above your credits is refused and takes nothing;
//  - dealing takes the stake at once; while you're playing the dealer's second card is hidden (-1);
//  - over many hands (hit below 17, else stand) every hand ends Finished with credits changed by exactly payout - bet,
//    payouts are 0 / bet / 2x bet / 2.5x bet by outcome, the dealer ends on 17+ unless you bust or someone had blackjack;
//  - the table is left open on a fresh hand for a screenshot.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();

var dealer = scene.GetAllComponents<SpaceBox.BlackjackDealer>().FirstOrDefault();
r["dealer"] = dealer.IsValid();
if ( dealer is null ) return r;
var station = dealer.Station;
var interior = station.GetComponentInChildren<SpaceBox.ShipInterior>();
if ( ch.Ship != station ) ch.MoveAboard( station );
var dp = interior.ToShipLocal( dealer.GameObject ).Position;
var toMiddle = new Vector3( -dp.x, -dp.y, 0 ).Normal;
ch.LocalPosition = new Vector3( dp.x, dp.y, interior.FloorHeight ) + toMiddle * 150f;
await Task.Delay( 300 );
r["prompt"] = dealer.GetPrompt( ch );
dealer.Interact( ch );
await Task.Delay( 100 );
r["open"] = ch.OpenBlackjack == dealer && ch.MenuOpen;

inv.AddCredits( 5000 - inv.Credits );
int A( SpaceBox.BlackjackAction a ) => (int)a;

inv.RequestBlackjack( dealer.GameObject, A( SpaceBox.BlackjackAction.Deal ), 5 );
await Task.Delay( 50 );
r["min bet refused"] = inv.Credits == 5000 && dealer.View.Phase != SpaceBox.BlackjackPhase.PlayerTurn;
inv.RequestBlackjack( dealer.GameObject, A( SpaceBox.BlackjackAction.Deal ), 6000 );
await Task.Delay( 50 );
r["over credits refused"] = inv.Credits == 5000;

var outcomes = new System.Collections.Generic.Dictionary<string, int>();
var problems = new System.Collections.Generic.List<string>();
int hidden = 0, hands = 60;
for ( int i = 0; i < hands; i++ )
{
	int before = inv.Credits, bet = 50;
	inv.RequestBlackjack( dealer.GameObject, A( SpaceBox.BlackjackAction.Deal ), bet );
	await Task.Delay( 10 );
	var v = dealer.View;
	if ( v.Phase == SpaceBox.BlackjackPhase.PlayerTurn )
	{
		if ( inv.Credits != before - bet ) problems.Add( $"hand {i}: stake not taken" );
		if ( v.Dealer.Count == 2 && v.Dealer[1] == SpaceBox.Cards.Hidden ) hidden++;
	}
	while ( dealer.View.Phase == SpaceBox.BlackjackPhase.PlayerTurn )
	{
		var a = SpaceBox.Cards.Value( dealer.View.Player ).Total < 17 ? SpaceBox.BlackjackAction.Hit : SpaceBox.BlackjackAction.Stand;
		inv.RequestBlackjack( dealer.GameObject, A( a ), 0 );
		await Task.Delay( 5 );
	}
	v = dealer.View;
	outcomes[v.Outcome.ToString()] = (outcomes.TryGetValue( v.Outcome.ToString(), out var n ) ? n : 0) + 1;
	if ( v.Phase != SpaceBox.BlackjackPhase.Finished ) problems.Add( $"hand {i}: {v.Phase}" );
	if ( inv.Credits - before != v.Payout - bet ) problems.Add( $"hand {i}: credits {inv.Credits - before} vs {v.Payout - bet}" );
	int expect = v.Outcome switch
	{
		SpaceBox.BlackjackOutcome.Blackjack => bet * 5 / 2,
		SpaceBox.BlackjackOutcome.Win or SpaceBox.BlackjackOutcome.DealerBust => bet * 2,
		SpaceBox.BlackjackOutcome.Push => bet,
		_ => 0,
	};
	if ( v.Payout != expect ) problems.Add( $"hand {i}: {v.Outcome} paid {v.Payout}" );
	int d = SpaceBox.Cards.Value( v.Dealer ).Total;
	bool naturals = SpaceBox.Cards.IsBlackjack( v.Player ) || SpaceBox.Cards.IsBlackjack( v.Dealer );
	if ( v.Outcome != SpaceBox.BlackjackOutcome.Bust && !naturals && d < 17 ) problems.Add( $"hand {i}: dealer stopped on {d}" );
	if ( v.Dealer.Any( c => c < 0 ) ) problems.Add( $"hand {i}: hole still hidden at the end" );
}
r["hands"] = hands;
r["hole hidden while playing"] = hidden;
r["outcomes"] = outcomes;
r["problems"] = problems;
r["credits after"] = inv.Credits;

// Leave a fresh hand on the table for a screenshot.
inv.AddCredits( 12500 - inv.Credits );
inv.RequestBlackjack( dealer.GameObject, A( SpaceBox.BlackjackAction.Deal ), 250 );
r["final"] = $"{dealer.View.Phase} you {SpaceBox.Cards.Value( dealer.View.Player ).Total} dealer shows {SpaceBox.Cards.Value( dealer.View.Dealer ).Total}";
return r;
