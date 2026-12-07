// Station computer in the hub's Missions room. PLAY MODE (Station start), a few seconds after play_start. Returns a result object.
// Expect:
//  - the station has a StationComputer; E (Interact) opens its screen (OpenComputer, MenuOpen, Typing);
//  - terminal commands run on the host against the computer's disk: ls shows apps/ and readme.txt, cd/pwd move,
//    mkdir/echo >/cat/rm -r work, unknown commands say "command not found", typing an app's name opens its window;
//  - chat: the history request answers, a message you send comes back to you, a second one straight after is refused;
//  - the screen is left open (neofetch in a terminal, chat beside it) for a screenshot.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();

var pc = scene.GetAllComponents<SpaceBox.StationComputer>().FirstOrDefault();
r["computer"] = pc.IsValid();
if ( pc is null ) return r;
var station = pc.Station;
var interior = station.GetComponentInChildren<SpaceBox.ShipInterior>();
if ( ch.Ship != station ) ch.MoveAboard( station );
var cp = interior.ToShipLocal( pc.GameObject ).Position;
ch.LocalPosition = new Vector3( cp.x + 70, cp.y, interior.FloorHeight );   // in front of the desk (+X)
await Task.Delay( 300 );
r["prompt"] = pc.GetPrompt( ch );
r["host"] = pc.HostName;
if ( ch.OpenComputer != pc ) pc.Interact( ch );
await Task.Delay( 100 );
r["open"] = ch.OpenComputer == pc && ch.MenuOpen && ch.Typing;

var d = pc.Desktop;
if ( !d.Authed ) { d.Login( "guest" ); for ( int i = 0; i < 40 && !d.Authed; i++ ) await Task.Delay( 25 ); }
r["logged in"] = d.Authed;
foreach ( var w in d.Windows.ToList() ) d.Close( w );
var term = d.Open( "terminal" ).Terminal;

async Task<string> Run( string line )
{
	int before = term.Lines.Count;
	d.Run( term, line );
	for ( int i = 0; i < 40 && term.Waiting; i++ ) await Task.Delay( 25 );
	return SpaceBox.Shell.StripTags( string.Join( "\n", term.Lines.Skip( before + 1 ) ) );
}

var ls = await Run( "ls /" );
r["ls"] = ls;
r["ls ok"] = ls.Contains( "apps" ) && ls.Contains( "readme.txt" );
await Run( "cd /apps" );
r["pwd"] = await Run( "pwd" );
r["cwd prompt"] = term.Cwd;
await Run( "cd" );
await Run( "mkdir notes" );
await Run( "echo hello world > notes/a.txt" );
r["cat"] = await Run( "cat ~/notes/a.txt" );
await Run( "echo again >> notes/a.txt" );
r["cat append"] = await Run( "cat notes/a.txt" );
r["rm dir refused"] = (await Run( "rm notes" )).Contains( "Is a directory" );
await Run( "rm -r notes" );
r["gone"] = !(await Run( "ls" )).Contains( "notes" );
r["not found"] = (await Run( "frobnicate" )).Contains( "command not found" );
int windows = d.Windows.Count;
await Run( "chat" );
r["chat launched"] = d.Windows.Count == windows + 1 && d.Windows.Any( w => w.App == SpaceBox.ComputerApps.Chat );
await Run( "clear" );
r["cleared"] = term.Lines.Count <= 1;
await Run( "neofetch" );

// Chat
inv.RequestChatHistory();
await Task.Delay( 100 );
r["history loaded"] = SpaceBox.ChatRelay.HistoryLoaded;
int n = SpaceBox.ChatRelay.Messages.Count;
inv.RequestChatSend( "hello from the hub terminal" );
await Task.Delay( 100 );
r["chat echoed"] = SpaceBox.ChatRelay.Messages.Count == n + 1 && SpaceBox.ChatRelay.Messages.Last().Text == "hello from the hub terminal";
inv.RequestChatSend( "spam" );
await Task.Delay( 100 );
r["spam refused"] = SpaceBox.ChatRelay.Messages.Count == n + 1;
await Task.Delay( 700 );
inv.RequestChatSend( "anyone around?" );
await Task.Delay( 100 );

// Layout for a screenshot: terminal left, chat right.
var tw = d.Windows.First( w => w.Terminal == term );
var cw = d.Windows.First( w => w.App == SpaceBox.ComputerApps.Chat );
tw.X = 150; tw.Y = 60; tw.W = 760; tw.H = 470;
cw.X = 820; cw.Y = 300; cw.W = 760; cw.H = 470;
d.Focus( cw );
d.Focus( tw );
r["windows"] = d.Windows.Count;
return r;
