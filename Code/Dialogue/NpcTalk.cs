namespace SpaceBox;

/// <summary>
/// The "Talk" use prompt on an NPC: E starts a face-to-face conversation (<see cref="DialogueSession"/>). Every on-foot
/// NPC gets one on every machine (NpcCharacter.EnsureTalk); it only offers itself while the NPC is calm
/// (<see cref="NpcCharacter.CanTalk"/>) and has no other use (a black market dealer's shop wins).
///
/// Put one on a placed NPC (staff, story characters) to give it its own <see cref="Conversation"/>, name and role.
/// </summary>
[Title( "NPC Talk" ), Category( "SpaceBox" ), Icon( "forum" )]
public class NpcTalk : Interactable
{
	/// <summary>This NPC's own conversation (else one of its kind's is picked).</summary>
	[Property] public Conversation Conversation { get; set; }

	/// <summary>Name shown in the conversation (else a generated one).</summary>
	[Property] public string DisplayName { get; set; }

	/// <summary>Shown under the name, e.g. "Bartender" (else by role).</summary>
	[Property] public string Role { get; set; }

	public NpcTalk()
	{
		Prompt = "Talk";
		Range = 120f;
	}

	public NpcCharacter Npc => _npc.IsValid() ? _npc : _npc = GetComponent<NpcCharacter>();
	NpcCharacter _npc;

	public override bool CanInteract( PlayerCharacter character )
	{
		var npc = Npc;
		if ( !npc.IsValid() || !npc.CanTalk || npc.IsDead || (npc.IsTalking && character?.Talk?.Npc != npc) ) return false;
		if ( character is null || character.InConversation ) return false;
		// Another use on the same body (a dealer's shop) comes first.
		foreach ( var other in GetComponents<Interactable>() )
			if ( other != this && other.Active && other.CanInteract( character ) ) return false;
		return true;
	}

	public override string GetPrompt( PlayerCharacter character ) => Npc.IsValid() ? $"Talk to {Dialogue.NameOf( Npc )}" : "Talk";

	public override void Interact( PlayerCharacter character ) => character.StartConversation( Npc );
}
