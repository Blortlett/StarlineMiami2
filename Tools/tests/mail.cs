// Mail: player qmail account, NPC inboxes from filler packs, and the wren_* story chain. PLAY MODE (Station start,
// offline), a few seconds after play_start. Returns a result object.
// Expect:
//  - .mail packs load (filler + chain);
//  - every computer has Mail on its desktop;
//  - the player has <SteamName>@qmail.com and wren_01 arrives by itself;
//  - an NPC owner login shows that resident's seeded filler inbox; guest shows your own;
//  - events advance the chain (earn -> bypass -> loot_house -> hack_login/hack_door/loot_house) and pay rewards.
var scene = Game.ActiveScene;
var pilot = scene.GetAllComponents<SpaceBox.PlayerPilot>().FirstOrDefault( p => !p.IsProxy );
if ( pilot is null ) return "Need play mode";
var who = pilot.Network.OwnerId;
var mail = SpaceBox.MailServer.Of( scene );
var inv = pilot.GetComponent<SpaceBox.PlayerInventory>();
var r = new System.Collections.Generic.Dictionary<string, object>();
async Task Settle( float s ) => await GameTask.DelayRealtimeSeconds( s );
await Settle( 1.5f );

var packs = ResourceLibrary.GetAll<SpaceBox.MailPack>().ToList();
r["packs"] = string.Join( ", ", packs.Select( p => $"{p.Id}({p.Kind},{p.Messages.Count})" ) );
if ( packs.Count == 0 || packs.All( p => p.Messages.Count == 0 ) ) return r;

var pcs = scene.GetAllComponents<SpaceBox.StationComputer>().ToList();
var npc = pcs.FirstOrDefault( c => c.House.IsValid() && c.House != pilot.HomeHouse && c.House.IsLived );
r["mail on npc desktop"] = npc.DesktopApps( npc.Profile.Owner().User ).Contains( "mail" ) && npc.DesktopApps( "guest" ).Contains( "mail" );

// Own account (made on the host's first tick).
var box = mail.InboxOf( pilot );
r["address"] = box.Address;
r["qmail"] = box.Address.EndsWith( "@qmail.com" );

// Guest on an NPC = your own inbox; owner = the resident's.
npc.SetLogin( who, "guest" );
r["guest sees own"] = mail.BoxFor( npc, who, out bool own1 ) == box && own1;
npc.SetLogin( who, npc.Profile.Owner().User );
var npcBox = mail.BoxFor( npc, who, out bool own2 );
r["npc box"] = $"{npcBox.Address} ({npcBox.Inbox.Count} mails, own={own2})";
r["npc filler"] = !own2 && npcBox.Inbox.Count >= 4;
r["npc sample"] = npcBox.Inbox.FirstOrDefault()?.Subject;
r["npc seeded"] = SpaceBox.MailServer.Encode( mail.BoxFor( npc, who, out _ ) ) == SpaceBox.MailServer.Encode( npcBox );

// No quests until the first email arrives; then only "check your mail" until it's read.
r["no quests at start"] = !SpaceBox.MailClient.Quests.Any();
for ( int i = 0; i < 50 && box.Inbox.Count == 0; i++ ) await Settle( 0.5f );
r["wren_01 arrived"] = box.Inbox.FirstOrDefault()?.Subject;
await Settle( 1f );
string Quests() => string.Join( " | ", SpaceBox.MailClient.Quests.Select( q => $"{q.Title}: {string.Join( ";", q.Objectives )}" ) );
r["quests on arrival"] = Quests();
r["only check-mail quest"] = SpaceBox.MailClient.Quests.Count == 1 && SpaceBox.MailClient.Quests[0].Id == "inbox";
int c0 = inv.Credits;
inv.AddCredits( 1000 );   // earned BEFORE reading: must not count
await Settle( 2f );
r["unread step not done"] = !mail.HasFinished( pilot, "wren_01_money" );
box.Inbox.First().Read = true;
await Settle( 2f );
r["quests after read"] = Quests();
r["objective after read"] = SpaceBox.MailClient.Quests.Any( q => q.Title == "Someone Is Watching" ) && !SpaceBox.MailClient.Quests.Any( q => q.Id == "inbox" );
inv.AddCredits( 1000 );
await Settle( 6f );
r["wren_01 done"] = mail.HasFinished( pilot, "wren_01_money" );
r["reward paid"] = inv.Credits - c0 >= 2250;

// Chain 2: bypass event (fired before its email = ignored, after = counts).
SpaceBox.MailServer.Fire( pilot, "bypass_bought" );
for ( int i = 0; i < 80 && !box.Inbox.Any( m => m.Subject == "Doors" ); i++ ) await Settle( 0.5f );
r["wren_02 arrived"] = box.Inbox.Any( m => m.Subject == "Doors" );
await Settle( 0.6f );
SpaceBox.MailServer.Fire( pilot, "bypass_bought" );   // arrived but unread: ignored
await Settle( 1f );
r["early event ignored"] = !mail.HasFinished( pilot, "wren_02_bypass" );
box.Inbox.First( m => m.Subject == "Doors" ).Read = true;
await Settle( 1f );
SpaceBox.MailServer.Fire( pilot, "bypass_bought" );
await Settle( 6f );
r["wren_02 done"] = mail.HasFinished( pilot, "wren_02_bypass" );

r["quest log"] = string.Join( " | ", SpaceBox.MailClient.Quests.Select( q => $"{q.Title}: step {q.Step}/{q.Objectives.Length}" ) );
r["inbox"] = string.Join( " / ", box.Inbox.Select( m => m.Subject ) );
npc.Logoff( who );
return r;
