using System;

namespace SpaceBox;

/// <summary>
/// The NPC's side of dialogue.
///
/// <b>Loose (barks):</b> the host notices a player coming within <see cref="Dialogue.BarkRange"/>; each walk-past rolls
/// <see cref="Dialogue.BarkChance"/> once (cooldowns per NPC and per player) and, on a hit, picks a line from the
/// speaker's <see cref="BarkPack"/>s and broadcasts it. Every machine shows it as a bubble (<see cref="BarkText"/>, drawn by
/// SpeechBubbles). A standing NPC turns to the player as it speaks; a walking one keeps walking.
///
/// <b>Direct:</b> a player in a conversation (<see cref="DialogueSession"/>) asks the host to hold this NPC
/// (<see cref="PlayerInventory.RequestTalk"/>): while <see cref="TalkPartner"/> is set its brain is paused and it stands
/// facing them. Hurting it, the player walking off or the player dying lets it go.
///
/// Who it is for dialogue (<see cref="TalkSpeaker"/>) and whether it will talk now (<see cref="CanTalk"/>) are worked out
/// by the host from its role and synced, so clients' Talk prompts agree.
/// </summary>
public partial class NpcCharacter
{
	/// <summary>What kind of speaker it is (picks its bark packs and conversations).</summary>
	[Sync( SyncFlags.FromHost )] public DialogueSpeaker TalkSpeaker { get; private set; }

	/// <summary>Calm enough to talk to or bark (not fleeing, fighting, dead...).</summary>
	[Sync( SyncFlags.FromHost )] public bool CanTalk { get; private set; }

	/// <summary>Held in a conversation (by anyone).</summary>
	[Sync( SyncFlags.FromHost )] public bool IsTalking { get; private set; }

	/// <summary>Host: the player it's in a conversation with.</summary>
	public PlayerCharacter TalkPartner { get; private set; }

	/// <summary>The current bark (every machine), shown until <see cref="BarkAge"/> passes <see cref="BarkDuration"/>.</summary>
	public string BarkText { get; private set; }
	public BarkMood BarkMood { get; private set; }
	public RealTimeSince BarkAge { get; private set; }
	public float BarkDuration { get; private set; }
	public bool HasBark => !string.IsNullOrEmpty( BarkText ) && BarkAge < BarkDuration && !IsDead;

	TimeUntil _nextBarkCheck;
	TimeUntil _barkCooldown;
	TimeUntil _talkTimeout;
	readonly HashSet<PlayerCharacter> _barkNear = new();
	static readonly Dictionary<Guid, RealTimeSince> _lastBarkAt = new();
	NpcTalk _talk;

	/// <summary>Every machine: every on-foot NPC gets a (local) Talk interactable.</summary>
	void EnsureTalk()
	{
		if ( _talk.IsValid() || IsEva || IsCaptain ) return;
		_talk = GetComponent<NpcTalk>() ?? Components.Create<NpcTalk>();
	}

	/// <summary>Host: whether it'll talk now, and as whom.</summary>
	void UpdateTalkState()
	{
		var own = _talk.IsValid() ? _talk : GetComponent<NpcTalk>();
		var speaker = TalkSpeaker;
		bool can = false;
		if ( IsDead || Health <= 0f || IsEva || IsCaptain || IsHostile ) can = false;
		else if ( IsPolice ) { speaker = DialogueSpeaker.Police; can = !IsPoliceChasing; }
		else if ( IsCrew ) { speaker = DialogueSpeaker.Gang; can = !IsCrewFighting; }
		else if ( IsHomeless ) { speaker = DialogueSpeaker.Homeless; can = Civ == CivRole.Home; }
		else if ( IsCivilian ) { speaker = DialogueSpeaker.Civilian; can = Civ is CivRole.Home or CivRole.Loiter or CivRole.Walker; }
		else if ( IsTaxiDriver ) { speaker = DialogueSpeaker.Custom; can = true; }
		else if ( own?.Conversation is not null ) { speaker = own.Conversation.Speaker; can = true; }   // a placed NPC with its own talk
		TalkSpeaker = speaker;
		CanTalk = can;
		if ( speaker == DialogueSpeaker.Civilian ) RollDrugDeal();   // what the next conversation's drug deal will be
	}

	/// <summary>Host, every frame before the brain: update talk state, maybe bark, and hold still while in a conversation.
	/// True if it's talking (the brain is skipped).</summary>
	bool DialogueUpdate( float dt )
	{
		UpdateTalkState();

		if ( TalkPartner is not null )
		{
			var p = TalkPartner;
			bool keep = p.IsValid() && p.Health > 0f && p.IsOnFoot && !p.IsEva && p.Ship == Ship && CanTalk && _talkTimeout > 0f
				&& (new Vector2( p.LocalPosition.x, p.LocalPosition.y ) - Me2).Length < 400f;
			if ( keep )
			{
				Stand( dt );
				Face( new Vector2( p.LocalPosition.x, p.LocalPosition.y ) - Me2, dt, 8f );
				return true;
			}
			EndTalk();
		}

		BarkUpdate();
		return false;
	}

	// ───────────────────────────── Direct ─────────────────────────────

	/// <summary>Host: <paramref name="p"/> starts (or ends) a conversation with this NPC. False if it won't talk (busy
	/// with someone else, not calm).</summary>
	public bool HostTalk( PlayerCharacter p, bool start )
	{
		if ( !start )
		{
			if ( TalkPartner == p ) EndTalk();
			return true;
		}
		UpdateTalkState();
		if ( !CanTalk || (TalkPartner.IsValid() && TalkPartner != p) ) return false;
		TalkPartner = p;
		IsTalking = true;
		_talkTimeout = 180f;
		BarkText = null;
		return true;
	}

	/// <summary>Host: the conversation is still going (a choice was made).</summary>
	public void KeepTalking() => _talkTimeout = 180f;

	void EndTalk()
	{
		TalkPartner = null;
		IsTalking = false;
		_drugRolled = false;   // a fresh roll for the next conversation
	}

	/// <summary>Host (dialogue action <c>aggro</c>): homeless and alley crews turn on the player.</summary>
	public void DialogueAggro( PlayerCharacter p )
	{
		EndTalk();
		if ( !p.IsValid() ) return;
		if ( IsCrew ) Crew.Aggro( p );
		else if ( IsHomeless ) StartAggro( p );
		UpdateTalkState();
	}

	/// <summary>Host (dialogue action <c>flee</c>): a civilian runs off from the player.</summary>
	public void DialogueFlee( PlayerCharacter p )
	{
		EndTalk();
		if ( !IsCivilian || IsHomeless || !p.IsValid() ) return;
		StartFlee( new Vector2( p.LocalPosition.x, p.LocalPosition.y ) );
		UpdateTalkState();
	}

	// ───────────────────────────── Loose ─────────────────────────────

	void BarkUpdate()
	{
		if ( !CanTalk || IsTalking || _nextBarkCheck > 0f || !Ship.IsValid() ) return;
		_nextBarkCheck = 0.3f + Random.Shared.Float( 0f, 0.15f );

		_barkNear.RemoveWhere( p => !p.IsValid() );
		var me = Me2;
		foreach ( var c in CharacterBase.All )
		{
			if ( c is not PlayerCharacter p || !p.IsValid() || p.Ship != Ship || p.IsEva || !p.IsOnFoot || p.Health <= 0f ) continue;
			float d = (new Vector2( p.LocalPosition.x, p.LocalPosition.y ) - me).Length;
			if ( d > Dialogue.BarkRange * 1.4f ) { _barkNear.Remove( p ); continue; }
			if ( d > Dialogue.BarkRange || !_barkNear.Add( p ) ) continue;   // one roll per walk-past

			if ( _barkCooldown > 0f || p.InConversation ) continue;
			if ( _lastBarkAt.TryGetValue( p.GameObject.Id, out var since ) && since < Dialogue.BarkGapPerPlayer ) continue;
			if ( Random.Shared.Float() >= Dialogue.BarkChance( TalkSpeaker ) ) continue;
			if ( Dialogue.PickBark( TalkSpeaker, p, Random.Shared ) is not BarkLine line ) continue;

			_barkCooldown = Dialogue.BarkCooldown * Random.Shared.Float( 0.8f, 1.3f );
			_lastBarkAt[p.GameObject.Id] = 0f;
			// Standing about: turn to them as it speaks (a walker keeps walking).
			if ( LocalVelocity.Length < 20f )
			{
				var to = new Vector2( p.LocalPosition.x, p.LocalPosition.y ) - me;
				LocalRotation = Rotation.FromYaw( MathF.Atan2( to.y, to.x ).RadianToDegree() );
			}
			Bark( Dialogue.Format( line.Text, this, p ), line.Mood );
			break;
		}
	}

	/// <summary>Say something out loud (every machine shows the bubble). Host only; tests may call it directly.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void Bark( string text, BarkMood mood )
	{
		BarkText = text;
		BarkMood = mood;
		BarkAge = 0f;
		BarkDuration = Dialogue.BubbleTime( text );
	}
}
