namespace SpaceBox;

/// <summary>Blackjack moves, as requests to the host like the rest of <see cref="PlayerInventory"/>'s: the host deals, takes
/// the stake and pays out (<see cref="BlackjackDealer"/>), then sends the player their hand back.</summary>
public partial class PlayerInventory
{
	[Rpc.Host]
	public void RequestBlackjack( GameObject table, int action, int bet )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var dealer = table?.GetComponent<BlackjackDealer>();
		if ( !dealer.IsValid() ) return;
		var who = Network.OwnerId;
		var act = (BlackjackAction)action;

		if ( act != BlackjackAction.Sync && !Near( Body, dealer ) ) Notify( "Walk up to the table", true );
		else
		{
			var why = act switch
			{
				BlackjackAction.Deal => dealer.Deal( who, this, bet ),
				BlackjackAction.Hit => dealer.Hit( who, this ),
				BlackjackAction.Stand => dealer.Stand( who, this ),
				_ => null,
			};
			if ( why is not null ) Notify( why, true );
		}

		var v = dealer.Snapshot( who );
		ReceiveBlackjack( table, Cards.Encode( v.Player ), Cards.Encode( v.Dealer ), (int)v.Phase, (int)v.Outcome, v.Bet, v.Payout, v.Round, v.Shuffled, v.ShoeLeft );
	}

	[Rpc.Owner]
	void ReceiveBlackjack( GameObject table, string player, string dealer, int phase, int outcome, int bet, int payout, int round, bool shuffled, float shoeLeft )
	{
		table?.GetComponent<BlackjackDealer>()?.Receive( new BlackjackView
		{
			Player = Cards.Decode( player ), Dealer = Cards.Decode( dealer ),
			Phase = (BlackjackPhase)phase, Outcome = (BlackjackOutcome)outcome,
			Bet = bet, Payout = payout, Round = round, Shuffled = shuffled, ShoeLeft = shoeLeft,
		} );
	}
}
