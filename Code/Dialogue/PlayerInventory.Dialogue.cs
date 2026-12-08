namespace SpaceBox;

/// <summary>Face-to-face conversations, host side (see <see cref="DialogueSession"/>).</summary>
public partial class PlayerInventory
{
	/// <summary>Is the caller's character close enough to <paramref name="npc"/> to be talking to it (with slack for lag)?</summary>
	bool NearNpc( NpcCharacter npc )
	{
		var ch = Body;
		if ( !ch.IsValid() || !npc.IsValid() || ch.IsEva || ch.Ship != npc.Ship ) return false;
		return new Vector2( ch.LocalPosition.x - npc.LocalPosition.x, ch.LocalPosition.y - npc.LocalPosition.y ).Length < 360f;
	}

	/// <summary>Start (hold the NPC still, facing you) or end a conversation. If the NPC won't talk the player's
	/// conversation is ended (<see cref="TalkRefused"/>).</summary>
	[Rpc.Host]
	public void RequestTalk( GameObject npcObject, bool start )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var npc = npcObject?.GetComponent<NpcCharacter>();
		if ( !npc.IsValid() ) return;
		if ( !start ) { npc.HostTalk( Body, false ); return; }
		if ( !NearNpc( npc ) || !npc.HostTalk( Body, true ) ) TalkRefused( npcObject );
	}

	/// <summary>Owner: the NPC wouldn't talk after all (someone else got there first, it was just hurt...).</summary>
	[Rpc.Owner]
	void TalkRefused( GameObject npcObject )
	{
		var ch = PlayerCharacter.Local;
		if ( ch?.Talk?.Npc?.GameObject == npcObject ) ch.EndConversation();
	}

	/// <summary>The player picked answer <paramref name="choice"/> at node <paramref name="nodeId"/> of
	/// <paramref name="convoPath"/>: run its action (checked again here).</summary>
	[Rpc.Host]
	public void RequestDialogueChoice( GameObject npcObject, string convoPath, string nodeId, int choice )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var npc = npcObject?.GetComponent<NpcCharacter>();
		var me = Body;
		if ( !NearNpc( npc ) || npc.TalkPartner != me ) return;
		npc.KeepTalking();
		var convo = ResourceLibrary.Get<Conversation>( convoPath );
		var node = string.IsNullOrEmpty( nodeId ) ? convo?.Start : convo?.Node( nodeId );
		if ( node is null || choice < 0 || choice >= node.Choices.Count ) return;
		Dialogue.RunActions( node.Choices[choice], me, npc, this );
	}
}
