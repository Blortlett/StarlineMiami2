// Hacking pass 1: accounts, the login screen, ssh, proxies and the dev hacktool. PLAY MODE (Station start, offline),
// a few seconds after play_start. Returns a result object.
// Expect:
//  - every house computer has an owner + guest account and an address on its district subnet;
//  - a guest can't read the owner's home files on an NPC machine;
//  - the player's own home auto-claims (hacktool.exe on the desktop); scan lists same-subnet machines;
//  - hacktool reveals an NPC's password, after which ssh logs you straight in as its owner;
//  - a direct ssh into an NPC is traced (wanted + the player's address in the target's log); the same ssh made through
//    a proxy hop logs the proxy's address instead and is not traced.
var scene = Game.ActiveScene;
var pilot = scene.GetAllComponents<SpaceBox.PlayerPilot>().FirstOrDefault( p => !p.IsProxy );
if ( pilot is null ) return "Need play mode";
var who = pilot.Network.OwnerId;           // Guid.Empty offline
var net = SpaceBox.StationNet.Of( scene );
var locks = SpaceBox.HouseLocks.Of( scene );
var wanted = pilot.GetComponent<SpaceBox.Wanted>();
var r = new System.Collections.Generic.Dictionary<string, object>();
async Task Settle( float s ) => await GameTask.DelayRealtimeSeconds( s );
await Settle( 2.5f );

string key = net.PlayerKeyOf( who );
var home = pilot.HomeHouse;
if ( !home.IsValid() ) return "no home house allocated";

var computers = scene.GetAllComponents<SpaceBox.StationComputer>().ToList();
var homePc = computers.FirstOrDefault( c => c.House == home );
var npcA = computers.FirstOrDefault( c => c.House.IsValid() && c.House != home && c.House.IsLived && locks.OwnerOf( c.House ) != key );
var npcB = computers.FirstOrDefault( c => c.House.IsValid() && c.House != home && c.House != npcA?.House && c.House.IsLived && locks.OwnerOf( c.House ) != key );
if ( homePc is null || npcA is null || npcB is null ) return "need a home computer and two NPC house computers";

string HomeIp = homePc.Profile.Ip, IpA = npcA.Profile.Ip, IpB = npcB.Profile.Ip;
r["home addr"] = $"{HomeIp} ({homePc.Profile.Subnet})";
r["npcA addr"] = $"{IpA} ({npcA.Profile.Subnet})";
r["same subnet"] = SpaceBox.StationNet.SameSubnet( HomeIp, IpA ) && SpaceBox.StationNet.SameSubnet( HomeIp, IpB );
r["distinct addrs"] = HomeIp != IpA && IpA != IpB && HomeIp != IpB;

// Each NPC machine has an owner + guest.
var profA = npcA.Profile;
r["npcA accounts"] = string.Join( ", ", profA.Accounts.Select( a => $"{a.User}{(a.IsOwner ? "*" : a.IsGuest ? "(guest)" : "")}" ) );
r["owner + guest"] = profA.Owner() is not null && profA.Guest is not null;

string ownerA = profA.Owner().User;

// ── Guest can't read the owner's files on an NPC machine.
npcA.SetLogin( who, "guest" );
string catGuest = SpaceBox.Shell.StripTags( npcA.RunCommand( who, 1, $"cat /home/{ownerA}/notes.txt" ).Output );
r["guest denied owner file"] = catGuest.Contains( "Permission denied" );
string lsApps = SpaceBox.Shell.StripTags( npcA.RunCommand( who, 1, "ls /apps" ).Output );
r["guest can see /apps"] = lsApps.Contains( "terminal" );

// ── The player's own home: auto-claim (so hacktool is installed), then log in as owner.
homePc.ClaimForPlayer( key, "Tester" );
string homeOwner = homePc.Profile.Owner().User;
homePc.SetLogin( who, homeOwner );
string homeDesktop = SpaceBox.Shell.StripTags( homePc.RunCommand( who, 2, "ls ~/Desktop" ).Output );
r["hacktool installed"] = homeDesktop.Contains( "hacktool.exe" );
string scan = SpaceBox.Shell.StripTags( homePc.RunCommand( who, 2, "scan" ).Output );
r["scan sees npcA"] = scan.Contains( IpA );

// A default app can't be deleted; the player's own hacktool can.
r["default app protected"] = SpaceBox.Shell.StripTags( homePc.RunCommand( who, 2, "rm /apps/terminal" ).Output ).Contains( "Permission denied" );
r["can rm own exe"] = !SpaceBox.Shell.StripTags( homePc.RunCommand( who, 2, "rm ~/Desktop/hacktool.exe" ).Output ).Contains( "Permission denied" );

// ── hacktool reveals the NPC password, then ssh logs straight in as its owner.
string crack = SpaceBox.Shell.StripTags( homePc.RunCommand( who, 2, $"hacktool {IpA}" ).Output );
r["hacktool reveals pw"] = crack.Contains( profA.Owner().Password );
r["cred stored"] = net.Knows( key, IpA );

// ── Trace: a direct ssh into npcA from home is traced.
int crimes0 = wanted.Crimes;
int logA0 = profA.Log.Count;
string sshDirect = SpaceBox.Shell.StripTags( homePc.RunCommand( who, 3, $"ssh {IpA}" ).Output );
r["ssh connected"] = sshDirect.Contains( "connected" );
r["ssh landed as owner"] = SpaceBox.Shell.StripTags( homePc.RunCommand( who, 3, "whoami" ).Output ).Trim() == ownerA;
r["direct ssh traced (wanted)"] = wanted.Crimes == crimes0 + 1 && wanted.Stars >= 2;
r["direct ssh logged home ip"] = profA.Log.Count > logA0 && profA.Log.Last().SourceIp == HomeIp;

// ── Proxy: from the home session that is now on npcA, hop onward to npcB. Reveal npcB first (same subnet, from home).
homePc.RunCommand( who, 4, $"hacktool {IpB}" );           // store npcB creds
var profB = npcB.Profile;
int crimes1 = wanted.Crimes;
int logB0 = profB.Log.Count;
// session 3 is currently logged into npcA (base=home, hop=npcA): an ssh from here is proxied.
string sshProxied = SpaceBox.Shell.StripTags( homePc.RunCommand( who, 3, $"ssh {IpB}" ).Output );
r["proxied ssh connected"] = sshProxied.Contains( "connected" );
r["proxied ssh NOT traced"] = wanted.Crimes == crimes1;
r["proxied ssh logged proxy ip"] = profB.Log.Count > logB0 && profB.Log.Last().SourceIp == IpA;

// logout unwinds the hops back to home.
SpaceBox.Shell.StripTags( homePc.RunCommand( who, 3, "logout" ).Output );   // npcB -> npcA
string back = SpaceBox.Shell.StripTags( homePc.RunCommand( who, 3, "whoami" ).Output ).Trim();
r["logout returns to proxy"] = back == ownerA;

// ── Door control: session 3 is ssh'd into npcA as its owner, so it can open npcA's doors from afar.
var houseA = npcA.House;
int di = houseA.FrontDoor >= 0 ? houseA.FrontDoor : Enumerable.Range( 0, houseA.Doors.Count ).First( houseA.IsOutsideDoor );
r["npcA door locked at start"] = locks.IsDoorLocked( houseA, di );
r["door list shows locks"] = SpaceBox.Shell.StripTags( homePc.RunCommand( who, 3, "door" ).Output ).Contains( "LOCKED" );
string unlock = SpaceBox.Shell.StripTags( homePc.RunCommand( who, 3, $"door {di + 1} unlock" ).Output );
await Settle( 0.3f );
r["ssh owner unlocked door"] = unlock.Contains( "unlocked" ) && !locks.IsDoorLocked( houseA, di );
// A guest shell on the same machine may not touch the locks.
r["guest door denied"] = SpaceBox.Shell.StripTags( npcA.RunCommand( who, 1, $"door {di + 1} lock" ).Output ).Contains( "Permission denied" );
// Re-lock it so we leave the house as we found it.
homePc.RunCommand( who, 3, $"door {di + 1} lock" );

return r;
