// M5: park behind a mining miner, board via its rear airlock, captain fights, kill, loot; knocked-out rule;
// leaving mid-fight; derelict despawn. PLAY MODE (WalkableShip), via run_csharp.
// Departures from the plan's sketch:
//  - the hold's known contents go in right after boarding (the miner keeps mining until then, so before it they'd grow);
//  - the captain's fight is measured over 4 s (not 3) and "captain fired" also reports the captain's state;
//  - after the kill we walk over the drops to collect them (the plan's "collect their drops");
//  - extra steps: leave a fight through the airlock (the captain goes back, the miner resumes) and the derelict despawn;
//  - the shoot-back loop allows 25 s (the captain strafes out of the narrow rear corridor's view, so it can take a while);
//  - the knocked-out hold is read straight after the kill (the captain is back at the helm within a second and mining resumes);
//  - results are returned as well as logged.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
if ( pilot.Ship.IsValid() ) pilot.LeaveHelm();

// Wait for a miner to be holding station on a rock; give it a known hold.
SpaceBox.MineJob m = null; var t0 = Time.Now;
while ( Time.Now - t0 < 40f && (m = scene.GetAllComponents<SpaceBox.MineJob>().FirstOrDefault( j => j.State == SpaceBox.MineJob.States.Mining )) is null ) await Task.Delay( 200 );
if ( m is null ) return "No miner started mining in 40 s";
var mship = m.GetComponent<SpaceBox.Ship>(); var cargo = m.GetComponent<SpaceBox.ShipCargo>();
var board = m.GetComponent<SpaceBox.Boardable>(); var captain = m.GetComponentInChildren<SpaceBox.NpcCharacter>( true );
var mLock = mship.GetComponentInChildren<SpaceBox.Airlock>();
r["miner"] = new { board.CanBoard, CaptainAtHelm = captain.State.ToString(), AirlockAtRear = Vector3.Dot( mLock.WorldPosition - mship.WorldPosition, mship.Forward ) < 0 };

// Park behind it, gear up, spacewalk over, go in.
var ship = pilot.HomeShip;
ship.WorldPosition = mLock.OutsidePoint - mship.Forward * 900f; ship.WorldRotation = mship.WorldRotation; ship.SetMotion( Vector3.Zero, 0 );
inv.Clear(); inv.GiveStarterKit(); inv.Add( SpaceBox.Items.Pistol, 1 ); inv.Add( SpaceBox.Items.SmallRounds, 60 );
var home = ship.GetComponentInChildren<SpaceBox.Airlock>();
ch.PlaceAt( home.GameObject ); home.Interact( ch ); await Task.Delay( 100 );
ch.WorldPosition = mLock.OutsidePoint; await Task.Delay( 100 );
r["can use miner airlock"] = mLock.CanInteract( ch );
mLock.Interact( ch ); await Task.Delay( 1500 );
cargo.Clear(); cargo.Add( SpaceBox.Items.Rock, 40 ); cargo.Add( SpaceBox.Items.Metal, 10 );   // after boarding: it stops mining
var mHelm = mship.GetComponentInChildren<SpaceBox.Helm>();
r["boarded"] = new { InMiner = ch.Ship == mship, Captain = captain.State.ToString(), mship.CruiseControl, Speed = MathF.Round( mship.Speed ), MinerHelmLocked = !mHelm.CanInteract( ch ), Refusal = mHelm.Refusal( ch ), HoldWhileAlive = mship.GetComponentInChildren<SpaceBox.CargoHold>().CanOpen( ch ), JobPaused = m.Paused };

// The captain shoots at us (health drops while we stand there).
int capShots0 = captain.ShotsFired;
await Task.Delay( 4000 );
r["captain fired"] = new { Shots = captain.ShotsFired - capShots0, MyHealth = MathF.Round( ch.Health ), Captain = captain.State.ToString() };

// Shoot back until it dies.
inv.ActiveHotbar = Array.FindIndex( inv.Slots, s => s?.Item == SpaceBox.Items.Pistol );
t0 = Time.Now; int myShots0 = ch.ShotsFired;
while ( !captain.IsDead && Time.Now - t0 < 25f ) { ch.ScriptedAim = captain.WorldPosition; ch.ScriptedUse = !ch.ScriptedUse; await Task.Delay( 200 ); }
ch.ScriptedUse = false;
float killDist = MathF.Round( ch.LocalPosition.WithZ( 0 ).Distance( captain.LocalPosition.WithZ( 0 ) ) );
var drops = mship.GetComponentsInChildren<SpaceBox.Pickup>().ToList();   // before we can walk over them (0.5 s)
r["captain dead"] = new { captain.IsDead, board.IsDerelict, MyShots = ch.ShotsFired - myShots0, Seconds = MathF.Round( Time.Now - t0, 1 ), killDist, Drops = drops.Select( p => $"{p.Item.DisplayName} x{p.Count}" ).ToList(), AIOff = mship.Pilot?.Active != true, mship.CruiseControl };

// Walk over the drops to collect them.
int pistols0 = inv.Count( SpaceBox.Items.Pistol ) + inv.Count( SpaceBox.Items.RustyPistol ), rounds0 = inv.Count( SpaceBox.Items.SmallRounds );
ch.ScriptedAim = null;
foreach ( var p in drops ) { if ( !p.IsValid() ) continue; ch.LocalPosition = p.LocalPosition.WithZ( ch.LocalPosition.z ); await Task.Delay( 700 ); }
r["collected drops"] = new { Pistols = inv.Count( SpaceBox.Items.Pistol ) + inv.Count( SpaceBox.Items.RustyPistol ) - pistols0, Rounds = inv.Count( SpaceBox.Items.SmallRounds ) - rounds0, Left = mship.GetComponentsInChildren<SpaceBox.Pickup>().Count() };

// Loot: Take All moves the hold into our inventory.
var hold = mship.GetComponentInChildren<SpaceBox.CargoHold>();
r["hold opens"] = hold.CanOpen( ch );
int rockBefore = inv.Count( SpaceBox.Items.Rock ), metalBefore = inv.Count( SpaceBox.Items.Metal );
cargo.TakeAllInto( inv );
r["looted"] = new { Rock = inv.Count( SpaceBox.Items.Rock ) - rockBefore, Metal = inv.Count( SpaceBox.Items.Metal ) - metalBefore, HoldLeft = cargo.TotalCount };

// Knocked out: a fresh miner, let its captain kill us; gear goes to its hold, we wake in our ship.
// (Done on a second miner; the test forces the captain's damage for speed.)
var m2 = scene.GetAllComponents<SpaceBox.MineJob>().First( j => j != m );
var m2ship = m2.GetComponent<SpaceBox.Ship>();
var c2 = m2.GetComponentInChildren<SpaceBox.NpcCharacter>( true ); var cargo2 = m2.GetComponent<SpaceBox.ShipCargo>();
ch.TeleportAboard( m2ship ); await Task.Delay( 500 );   // test hook: as if boarded
string c2State = c2.State.ToString();
cargo2.Clear();   // now it has stopped mining
int carried = inv.TotalCount;
ch.ApplyDamage( 999, attacker: c2.GameObject );
int holdGot = cargo2.TotalCount;   // right away: the knock-out is immediate, and the miner soon resumes mining into the same hold
await Task.Delay( 800 );
r["knocked out"] = new { pilot.IsDead, InOwnShip = pilot.Character?.Ship == pilot.HomeShip, Health = pilot.Character?.Health, HoldGot = holdGot, carried, InvNow = inv.TotalCount, CaptainBefore = c2State, Captain = c2.State.ToString(), CaptainHealth = c2.Health };
await Task.Delay( 3000 );
r["after knock-out"] = new { Captain = c2.State.ToString(), PilotOn = m2ship.Pilot?.Active == true, Boardable = m2.GetComponent<SpaceBox.Boardable>().HoldsControls };

// Leaving mid-fight: board again, walk out of the airlock; the captain goes back after a few seconds and the miner resumes.
cargo2.Clear();
ch.TeleportAboard( m2ship ); await Task.Delay( 1000 );
string fighting = c2.State.ToString();
var m2Lock = m2ship.GetComponentInChildren<SpaceBox.Airlock>();
ch.PlaceAt( m2Lock.GameObject ); m2Lock.Interact( ch ); await Task.Delay( 1000 );
string justLeft = c2.State.ToString();
await Task.Delay( (int)(c2.ReturnDelay * 1000 + 2500) );
r["left mid-fight"] = new { WhileAboard = fighting, Eva = ch.IsEva, JustLeft = justLeft, Later = c2.State.ToString(), PilotOn = m2ship.Pilot?.Active == true, JobState = m2.State.ToString() };
var homeLock = pilot.HomeShip.GetComponentInChildren<SpaceBox.Airlock>();
ch.WorldPosition = homeLock.OutsidePoint; homeLock.Interact( ch ); await Task.Delay( 200 );

// Derelict despawn: fly our ship (with us in it) far away; the derelict goes, and the spawner refills later.
var spawner = scene.GetAllComponents<SpaceBox.NpcSpawner>().First();
spawner.DerelictDespawnTime = 1f; spawner.RefillDelay = 2f;
int minersBefore = scene.GetAllComponents<SpaceBox.MineJob>().Count();
pilot.HomeShip.WorldPosition = mship.WorldPosition + new Vector3( 0, 0, 0 ) + mship.Right * 30000f; pilot.HomeShip.SetMotion( Vector3.Zero, 0 );
await Task.Delay( 2000 );
bool derelictGone = !mship.IsValid();
await Task.Delay( 3000 );
r["derelict despawn"] = new { derelictGone, minersBefore, MinersAfterRefill = scene.GetAllComponents<SpaceBox.MineJob>().Count( j => j.Enabled ) };

Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) );
