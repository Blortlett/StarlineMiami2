// Dialogue: loose barks and face-to-face conversations. Run in PLAY MODE (Station start, offline or as host).
// Expect:
//  - bark packs and conversations are loaded for civilians, homeless, police and gangs;
//  - slum civilians / homeless / police / alley crew are calm talkers (CanTalk) with the right TalkSpeaker;
//  - walking up to a civilian with the bark chance forced sets off a bark (a bubble: HasBark) once per walk-past;
//  - E-ing a civilian starts a conversation: the player is held (MenuOpen/Typing), the NPC stops and faces you;
//  - paging and answering ends it and lets the NPC go;
//  - a homeless "pay 5" answer takes exactly 5 CR;
//  - a gang "aggro" answer turns the crew on you (CanTalk off, crew fighting);
//  - finally a conversation is left open with a civilian for a screenshot.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var me = SpaceBox.PlayerCharacter.Local;
var inv = SpaceBox.PlayerInventory.Local;
var lines = new System.Collections.Generic.List<string>();
var fails = new System.Collections.Generic.List<string>();
if ( me is null ) return "Need play mode";
if ( me.InConversation ) me.EndConversation();

var packs = SpaceBox.Dialogue.BarkPacks.ToList();
var convos = SpaceBox.Dialogue.Conversations.ToList();
lines.Add( $"bark packs {packs.Count} ({packs.Sum( p => p.Lines.Count )} lines), conversations {convos.Count}" );
foreach ( var sp in new[] { SpaceBox.DialogueSpeaker.Civilian, SpaceBox.DialogueSpeaker.Homeless, SpaceBox.DialogueSpeaker.Police, SpaceBox.DialogueSpeaker.Gang } )
{
	if ( !packs.Any( p => p.Speaker == sp && p.Lines.Count > 0 ) ) fails.Add( $"no barks for {sp}" );
	if ( !convos.Any( c => c.Speaker == sp ) ) fails.Add( $"no conversations for {sp}" );
}
if ( packs.Count == 0 ) { lines.Add( "FAIL: no dialogue assets loaded (new asset types need an editor restart)" ); return string.Join( "\n", lines ); }

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
await GameTask.DelayRealtimeSeconds( 8f );
var station = me.Ship;
var spawner = scene.GetAllComponents<SpaceBox.CivilianSpawner>().First();
var npcs = SpaceBox.CharacterBase.All.OfType<SpaceBox.NpcCharacter>().Where( n => n.IsValid() && n.Ship == station && !n.IsDead ).ToList();
Vector2 Me2() => new Vector2( me.LocalPosition.x, me.LocalPosition.y );
Vector2 P2( SpaceBox.NpcCharacter n ) => new Vector2( n.LocalPosition.x, n.LocalPosition.y );

int Count( System.Func<SpaceBox.NpcCharacter, bool> f ) => npcs.Count( f );
lines.Add( $"talkers: civ {Count( n => n.CanTalk && n.TalkSpeaker == SpaceBox.DialogueSpeaker.Civilian )}, homeless {Count( n => n.CanTalk && n.TalkSpeaker == SpaceBox.DialogueSpeaker.Homeless )}, police {Count( n => n.CanTalk && n.TalkSpeaker == SpaceBox.DialogueSpeaker.Police )}, gang {Count( n => n.CanTalk && n.TalkSpeaker == SpaceBox.DialogueSpeaker.Gang )}" );
if ( npcs.Any( n => n.IsHomeless && n.TalkSpeaker != SpaceBox.DialogueSpeaker.Homeless && n.CanTalk ) ) fails.Add( "homeless talking as something else" );
if ( npcs.Any( n => n.IsCrew && n.CanTalk && n.TalkSpeaker != SpaceBox.DialogueSpeaker.Gang ) ) fails.Add( "crew talking as something else" );

// Put the player right next to an NPC (on its road side) and wait a moment.
async System.Threading.Tasks.Task StandBy( SpaceBox.NpcCharacter n, float gap )
{
	var p = P2( n );
	var away = (new Vector2( 0, 0 ) - p).Normal;   // towards the station centre (roughly the road for a slum NPC)
	var at = p + away * gap;
	me.LocalPosition = new Vector3( at.x, at.y, me.LocalPosition.z );
	await GameTask.DelayRealtimeSeconds( 0.6f );
}

// ── Barks: force the chance; first walk away (clear the walk-past), then up close.
SpaceBox.Dialogue.BarkChanceScale = 100f;
var civ = npcs.Where( n => n.IsCivilian && !n.IsHomeless && n.CanTalk && n.Civ == SpaceBox.NpcCharacter.CivRole.Loiter ).OrderBy( n => (P2( n ) - Me2()).Length ).FirstOrDefault()
	?? npcs.Where( n => n.IsCivilian && !n.IsHomeless && n.CanTalk ).OrderBy( n => (P2( n ) - Me2()).Length ).FirstOrDefault();
if ( civ is null ) fails.Add( "no calm civilian found" );
else
{
	await StandBy( civ, 900f );
	await StandBy( civ, 120f );
	await GameTask.DelayRealtimeSeconds( 0.8f );
	lines.Add( $"bark from {SpaceBox.Dialogue.NameOf( civ )}: {(civ.HasBark ? $"\"{civ.BarkText}\" ({civ.BarkMood})" : "none")}" );
	if ( !civ.HasBark ) fails.Add( "no bark with chance forced" );
}
SpaceBox.Dialogue.BarkChanceScale = 1f;

// ── Conversation with the civilian.
if ( civ is not null )
{
	await StandBy( civ, 90f );
	var talk = civ.GetComponent<SpaceBox.NpcTalk>();
	if ( talk is null ) fails.Add( "civilian has no NpcTalk" );
	else
	{
		lines.Add( $"prompt: {talk.GetPrompt( me )} (can {talk.CanInteract( me )})" );
		talk.Interact( me );
		await GameTask.DelayRealtimeSeconds( 1.2f );
		var s = me.Talk;
		if ( s is null ) fails.Add( "no conversation started" );
		else
		{
			lines.Add( $"convo {s.Convo.Id} with {s.Name} ({s.Role}): \"{s.PageText}\"" );
			if ( !me.MenuOpen || !me.Typing ) fails.Add( "player not held (MenuOpen/Typing)" );
			if ( !civ.IsTalking ) fails.Add( "NPC not marked talking" );
			if ( civ.LocalVelocity.Length > 5f ) fails.Add( $"NPC still moving ({civ.LocalVelocity.Length:0})" );
			var face = civ.LocalRotation.Forward; var toMe = (Me2() - P2( civ )).Normal;
			if ( new Vector2( face.x, face.y ).Normal.Dot( toMe ) < 0.8f ) fails.Add( "NPC not facing the player" );
			// Walk the conversation: skip typing, page on, always take the first answer.
			int steps = 0;
			while ( me.Talk is not null && steps++ < 40 )
			{
				s.Advance(); s.Advance();
				s.Tick();
				if ( s.Options.Count > 0 ) { lines.Add( $"  > {s.Options[0].Text}" ); s.Choose( 0 ); }
				await GameTask.DelayRealtimeSeconds( 0.1f );
			}
			if ( me.Talk is not null ) fails.Add( "conversation never ended" );
			await GameTask.DelayRealtimeSeconds( 0.3f );
			if ( civ.IsTalking ) fails.Add( "NPC still held after the end" );
		}
	}
}

// ── Homeless: pay 5.
var bum = npcs.Where( n => n.IsHomeless && n.CanTalk ).OrderBy( n => (P2( n ) - Me2()).Length ).FirstOrDefault();
if ( bum is null ) lines.Add( "no calm homeless to test" );
else
{
	foreach ( var h in npcs.Where( n => n.IsHomeless ) ) h.HomelessAggroChance = 0f;
	inv.AddCredits( 500 - inv.Credits );
	await StandBy( bum, 70f );
	me.StartConversation( bum );
	await GameTask.DelayRealtimeSeconds( 0.5f );
	var s = me.Talk;
	var pay = s?.Convo.Nodes.SelectMany( n => n.Choices ).Any( c => c.Action == "pay 5" ) == true;
	if ( s is null ) fails.Add( "homeless conversation didn't start" );
	else
	{
		lines.Add( $"homeless convo {s.Convo.Id} with {s.Name}" );
		// Page to the answers and pick the pay one if it's on the first node.
		s.Advance(); s.Advance(); s.Advance(); s.Advance(); s.Tick();
		int idx = s.Options.FindIndex( o => o.Choice?.Action == "pay 5" );
		if ( idx >= 0 )
		{
			s.Choose( idx );
			await GameTask.DelayRealtimeSeconds( 0.3f );
			lines.Add( $"paid: credits {inv.Credits}" );
			if ( inv.Credits != 495 ) fails.Add( $"pay 5 left {inv.Credits} CR (want 495)" );
		}
		else lines.Add( "no pay answer on the first node" );
		me.EndConversation();
	}
}

// ── Gang: aggro answer.
var crew = npcs.Where( n => n.IsCrew && n.CanTalk && string.IsNullOrEmpty( n.NetDealer ) ).OrderBy( n => (P2( n ) - Me2()).Length ).FirstOrDefault();
var toll = convos.FirstOrDefault( c => c.Id == "gang_toll" );
if ( crew is null || toll is null ) lines.Add( "no crew member / gang_toll to test" );
else
{
	await StandBy( crew, 80f );
	me.StartConversation( crew );
	await GameTask.DelayRealtimeSeconds( 0.4f );
	if ( me.Talk is null ) fails.Add( "gang conversation didn't start" );
	else
	{
		// Run the aggro action as the host would.
		var refuse = toll.Node( "refuse" );
		inv.RequestDialogueChoice( crew.GameObject, toll.ResourcePath, "refuse", refuse.Choices.FindIndex( c => c.Action == "aggro" ) );
		await GameTask.DelayRealtimeSeconds( 0.5f );
		lines.Add( $"gang after aggro: fighting {crew.IsCrewFighting}, can talk {crew.CanTalk}" );
		if ( !crew.IsCrewFighting ) fails.Add( "aggro answer didn't start a fight" );
		me.EndConversation();
		// Calm things down: off you go.
		pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
		await GameTask.DelayRealtimeSeconds( 1f );
	}
}

// ── Leave one conversation open for a screenshot.
var shot = SpaceBox.CharacterBase.All.OfType<SpaceBox.NpcCharacter>().Where( n => n.IsValid() && n.Ship == me.Ship && n.CanTalk && n.IsCivilian && !n.IsHomeless )
	.OrderBy( n => (P2( n ) - Me2()).Length ).FirstOrDefault();
if ( shot is not null )
{
	await StandBy( shot, 90f );
	me.StartConversation( shot );
	await GameTask.DelayRealtimeSeconds( 3f );
	shot.Bark( "Not now, I'm talking!", SpaceBox.BarkMood.Grumpy );
}

lines.Add( fails.Count == 0 ? "PASS" : "FAIL: " + string.Join( "; ", fails ) );
return string.Join( "\n", lines );
