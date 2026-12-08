using System;

namespace SpaceBox;

/// <summary>
/// Playing cards as ints, 0-51: <c>suit * 13 + (rank - 1)</c>, suits in the sprite sheet's row order (diamonds, spades,
/// hearts, clubs), ranks ace (1) to king (13). -1 is a card dealt face down that you aren't allowed to see yet.
/// </summary>
public static class Cards
{
	public const int Hidden = -1;

	public static int Rank( int card ) => card % 13 + 1;
	public static int Suit( int card ) => card / 13;

	/// <summary>Blackjack points, counting an ace as 1 (see <see cref="Value"/>).</summary>
	public static int Points( int card ) => Math.Min( 10, Rank( card ) );

	/// <summary>Best total of the face-up cards in <paramref name="hand"/>, and whether an ace is counting as 11 in it.</summary>
	public static (int Total, bool Soft) Value( IEnumerable<int> hand )
	{
		int total = 0;
		bool ace = false;
		foreach ( var c in hand )
		{
			if ( c < 0 ) continue;
			total += Points( c );
			ace |= Rank( c ) == 1;
		}
		return ace && total + 10 <= 21 ? (total + 10, true) : (total, false);
	}

	/// <summary>An ace and a ten-card as the first two cards.</summary>
	public static bool IsBlackjack( IReadOnlyList<int> hand ) => hand.Count == 2 && hand.All( c => c >= 0 ) && Value( hand ).Total == 21;

	public static string Encode( IEnumerable<int> cards ) => string.Join( ",", cards );

	public static List<int> Decode( string s ) => string.IsNullOrEmpty( s )
		? new List<int>()
		: s.Split( ',' ).Select( x => int.TryParse( x, out var v ) ? v : Hidden ).ToList();
}

public enum BlackjackPhase { Betting, PlayerTurn, Finished }

public enum BlackjackOutcome { None, Blackjack, Win, DealerBust, Push, Bust, Lose, DealerBlackjack }

/// <summary>
/// One player's hand at a blackjack table, as that player is allowed to see it: the dealer's hole card is
/// <see cref="Cards.Hidden"/> until the dealer turns it over. The host sends this to the player after every move
/// (<see cref="PlayerInventory.RequestBlackjack"/>); the HUD animates from one to the next.
/// </summary>
public sealed class BlackjackView
{
	public List<int> Player { get; init; } = new();
	public List<int> Dealer { get; init; } = new();
	public BlackjackPhase Phase { get; init; }
	public BlackjackOutcome Outcome { get; init; }
	public int Bet { get; init; }
	/// <summary>Credits handed back when the hand finished (stake included): 0 lost, the bet on a push, 2x a win, 2.5x blackjack.</summary>
	public int Payout { get; init; }
	/// <summary>Counts up every deal, so the HUD can tell a fresh hand from the next card of this one.</summary>
	public int Round { get; init; }
	/// <summary>The shoe was reshuffled before this hand.</summary>
	public bool Shuffled { get; init; }
	/// <summary>Share of the shoe left, 0-1 (the HUD's shoe gauge).</summary>
	public float ShoeLeft { get; init; } = 1f;
}

/// <summary>
/// The blackjack dealer in the bar. E opens the table (PlayerHud draws <see cref="BlackjackPanel"/>): place a bet with
/// chips, deal, then hit or stand. Dealer stands on all 17s, blackjack pays 3 to 2, a push returns the stake. No doubles,
/// splits, insurance or side bets.
///
/// The host deals everything from one shared shoe (<see cref="Decks"/> decks, reshuffled once it's down to
/// <see cref="ReshuffleAt"/>) and keeps each player's hand by connection, so a hand you walk away from is still there when
/// you come back. The stake leaves your credits when the cards are dealt and the winnings arrive when the hand ends.
/// </summary>
[Title( "Blackjack Dealer" ), Category( "SpaceBox/Building" ), Icon( "style" )]
public class BlackjackDealer : Interactable
{
	protected override void OnStart() => DressStaff( Outfits.Croupier );

	[Property] public int MinBet { get; set; } = 10;
	[Property] public int MaxBet { get; set; } = 2500;
	[Property, Range( 1, 8 )] public int Decks { get; set; } = 6;
	/// <summary>Reshuffle before a hand once less than this share of the shoe is left.</summary>
	[Property, Range( 0.1f, 0.9f )] public float ReshuffleAt { get; set; } = 0.25f;

	public BlackjackDealer()
	{
		Prompt = "Play Blackjack";
		Range = 160f;
	}

	public override string GetPrompt( PlayerCharacter character ) => character?.OpenBlackjack == this ? "Leave table" : "Play Blackjack";

	public override void Interact( PlayerCharacter character )
	{
		character.OpenBlackjack = character.OpenBlackjack == this ? null : this;
		if ( character.OpenBlackjack != this ) return;
		character.OpenTrader = null;
		character.OpenBench = null;
		character.OpenQuestBoard = null;
		character.OpenShipyard = null;
		character.OpenDealer = null;
		if ( character.Player?.Inventory is PlayerInventory inv )
		{
			inv.IsOpen = false;
			inv.RequestBlackjack( GameObject, (int)BlackjackAction.Sync, 0 );   // pick up a hand left on the table
		}
	}

	/// <summary>The station this table is on.</summary>
	public Ship Station => Ship;

	// ───────────────────────────── Client side: what this machine's player sees ─────────────────────────────

	/// <summary>Your hand at this table, as the host last sent it (null until the first reply).</summary>
	public BlackjackView View { get; private set; }

	/// <summary>Bumped on every reply, for the HUD to notice.</summary>
	public int ViewVersion { get; private set; }

	/// <summary>A reply from the host (<see cref="PlayerInventory.ReceiveBlackjack"/>).</summary>
	public void Receive( BlackjackView view )
	{
		View = view;
		ViewVersion++;
	}

	// ───────────────────────────── Host side: the shoe and everyone's hands ─────────────────────────────

	sealed class Hand
	{
		public List<int> Player = new();
		public List<int> Dealer = new();
		public BlackjackPhase Phase = BlackjackPhase.Betting;
		public BlackjackOutcome Outcome;
		public int Bet, Payout, Round;
		public bool Shuffled;
	}

	readonly Dictionary<Guid, Hand> _hands = new();
	readonly List<int> _shoe = new();
	readonly Random _rng = new();

	float ShoeLeft => _shoe.Count / (52f * Math.Max( 1, Decks ));

	Hand HandOf( Guid who )
	{
		if ( !_hands.TryGetValue( who, out var h ) ) _hands[who] = h = new Hand();
		return h;
	}

	void Shuffle()
	{
		_shoe.Clear();
		for ( int d = 0; d < Math.Max( 1, Decks ); d++ )
			for ( int c = 0; c < 52; c++ ) _shoe.Add( c );
		for ( int i = _shoe.Count - 1; i > 0; i-- )
		{
			int j = _rng.Next( i + 1 );
			(_shoe[i], _shoe[j]) = (_shoe[j], _shoe[i]);
		}
	}

	int Draw()
	{
		if ( _shoe.Count == 0 ) Shuffle();
		var c = _shoe[^1];
		_shoe.RemoveAt( _shoe.Count - 1 );
		return c;
	}

	/// <summary>Host: start a hand for <paramref name="who"/> with a stake of <paramref name="bet"/>. Returns why not, or null.</summary>
	public string Deal( Guid who, PlayerInventory inv, int bet )
	{
		var h = HandOf( who );
		if ( h.Phase == BlackjackPhase.PlayerTurn ) return "Finish this hand first";
		if ( bet < MinBet ) return $"Minimum bet is {MinBet:N0} CR";
		if ( bet > MaxBet ) return $"Table limit is {MaxBet:N0} CR";
		if ( inv.Credits < bet ) return "Not enough credits";

		h.Shuffled = _shoe.Count == 0 || ShoeLeft < ReshuffleAt;
		if ( h.Shuffled ) Shuffle();

		inv.AddCredits( -bet );
		h.Bet = bet;
		h.Payout = 0;
		h.Outcome = BlackjackOutcome.None;
		h.Round++;
		h.Player.Clear();
		h.Dealer.Clear();
		h.Player.Add( Draw() ); h.Dealer.Add( Draw() );
		h.Player.Add( Draw() ); h.Dealer.Add( Draw() );
		h.Phase = BlackjackPhase.PlayerTurn;

		// Naturals settle at once: the dealer checks the hole card when either side might have one.
		if ( Cards.IsBlackjack( h.Player ) || Cards.IsBlackjack( h.Dealer ) ) Settle( h, inv );
		return null;
	}

	/// <summary>Host: one more card for <paramref name="who"/>. Busting or reaching 21 ends the turn.</summary>
	public string Hit( Guid who, PlayerInventory inv )
	{
		var h = HandOf( who );
		if ( h.Phase != BlackjackPhase.PlayerTurn ) return null;
		h.Player.Add( Draw() );
		int total = Cards.Value( h.Player ).Total;
		if ( total > 21 ) Settle( h, inv );
		else if ( total == 21 ) DealerPlays( h, inv );
		return null;
	}

	/// <summary>Host: <paramref name="who"/> stands; the dealer plays out the hand.</summary>
	public string Stand( Guid who, PlayerInventory inv )
	{
		var h = HandOf( who );
		if ( h.Phase == BlackjackPhase.PlayerTurn ) DealerPlays( h, inv );
		return null;
	}

	void DealerPlays( Hand h, PlayerInventory inv )
	{
		while ( Cards.Value( h.Dealer ).Total < 17 ) h.Dealer.Add( Draw() );   // stands on all 17s, soft ones too
		Settle( h, inv );
	}

	void Settle( Hand h, PlayerInventory inv )
	{
		int you = Cards.Value( h.Player ).Total, dealer = Cards.Value( h.Dealer ).Total;
		bool youBj = Cards.IsBlackjack( h.Player ), dealerBj = Cards.IsBlackjack( h.Dealer );
		h.Outcome = youBj && dealerBj ? BlackjackOutcome.Push
			: youBj ? BlackjackOutcome.Blackjack
			: dealerBj ? BlackjackOutcome.DealerBlackjack
			: you > 21 ? BlackjackOutcome.Bust
			: dealer > 21 ? BlackjackOutcome.DealerBust
			: you > dealer ? BlackjackOutcome.Win
			: you == dealer ? BlackjackOutcome.Push
			: BlackjackOutcome.Lose;
		h.Payout = h.Outcome switch
		{
			BlackjackOutcome.Blackjack => h.Bet * 2 + h.Bet / 2,   // 3 to 2 (odd stakes round the half down)
			BlackjackOutcome.Win or BlackjackOutcome.DealerBust => h.Bet * 2,
			BlackjackOutcome.Push => h.Bet,
			_ => 0,
		};
		h.Phase = BlackjackPhase.Finished;
		if ( h.Payout > 0 ) inv.AddCredits( h.Payout );
	}

	/// <summary>Host: <paramref name="who"/>'s hand as they may see it (the hole card hidden while they're still playing).</summary>
	public BlackjackView Snapshot( Guid who )
	{
		var h = HandOf( who );
		var dealer = h.Dealer.ToList();
		if ( h.Phase == BlackjackPhase.PlayerTurn && dealer.Count > 1 ) dealer[1] = Cards.Hidden;
		return new BlackjackView
		{
			Player = h.Player.ToList(), Dealer = dealer, Phase = h.Phase, Outcome = h.Outcome,
			Bet = h.Bet, Payout = h.Payout, Round = h.Round, Shuffled = h.Shuffled, ShoeLeft = _shoe.Count == 0 ? 1f : ShoeLeft,
		};
	}
}

public enum BlackjackAction { Sync, Deal, Hit, Stand }
