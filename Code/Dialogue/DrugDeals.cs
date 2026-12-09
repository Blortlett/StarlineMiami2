using System;

namespace SpaceBox;

/// <summary>
/// Street drug deals with residents (fictional game content), done through face-to-face conversations.
///
///  - <b>They ask:</b> each time you talk to a resident there's an <see cref="AskChance"/> they open by asking for 1-3 grams of
///    a random drug. Hand it over and they pay <see cref="PriceScale"/>x the dealer's single-gram price (so buying an
///    ounce from a black market dealer and selling it by the gram is where the profit is).
///  - <b>You pitch:</b> every resident conversation gets a "looking to buy?" answer on its first node. <see cref="PitchChance"/>
///    of residents then ask for 1-3 grams the same way; the rest get scared, run off and report you (+1 wanted star).
///
/// The host rolls both outcomes before each conversation (<see cref="NpcCharacter.RollDrugDeal"/>) and syncs them, so the
/// player's machine can build the conversation straight away and the host checks every deal against the same roll
/// (<see cref="PlayerInventory.RequestDrugDeal"/>). The deal nodes are made in code here, not in a .convo, because the drug
/// and the grams change every time.
/// </summary>
public static class DrugDeals
{
	/// <summary>Chance a resident opens a conversation by asking for drugs.</summary>
	public static float AskChance = 0.4f;
	/// <summary>Chance a resident you offer drugs to wants some (else they're scared off and report you).</summary>
	public static float PitchChance = 0.5f;
	/// <summary>What a resident pays per gram, as a multiple of the dealer's single-gram price.</summary>
	public static float PriceScale = 1.5f;
	public const int MinGrams = 1, MaxGrams = 3;

	/// <summary>Choice actions the session sends to <see cref="PlayerInventory.RequestDrugDeal"/> instead of the .convo path.</summary>
	public const string SellAction = "drug_sell", PitchAction = "drug_pitch";

	public static IEnumerable<ItemDefinition> Drugs => new[] { Items.AlienCloves, Items.SpaceRocks, Items.MoonJuice }.Where( d => d is not null );

	/// <summary>The drug at <paramref name="path"/>, or null (empty path, or not a drug).</summary>
	public static ItemDefinition Drug( string path ) => string.IsNullOrEmpty( path ) ? null : Items.Get( path ) is { IsDrug: true } d ? d : null;

	/// <summary>Credits a resident pays for <paramref name="grams"/> of <paramref name="drug"/>.</summary>
	public static int Price( ItemDefinition drug, int grams ) => drug is null ? 0 : (int)MathF.Round( drug.BuyPrice * PriceScale * grams );

	/// <summary>A random drug and amount, or (null, 0) if no drug items are loaded.</summary>
	public static (string Path, int Grams) Roll( Random rng )
	{
		var drugs = Drugs.ToList();
		if ( drugs.Count == 0 ) return (null, 0);
		return (drugs[rng.Next( drugs.Count )].ResourcePath, rng.Next( MinGrams, MaxGrams + 1 ));
	}

	static string Pick( string[] lines, int seed ) => lines[(int)((uint)seed % (uint)lines.Length)];

	static readonly string[] AskOpen =
	{
		"Hey... hey. You look like someone who knows people.\n\nI need {want}. I'll pay {price} CR, no haggling.",
		"Psst. Don't look at me, look at the wall.\n\nYou holding? I need {want}. {price} CR, cash, right now.",
		"Long shift. Longer week. You wouldn't happen to have {want} on you?\n\nI can do {price} CR.",
		"Okay, I'll just say it. {want}. {price} CR. Yes or no?",
	};

	static readonly string[] PitchYes =
	{
		"...Keep your voice down.\n\nYeah, alright. {want}. I'll give you {price} CR for it.",
		"Funny you should ask. I could use {want}.\n\n{price} CR sound fair?",
		"You didn't hear this from me. {want}, and I'll pay {price} CR.",
	};

	static readonly string[] PitchNo =
	{
		"What?! No! Get away from me - SECURITY!",
		"Are you serious? I've got kids in this hall! I'm calling the police!",
		"Oh no. No no no. I'm reporting you, creep!",
	};

	static readonly string[] Thanks =
	{
		"Pleasure doing business. We never met.",
		"Lifesaver. Don't tell anyone where you got the credits.",
		"Good stuff. Same time next week, maybe.",
	};

	static readonly string[] Declined =
	{
		"Your loss. Forget I said anything.",
		"Fine. Didn't want to owe you anyway.",
		"Right. We never talked.",
	};

	/// <summary>"3 g of Space Rocks".</summary>
	public static string Want( ItemDefinition drug, int grams ) => $"{grams} g of {drug?.DisplayName ?? "something"}";

	static string Fill( string text, ItemDefinition drug, int grams ) =>
		text.Replace( "{want}", Want( drug, grams ) ).Replace( "{price}", Price( drug, grams ).ToString( "N0" ) );

	/// <summary>The "sell" answer: greyed out until the player has the grams.</summary>
	static DialogueChoice SellChoice( ItemDefinition drug, int grams ) => new()
	{
		Text = $"Hand over {Want( drug, grams )}. [+{Price( drug, grams ):N0} CR]",
		Next = "drug_done",
		Condition = $"has {drug.ResourcePath} {grams}",
		Action = SellAction,
	};

	static List<DialogueNode> DealEnd( int seed ) => new()
	{
		new DialogueNode { Id = "drug_done", Text = Pick( Thanks, seed ) },
		new DialogueNode { Id = "drug_no", Text = Pick( Declined, seed + 1 ) },
	};

	/// <summary>
	/// The conversation the player gets with <paramref name="npc"/> (client), given the one <see cref="Dialogue.PickConversation"/>
	/// chose: a resident asking for drugs replaces it; any other resident's gets the "looking to buy?" answer added.
	/// </summary>
	public static Conversation Wrap( NpcCharacter npc, Conversation convo, int seed )
	{
		if ( !npc.IsValid() || npc.TalkSpeaker != DialogueSpeaker.Civilian || npc.GetComponent<NpcTalk>()?.Conversation is not null ) return convo;

		// They ask first.
		if ( DrugDeals.Drug( npc.DrugAskItem ) is ItemDefinition ask && npc.DrugAskGrams > 0 )
		{
			var nodes = new List<DialogueNode>
			{
				new()
				{
					Id = "drug_ask",
					Text = Fill( Pick( AskOpen, seed ), ask, npc.DrugAskGrams ),
					Choices = new()
					{
						SellChoice( ask, npc.DrugAskGrams ),
						new DialogueChoice { Text = "Not today.", Next = "drug_no" },
					},
				},
			};
			nodes.AddRange( DealEnd( seed ) );
			return new Conversation { Speaker = DialogueSpeaker.Civilian, Nodes = nodes };
		}

		if ( convo?.Start is not DialogueNode start ) return convo;

		// You pitch: add the answer to their opening, then either a buyer or a scared resident.
		var pitched = DrugDeals.Drug( npc.PitchItem ) is ItemDefinition want && npc.PitchGrams > 0
			? new DialogueNode
			{
				Id = "drug_pitch",
				Text = Fill( Pick( PitchYes, seed ), want, npc.PitchGrams ),
				Choices = new()
				{
					SellChoice( want, npc.PitchGrams ),
					new DialogueChoice { Text = "On second thought, no.", Next = "drug_no" },
				},
			}
			: new DialogueNode { Id = "drug_pitch", Text = Pick( PitchNo, seed ) };

		var opening = new DialogueNode
		{
			Id = start.Id,
			Text = start.Text,
			Choices = start.Choices.Append( new DialogueChoice { Text = "[Quietly] Looking to buy anything?", Next = "drug_pitch", Action = PitchAction } ).ToList(),
		};
		var all = new List<DialogueNode> { opening };
		all.AddRange( convo.Nodes.Skip( 1 ) );
		all.Add( pitched );
		all.AddRange( DealEnd( seed ) );
		return new Conversation { Speaker = convo.Speaker, Weight = convo.Weight, When = convo.When, Nodes = all };
	}
}

public partial class NpcCharacter
{
	/// <summary>The drug (item path) this resident asks for when you next talk to it; empty = it won't ask.</summary>
	[Sync( SyncFlags.FromHost )] public string DrugAskItem { get; private set; }
	[Sync( SyncFlags.FromHost )] public int DrugAskGrams { get; private set; }

	/// <summary>What this resident wants if you offer it drugs; empty = it gets scared and reports you.</summary>
	[Sync( SyncFlags.FromHost )] public string PitchItem { get; private set; }
	[Sync( SyncFlags.FromHost )] public int PitchGrams { get; private set; }

	bool _drugRolled;
	bool _drugPitched;

	/// <summary>Host: roll the next conversation's deal (once per conversation; called while it isn't talking).</summary>
	void RollDrugDeal()
	{
		if ( _drugRolled || IsTalking ) return;
		_drugRolled = true;
		_drugPitched = false;
		var rng = Random.Shared;
		(DrugAskItem, DrugAskGrams) = rng.Float() < DrugDeals.AskChance ? DrugDeals.Roll( rng ) : (null, 0);
		(PitchItem, PitchGrams) = rng.Float() < DrugDeals.PitchChance ? DrugDeals.Roll( rng ) : (null, 0);
	}

	/// <summary>Host, for tests: set the next conversation's deal outright.</summary>
	public void SetDrugDeal( string askItem, int askGrams, string pitchItem, int pitchGrams )
	{
		_drugRolled = true;
		_drugPitched = false;
		(DrugAskItem, DrugAskGrams, PitchItem, PitchGrams) = (askItem, askGrams, pitchItem, pitchGrams);
	}

	/// <summary>Host: <paramref name="p"/> (in a conversation with this NPC) sells it drugs or offers to. False if refused.</summary>
	public bool HostDrugDeal( PlayerCharacter p, PlayerInventory inv, string action )
	{
		if ( TalkPartner != p || TalkSpeaker != DialogueSpeaker.Civilian || inv is null ) return false;

		if ( action == DrugDeals.PitchAction )
		{
			if ( _drugPitched || !string.IsNullOrEmpty( DrugAskItem ) ) return false;
			_drugPitched = true;
			if ( !string.IsNullOrEmpty( PitchItem ) ) return true;

			// Scared: report the player and run.
			var wanted = inv.GetComponent<Wanted>();
			if ( wanted is not null )
			{
				wanted.Raise( wanted.Stars + 1, "a resident reported you for dealing" );
				inv.Notify( "A resident reported you for dealing!", true );
			}
			DialogueFlee( p );
			return true;
		}

		if ( action != DrugDeals.SellAction ) return false;
		bool asked = !string.IsNullOrEmpty( DrugAskItem );
		if ( !asked && !_drugPitched ) return false;
		var drug = DrugDeals.Drug( asked ? DrugAskItem : PitchItem );
		int grams = asked ? DrugAskGrams : PitchGrams;
		if ( drug is null || grams <= 0 ) return false;
		if ( !inv.Remove( drug, grams ) ) { inv.Notify( $"You don't have {DrugDeals.Want( drug, grams )}", true ); return false; }

		int pay = DrugDeals.Price( drug, grams );
		inv.AddCredits( pay );
		inv.Notify( $"Sold {DrugDeals.Want( drug, grams )}  +{pay:N0} CR" );
		DrugAskItem = null; DrugAskGrams = 0; PitchItem = null; PitchGrams = 0;   // one sale per conversation
		return true;
	}
}

public partial class PlayerInventory
{
	/// <summary>The player sells drugs to (or offers them to) the resident they're talking to (<see cref="DrugDeals"/>).</summary>
	[Rpc.Host]
	public void RequestDrugDeal( GameObject npcObject, string action )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var npc = npcObject?.GetComponent<NpcCharacter>();
		var me = Body;
		if ( !NearNpc( npc ) || npc.TalkPartner != me ) return;
		npc.KeepTalking();
		npc.HostDrugDeal( me, this, action );
	}
}
