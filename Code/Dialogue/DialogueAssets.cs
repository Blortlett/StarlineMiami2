namespace SpaceBox;

/// <summary>Who says a <see cref="BarkPack"/>'s lines or has a <see cref="Conversation"/>. The NPC's current role decides it
/// (see <see cref="NpcCharacter.TalkSpeaker"/>); <see cref="Custom"/> is never picked by role, only named on an
/// <see cref="NpcTalk"/> (staff, story characters).</summary>
public enum DialogueSpeaker { Civilian, Homeless, Police, Gang, Custom }

/// <summary>How a bark is said: colours its speech bubble.</summary>
public enum BarkMood { Neutral, Friendly, Grumpy, Hostile }

/// <summary>When a bark line may be picked, judged on the player it's said to.</summary>
public enum BarkWhen { Always, PlayerWanted, PlayerNotWanted, PlayerArmed, PlayerUnarmed, PlayerHurt }

/// <summary>
/// Loose dialogue as a data asset (<c>.barks</c>, JSON under <c>Assets/dialogue/</c>): the things an NPC of one kind may
/// say out loud as a player walks past. Not aimed at the player and never stops anyone - a speech bubble over the NPC's
/// head for a few seconds. Every pack for a speaker is pooled. See <c>docs/dialogue.md</c>.
/// </summary>
[AssetType( Name = "Bark Pack", Extension = "barks", Category = "SpaceBox" )]
public class BarkPack : GameResource
{
	[Property] public DialogueSpeaker Speaker { get; set; } = DialogueSpeaker.Civilian;
	[Property] public List<BarkLine> Lines { get; set; } = new();
}

public class BarkLine
{
	/// <summary>What's said. <c>{npc}</c> = the speaker's name, <c>{player}</c> = the player's.</summary>
	[Property] public string Text { get; set; }
	[Property] public BarkMood Mood { get; set; } = BarkMood.Neutral;
	[Property] public BarkWhen When { get; set; } = BarkWhen.Always;
	/// <summary>How often it's picked compared with the others (1 = normal).</summary>
	[Property] public float Weight { get; set; } = 1f;
}

/// <summary>
/// Direct dialogue as a data asset (<c>.convo</c>, JSON under <c>Assets/dialogue/</c>): a face-to-face conversation the
/// player starts with E. The player is held in place; the NPC does most of the talking (a node's text, page by page) and
/// the player answers with a choice (mouse or 1-9). The first node is where it starts.
///
/// Every conversation for a speaker is pooled; an NPC of that kind picks one (seeded, so the same person tends to say the
/// same thing). See <c>docs/dialogue.md</c>.
/// </summary>
[AssetType( Name = "Conversation", Extension = "convo", Category = "SpaceBox" )]
public class Conversation : GameResource
{
	[Property] public DialogueSpeaker Speaker { get; set; } = DialogueSpeaker.Civilian;

	/// <summary>How often this one is picked among the speaker's conversations (1 = normal).</summary>
	[Property] public float Weight { get; set; } = 1f;

	/// <summary>Only picked when this condition holds for the player (same syntax as <see cref="DialogueChoice.Condition"/>).
	/// Empty = always.</summary>
	[Property] public string When { get; set; }

	/// <summary>The nodes; the first is the start.</summary>
	[Property] public List<DialogueNode> Nodes { get; set; } = new();

	public DialogueNode Start => Nodes.FirstOrDefault();

	public DialogueNode Node( string id ) => Nodes.FirstOrDefault( n => string.Equals( n.Id, id, System.StringComparison.OrdinalIgnoreCase ) );

	/// <summary>The file name without extension ("civilian_job").</summary>
	public string Id => System.IO.Path.GetFileNameWithoutExtension( ResourcePath ?? ResourceName ?? "" ).ToLowerInvariant();
}

/// <summary>One thing the NPC says, then the player's answers.</summary>
public class DialogueNode
{
	/// <summary>Name choices use to come here (<see cref="DialogueChoice.Next"/>).</summary>
	[Property] public string Id { get; set; }

	/// <summary>The NPC's words. A blank line splits it into pages, shown one at a time (click / Space / E to go on).</summary>
	[Property, TextArea] public string Text { get; set; }

	/// <summary>The player's answers. None = a single "Continue" that ends the conversation.</summary>
	[Property] public List<DialogueChoice> Choices { get; set; } = new();
}

/// <summary>A player answer.</summary>
public class DialogueChoice
{
	[Property] public string Text { get; set; }

	/// <summary>Node to go to. Empty or <c>end</c> = the conversation ends.</summary>
	[Property] public string Next { get; set; }

	/// <summary>
	/// When the choice can be picked (otherwise it's shown greyed out). Empty = always. Space-separated, all must hold:
	/// <c>credits 50</c> (has at least 50 CR) · <c>wanted</c> · <c>!wanted</c> · <c>armed</c> · <c>!armed</c>.
	/// A <c>pay N</c> action implies <c>credits N</c>.
	/// </summary>
	[Property] public string Condition { get; set; }

	/// <summary>
	/// What picking it does, run by the host. Empty = nothing. Semicolon-separated:
	/// <c>pay 20</c> (player pays the NPC) · <c>give 20</c> (player gets credits) · <c>event name</c> (story event for mail
	/// chains, <see cref="MailServer.Fire"/>) · <c>aggro</c> (homeless / alley gang turn on the player) · <c>flee</c>
	/// (a civilian runs off).
	/// </summary>
	[Property] public string Action { get; set; }

	/// <summary>Hide it entirely (instead of greying it out) when <see cref="Condition"/> fails.</summary>
	[Property] public bool HideIfUnavailable { get; set; }
}
