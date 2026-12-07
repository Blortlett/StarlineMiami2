// Ship computers and the starmap program. PLAY MODE, a few seconds after play_start. Returns a result object.
// Expect:
//  - every player ship prefab but the interceptor has a ShipComputer (not a StationComputer); its host name comes from the
//    ship's ComputerName override or the ship's name;
//  - a ship computer's disk has /apps/terminal, chat and starmap; running "starmap" in its terminal opens one Starmap
//    window (running it again brings that window forward);
//  - a station computer has no starmap: the terminal says "command not found" and the desktop won't open one;
//  - the old M-key map is gone (no SystemMap type);
//  - left open on the fighter: starmap window with Ridgeway picked, for a screenshot.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
r["no SystemMap"] = TypeLibrary.GetType( "SpaceBox.SystemMap" ) is null;

async Task<string> Run( SpaceBox.ComputerDesktop d, SpaceBox.TerminalState term, string line )
{
	int before = term.Lines.Count;
	d.Run( term, line );
	for ( int i = 0; i < 40 && term.Waiting; i++ ) await Task.Delay( 25 );
	return SpaceBox.Shell.StripTags( string.Join( "\n", term.Lines.Skip( before + 1 ) ) );
}

string StandAt( SpaceBox.Computer pc )
{
	ch = pilot.Character;
	if ( !ch.IsValid() ) return "no character";
	if ( !pc.Ship.IsValid() ) return "computer has no ship";
	var interior = pc.Ship.GetComponentInChildren<SpaceBox.ShipInterior>();
	if ( !interior.IsValid() ) return "ship has no interior";
	if ( ch.Ship != pc.Ship ) ch.MoveAboard( pc.Ship );
	var local = interior.ToShipLocal( pc.GameObject );
	var fwd = local.Rotation.Forward;
	ch.LocalPosition = new Vector3( local.Position.x + fwd.x * 60, local.Position.y + fwd.y * 60, interior.FloorHeight );
	return ch.Ship == pc.Ship ? "ok" : "not aboard";
}

// Station computer: no starmap.
var spc = scene.GetAllComponents<SpaceBox.StationComputer>().FirstOrDefault();
if ( spc.IsValid() )
{
	// Straight to the host side (no need to walk there): its disk and shell.
	spc.SetLogin( Guid.Empty, "guest" );
	r["station ls apps"] = SpaceBox.Shell.StripTags( spc.RunCommand( Guid.Empty, 99, "ls /apps" ).Output );
	r["station starmap refused"] = SpaceBox.Shell.StripTags( spc.RunCommand( Guid.Empty, 99, "starmap" ).Output ).Contains( "command not found" )
		&& spc.Desktop.Open( "starmap" ) is null;
}

// Every ship.
var rows = new System.Collections.Generic.List<object>();
SpaceBox.ShipComputer fighterPc = null;
int fi = -1;
for ( int i = 0; i < pilot.ShipPrefabs.Count; i++ )
{
	if ( pilot.Ship is not null ) pilot.LeaveHelm();
	pilot.SwapHomeShip( i );
	await Task.Delay( 400 );
	var ship = pilot.HomeShip;
	var pc = ship.GetComponentInChildren<SpaceBox.ShipComputer>();
	var row = new System.Collections.Generic.Dictionary<string, object> { ["ship"] = ship.DisplayName, ["computer"] = pc.IsValid() };
	row["station computer"] = ship.GetComponentInChildren<SpaceBox.StationComputer>().IsValid();
	if ( pc.IsValid() )
	{
		row["host"] = pc.HostName;
		row["stand"] = StandAt( pc );
		await Task.Delay( 300 );
		row["prompt"] = pc.GetPrompt( ch );
		pc.Interact( ch );
		await Task.Delay( 100 );
		row["open"] = ch.OpenComputer == pc;
		var d = pc.Desktop;
		d.EnsureAccounts();
		for ( int k = 0; k < 40 && !d.Authed; k++ ) await Task.Delay( 25 );
		foreach ( var w in d.Windows.ToList() ) d.Close( w );
		var term = d.Open( "terminal" ).Terminal;
		row["ls apps"] = (await Run( d, term, "ls /apps" )).Replace( "\n", " " );
		await Run( d, term, "starmap" );
		await Run( d, term, "starmap" );
		row["starmap windows"] = d.Windows.Count( w => w.App == SpaceBox.ComputerApps.Starmap );
		row["neofetch host"] = (await Run( d, term, "neofetch" )).Split( '\n' ).FirstOrDefault( l => l.Contains( "Host:" ) )?.Trim();
		if ( ship.DisplayName.Contains( "Fighter" ) && !ship.DisplayName.Contains( "Heavy" ) ) { fighterPc = pc; fi = i; }
		else { ch.OpenComputer = null; }
	}
	rows.Add( row );
}
r["ships"] = rows;

// Leave the fighter's starmap up for a screenshot.
if ( fi >= 0 )
{
	if ( !fighterPc.IsValid() ) { pilot.SwapHomeShip( fi ); await Task.Delay( 400 ); fighterPc = pilot.HomeShip.GetComponentInChildren<SpaceBox.ShipComputer>(); }
	StandAt( fighterPc );
	await Task.Delay( 300 );
	if ( ch.OpenComputer != fighterPc ) fighterPc.Interact( ch );
	var d = fighterPc.Desktop;
	d.EnsureAccounts();
	for ( int k = 0; k < 40 && !d.Authed; k++ ) await Task.Delay( 25 );
	foreach ( var w in d.Windows.ToList() ) d.Close( w );
	var map = d.Open( "starmap" );
	map.X = 300; map.Y = 20;
	pilot.JumpSelection = SpaceBox.SectorStreamer.Sectors.FirstOrDefault( s => s.DisplayName == "Ridgeway" );
	r["selected"] = pilot.JumpSelection?.DisplayName;
	r["menu open"] = ch.MenuOpen && ch.Typing;
}
return r;
