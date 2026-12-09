using System;

namespace SpaceBox;

/// <summary>
/// A face-to-face conversation the local player is in (<see cref="PlayerCharacter.Talk"/>; drawn by DialoguePanel).
/// Runs on the player's own machine: it walks the <see cref="Conversation"/>'s nodes page by page, the player answers by
/// click or 1-9, and each answer's action is sent to the host (<see cref="PlayerInventory.RequestDialogueChoice"/>), which
/// checks it again before paying out or turning the NPC hostile.
/// </summary>
public sealed class DialogueSession
{
	public NpcCharacter Npc { get; }
	public PlayerCharacter Player { get; }
	public Conversation Convo { get; }
	/// <summary>The .convo it came from (the host looks answers up in it); null for one made in code (<see cref="DrugDeals"/>).</summary>
	public string ConvoPath { get; }
	public string Name { get; }
	public string Role { get; }

	public DialogueNode Node { get; private set; }
	/// <summary>The current node's pages (its text split at blank lines), already formatted.</summary>
	public string[] Pages { get; private set; } = Array.Empty<string>();
	public int Page { get; private set; }
	public string PageText => Page < Pages.Length ? Pages[Page] : "";
	public bool OnLastPage => Page >= Pages.Length - 1;

	/// <summary>Seconds since the current page started (the panel types it out).</summary>
	public RealTimeSince PageAge { get; private set; }
	/// <summary>Seconds since the conversation started (the panel ignores the E that opened it).</summary>
	public RealTimeSince Age { get; } = 0f;

	/// <summary>Bumped on every change (for the panel's BuildHash).</summary>
	public int Version { get; private set; }

	public bool Ended { get; private set; }

	/// <summary>Characters a second the text types out at.</summary>
	public const float TypeSpeed = 55f;
	float _skipTo = -1f;

	/// <summary>How much of the page is shown (0..1 chars typed out).</summary>
	public int TypedChars => _skipTo >= 0f ? PageText.Length : Math.Min( PageText.Length, (int)(PageAge * TypeSpeed) );
	public bool Typing => TypedChars < PageText.Length;

	public record Option( int Index, DialogueChoice Choice, string Text, string Blocked );

	/// <summary>The answers on offer (only on the last page, once it's typed out). A node with none offers "[Leave]".</summary>
	public List<Option> Options { get; private set; } = new();

	DialogueSession( PlayerCharacter player, NpcCharacter npc, Conversation convo, string convoPath )
	{
		Player = player;
		Npc = npc;
		Convo = convo;
		ConvoPath = convoPath;
		Name = Dialogue.NameOf( npc );
		Role = Dialogue.RoleOf( npc );
		Go( convo.Start );
	}

	/// <summary>How many times this machine has talked to each NPC (so a second chat can differ).</summary>
	static readonly Dictionary<Guid, int> _talks = new();

	/// <summary>A conversation with <paramref name="npc"/>, or null if it has nothing to say.</summary>
	public static DialogueSession Begin( PlayerCharacter player, NpcCharacter npc )
	{
		if ( !player.IsValid() || !npc.IsValid() ) return null;
		_talks.TryGetValue( npc.GameObject.Id, out var n );
		_talks[npc.GameObject.Id] = n + 1;
		int seed = Interactable.StableHash( npc.GameObject.Id.ToString() ) + n * 7919;
		var picked = Dialogue.PickConversation( npc, player, seed );
		var convo = DrugDeals.Wrap( npc, picked, seed );   // residents: drug deals added (or asked for outright)
		return convo is null ? null : new DialogueSession( player, npc, convo, convo.Start?.Id == "drug_ask" ? null : picked?.ResourcePath );
	}

	void Go( DialogueNode node )
	{
		if ( node is null ) { End(); return; }
		Node = node;
		var text = Dialogue.Format( node.Text, Npc, Player ).Replace( "\r", "" );
		Pages = text.Split( "\n\n", StringSplitOptions.RemoveEmptyEntries ).Select( p => p.Trim() ).Where( p => p.Length > 0 ).ToArray();
		if ( Pages.Length == 0 ) Pages = new[] { "..." };
		Page = 0;
		StartPage();
	}

	void StartPage()
	{
		PageAge = 0f;
		_skipTo = -1f;
		Options = new();
		Version++;
	}

	/// <summary>Every frame (PlayerCharacter): once the last page is typed out, put up the answers.</summary>
	public void Tick()
	{
		if ( Ended || !OnLastPage || Typing || Options.Count > 0 ) return;
		if ( Node.Choices.Count == 0 ) Options = new() { new Option( -1, null, "[Leave]", null ) };
		else
		{
			for ( int i = 0; i < Node.Choices.Count; i++ )
			{
				var c = Node.Choices[i];
				var blocked = Dialogue.ChoiceBlocked( c, Player, Npc );
				if ( blocked is not null && c.HideIfUnavailable ) continue;
				Options.Add( new Option( i, c, Dialogue.Format( c.Text, Npc, Player ), blocked ) );
			}
			if ( Options.Count == 0 ) Options.Add( new Option( -1, null, "[Leave]", null ) );
		}
		Version++;
	}

	/// <summary>Click / Space / E: finish typing the page, else on to the next page.</summary>
	public void Advance()
	{
		if ( Ended ) return;
		if ( Typing ) { _skipTo = 1f; Version++; return; }
		if ( !OnLastPage ) { Page++; StartPage(); }
	}

	/// <summary>Pick the <paramref name="n"/>th answer on offer (0-based, as numbered on screen).</summary>
	public void Choose( int n )
	{
		if ( Ended || n < 0 || n >= Options.Count ) return;
		var o = Options[n];
		if ( o.Blocked is not null ) { Toast.Warn( o.Blocked ); return; }
		if ( o.Choice is null ) { End(); return; }

		// Always sent: the host runs any action, and it keeps the NPC held. Drug deals have their own request.
		var inv = Player.Player?.Inventory;
		var action = o.Choice.Action?.Trim();
		if ( action is DrugDeals.SellAction or DrugDeals.PitchAction ) inv?.RequestDrugDeal( Npc.GameObject, action );
		else if ( !string.IsNullOrEmpty( ConvoPath ) && Node.Id?.StartsWith( "drug_" ) != true ) inv?.RequestDialogueChoice( Npc.GameObject, ConvoPath, Node.Id ?? "", o.Index );

		var next = o.Choice.Next?.Trim();
		if ( string.IsNullOrEmpty( next ) || next.Equals( "end", StringComparison.OrdinalIgnoreCase ) ) End();
		else if ( Convo.Node( next ) is DialogueNode node ) Go( node );
		else { Log.Warning( $"Dialogue {Convo.Id}: no node '{next}'" ); End(); }
	}

	/// <summary>Over: the player lets go of the NPC (PlayerCharacter clears <see cref="PlayerCharacter.Talk"/>).</summary>
	public void End()
	{
		if ( Ended ) return;
		Ended = true;
		Version++;
	}
}
