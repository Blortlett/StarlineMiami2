# Plan: NPC life, on-foot guns and boarding

**Status:** **done** (2026-12-03). M1 to M7 built; M7's regression passes every script (see [M7](#m7-full-regression-and-balance-pass)). M5 as built: [meta-game.md#boarding](meta-game.md#boarding); M6: [meta-game.md#wanted-and-police](meta-game.md#wanted-and-police).
**Builds on:** the meta game ([meta-game.md](meta-game.md), [plan-meta-game.md](plan-meta-game.md)), walkable ships ([walking.md](walking.md)), weapons ([weapons.md](weapons.md)), the AI pilot ([architecture.md](architecture.md#aipilot-aipilotcs)).

## The goal

Make the sector feel lived-in instead of hostile, and give the player a reason to get out of the chair:

1. **Retire the prototype aggro.** The NPCs that arrive and harass you after you power up (`NpcArrival`, and the "half aggro" `Shoot` in `AIPilot`) don't fit the vibe. They go.
2. **NPCs with jobs.** Simple, separate, repeating jobs for now:
   - **police** patrol the trade station;
   - **miners** mine asteroids into a cargo hold;
   - **explorers** fly around the sector.

   The jobs are built to **chain** later into a full A-life loop (mine → fly to the station → sell → repeat). This pass doesn't build that loop.
3. **Guns on foot and boarding.** Craft a pistol or rifle, park behind a mining ship, spacewalk to its rear airlock and go in. The captain leaves the helm and fights you. Kill them and loot the hold. **Looting beats blowing the ship up**, because destruction destroys 40% of the cargo.

## Decisions

| Topic | Decision |
|---|---|
| Auto-aggro | **Removed.** `NpcArrival` and its test go; no NPC shoots the player unless the player is **Wanted** (see Police) |
| NPC jobs | Police, Miner, Explorer. Each job is a small state machine that gives the AI pilot a **flight order** (go to, hold station, orbit a point, chase a ship). Jobs are designed to chain (see [Architecture](#architecture)) |
| Population | **2 police, 3 miners, 2 explorers** at once. An `NpcSpawner` on the Game Manager keeps the counts, refilling losses after a delay. All tunable |
| NPC hulls | **All 2× walkable hulls.** Miners fly the **Prospector**. Police fly the **Heavy Fighter**, armed with Pulse Lasers and tinted blue. Explorers fly the unarmed **Interceptor**. Only miners are boardable this pass; the others' airlocks are locked |
| NPC ship death | NPC ships no longer respawn in place. A destroyed NPC is gone, and the spawner sends a replacement later |
| Miner cycle | Find an asteroid, fly to a standoff point, **stop** and mine it with a Mining Laser into its hold, then move to the next asteroid. **When the hold is full it keeps sitting and mining (hold capped).** The A-life "go and sell" step plugs in here later |
| Ship cargo | A generic **`ShipCargo`** component (slot storage, like the player inventory). NPC miners use it now. The player's ship has none yet. It's the same component the A-life sale and player ship cargo will use later |
| Looting | A **Cargo Hold** interactable inside the ship. E opens a window: the hold's grid next to your inventory, with drag and drop and **Take All** |
| Cargo loss | **40% destroyed, for everyone.** When an NPC ship blows up, 60% of its hold floats out as pickups. When **you** die, 60% of your inventory, fitted modules and fuel scatter (it's 100% today). Rule: each stack keeps `floor(count × 0.6)`; a single item (count 1) survives with a 60% chance |
| Boarding | Only **miners**, and only while they hold station to mine (or once they're derelict). Park close (your tether is still 1,500 units from your own airlock), spacewalk to the miner's **rear airlock** and press E |
| On board | The captain **leaves the helm** (the ship goes to cruise control, so it stays put) and **shoots at you** |
| Captain | An `NpcCharacter` on foot. Simple brain: turn to face you, keep line of sight, strafe a little, shoot bursts with aim error. No pathfinding |
| Characters | **Shared base class `CharacterBase`**, extracted from `PlayerCharacter`. It holds the body, animation, interior walking, health, the hit test and hand-weapon firing. `PlayerCharacter` adds input, the inventory, the hotbar, spacewalks, building and the hand miner. `NpcCharacter` adds the brain |
| Captain killed | It drops **its gun and a few rounds** as pickups inside the ship (parented to the ship, collected by walking over them). The ship becomes **derelict**: the AI is off and the hold is open to you |
| Hijacking | **Loot only.** An NPC helm can't be taken. Once no player is aboard and it's out of view for a while, a derelict despawns; the spawner sends a new miner later. The one-ship rule stands |
| Player weapons | **Pistol** and **Rifle**, crafted at the Crafting Station. They use **Small Rounds** (crafted from Metal) from your inventory. They're a new **Hand Weapon** item kind, data-driven, so more guns are just assets |
| Where guns work | Everywhere on foot: inside ships and on spacewalks. Bolts hit **characters only**, never ship hulls or asteroids |
| Being shot | Inside a ship you can now be hurt, but **only by hand weapons fired aboard the same ship**. Ship weapons still can't reach you inside. On a spacewalk, everything can hit you, as today |
| Line of sight inside | Interior walls aren't colliders ([why](walking.md#why-walls-are-local-space-maths-not-physics)), so hand-weapon shots inside a ship are tested against the **2D wall rectangles** in ship space |
| Killed aboard an NPC ship | **Softer than death:** you're knocked out and wake up in your own ship at its spawn point at full health. **What you carried goes into that ship's hold** (whatever doesn't fit floats outside it). Your ship and fitted modules are untouched. The captain heals, goes back to the helm and resumes mining, with your stuff aboard |
| Player leaves mid-fight | If the captain is still alive when you leave, they return to the helm after a few seconds and resume |
| Police / Wanted | A single **Wanted** flag. Damaging a non-police NPC ship or its crew **within police range of the station** (a radius on the station, about 15,000 units) makes you Wanted for **3 minutes**. Any new crime restarts the timer. **Attacking police anywhere** also counts. **It clears only when your home ship is destroyed** and you start over in a new one (that's when you lose the ship and its loot), or when the timer runs out. Being knocked out aboard an NPC ship doesn't clear it (nor would dying on a spacewalk with the home ship intact, but today a spacewalk death loses the ship too). Paying to reduce it comes later. While you're Wanted, police leave their patrol to chase you and shoot. Out of range, nobody sees the crime |
| Miners under attack | A miner that takes damage stops mining and **flees** (it's unarmed). If it's within police range, that's a crime, which brings the police |
| Hostiles | **None this pass.** Police (when you're Wanted) are the only NPCs that shoot you. Pirates come with A-life |
| Ship combat now | Blowing up miners for cargo (quick but lossy), and fighting police when you're Wanted |
| Multiplayer | Keep the host-authority shape: NPC ships, captains, cargo and Wanted state are owned by the host; looting, firing and boarding go through methods that can become host-validated RPCs. **Not tested with more than one player** this pass |

## How each piece works

### Jobs and the AI pilot
- **`AIPilot` keeps the flying and loses the attitude:**
  - It keeps its steering (`SteerTowards`, the orbit and chase controllers) and `AvoidShips`.
  - It loses its "target the local player by default" rule and its always-on `Shoot`.
  - It now flies a **flight order** set by whoever owns it:

    | Order | Does |
    |---|---|
    | `GoTo(point)` | Drive to a point |
    | `Hold(point, facing)` | Stop at a point, nose to a heading (miners at an asteroid) |
    | `OrbitPoint(point, r)` | Circle a point (police patrol) |
    | `Chase(ship)` | Tail a ship (police in pursuit) |
    | `Idle` | Cruise control |

  - Combat is a separate switch: **`Engage(target)`** turns on the burst-fire logic, which moves out of `Shoot` and is aimed at whatever was engaged. Only police use it this pass.
- **`NpcJob`** is a component on the NPC ship with `Tick()`. It reads the world and sets the pilot's order. A job reports `Done` when its goal is met, which is the chaining hook. This pass every job just repeats.
  - **`PatrolJob`** (police): orbits the station at a patrol radius with some jitter. When the local player is Wanted and inside its range, it switches to `Chase` + `Engage`; when Wanted clears, it returns to patrol.
  - **`MineJob`** (miners): picks the nearest asteroid not claimed by another miner, flies to a standoff point inside laser range, `Hold`s, and fires fire group 1 (its Mining Laser) at it. When the rock is depleted it moves to the next one. **With the hold full, it stays and keeps the beam on.** If damaged, it flees (`GoTo` away from the attacker) for 20 s, then resumes.
  - **`ExploreJob`** (explorers): picks far waypoints across the sector (the asteroid field radius and beyond, sometimes passing the station) and cruises between them. This replaces Wander.
- **`NpcSpawner`** (Game Manager): a table of job → prefab → count. It spawns at sector edges (or near the station for police), refills losses after `RefillDelay`, and despawns derelicts.

### Ship cargo
- **`ShipCargo`** holds slots of `ItemStack`s, capped by `Slots` (24 on the Prospector). Its add, remove, move and `Take All` methods mirror `PlayerInventory`'s; the shared slot maths moves into a common base (`ItemContainer`) that both use.
- **Mining into it:** `Mineable.Mine` takes an `ItemContainer` rather than a `PlayerInventory`. `MiningLaser` sends Rock to the owner's inventory if a player owns the ship, otherwise to its `ShipCargo`. A full hold makes `Mine` return false quietly (no toast for NPCs).
- **Destruction:** `ShipCargo` listens to `Ship.Destroyed`, applies `CargoLoss.Apply(stacks, 0.4f)` and scatters what's left as pickups. `PlayerPilot.Die()` uses the same helper on the player's own items.

### Hand weapons
- **Items:** `ItemKind.HandWeapon`, with a `Hand Weapon` group on `ItemDefinition`:
  - `Damage`;
  - `FireInterval`;
  - `Automatic`;
  - `Range`;
  - `Spread`;
  - `AmmoItem`;
  - `TracerColor`.

  | Item | Kind | Stack | Stats (starting) | Recipe (Crafting Station) |
  |---|---|---|---|---|
  | Pistol | HandWeapon | 1 | 15 damage, 0.35 s, semi-auto, 900 range | 8 Metal |
  | Rifle | HandWeapon | 1 | 10 damage, 0.1 s, automatic, 1,300 range, more spread | 20 Metal |
  | Small Rounds | Ammo | 100 | One per shot | 2 Metal → 30 |

- **Firing** (shared by the player and the captain, in `CharacterBase.FireHandWeapon(aim)`):
  1. Hitscan from the muzzle toward the aim point, with spread.
  2. *Inside a ship:* clip the segment against the interior's wall rectangles (`ShipInterior.ClipSegment`, a new 2D segment-vs-boxes test). Then test the characters aboard that ship (`SegmentHits`, in ship-local space).
  3. *Outside:* a scene trace (asteroids and hulls block the shot), then test spacewalkers.
  4. Draw a short tracer (`Effects`), consume one round, and click empty with none.
- **Holding a gun:** select its hotbar slot as with the Hand Miner. Left click fires (held for the rifle). The HUD hotbar shows the rounds left for the held gun.

### Characters
- **`CharacterBase`** (new, from `PlayerCharacter`):
  - the body and `CitizenAnimationHelper`;
  - `Ship` / `Interior`;
  - local-space walking with `ResolveCircle`;
  - `Health`, `MaxHealth` and regen, plus `ApplyDamage(amount, attacker)`;
  - `SegmentHits` and `FireHandWeapon`;
  - a static registry, `CharacterBase.All`, that `Projectile` and `Missile` use instead of `PlayerCharacter.Spacewalkers`.
- **`PlayerCharacter`** keeps input, the hotbar, the inventory hooks, spacewalks and the tether, the hand miner, focus/interact and build mode. The damage rule becomes: damage applies on a spacewalk, or inside a ship when it comes from a hand weapon fired aboard that ship.
- **`NpcCharacter`** is a captain.
  - **Body and stats:** a citizen with a different tint, `MaxHealth` 60, and a pistol (8 damage, slower than yours, aim error).
  - **States:**

    | State | What it does |
    |---|---|
    | `AtHelm` | Hidden and seated; the AI flies |
    | `Fighting` | Visible; faces the player and holds line of sight, sliding sideways along the walls when it has none; fires bursts |
    | `Returning` | Walks back to the helm stand point |
    | `Dead` | The body falls, then fades |

### Boarding
- **`Boardable`** component on the miner prefab, with properties `CanBoard` and `IsDerelict`.
  - `Airlock.CanInteract` for an outside character now needs the ship to be the player's own, a station, or a `Boardable` whose `CanBoard` holds.
  - `CanBoard` holds while the miner is in `Hold` (mining) or derelict, not while it's flying or fleeing.
  - Police and explorer airlocks stay locked.
- **When a player enters:**
  1. the `MineJob` pauses;
  2. the AI pilot goes `Idle` (cruise control);
  3. the captain appears at the helm stand point and switches to `Fighting`.
- **When the captain dies:**
  - the ship turns derelict;
  - the gun and 1–2 stacks of Small Rounds drop as **interior pickups** (`Pickup` gets an interior mode: parented to the ship, drawn on the floor, and collected when you walk within range);
  - the Cargo Hold opens.
- **Helm:** `Helm.CanInteract` refuses ships that aren't yours (a toast: "Locked - this isn't your ship").
- **Cargo Hold:** a `CargoHold : Interactable` in the Prospector interior (near the rear). E opens the **Cargo window** (the hold's grid next to your inventory). It only opens once the ship is derelict; until then it says "The captain won't let you".
- **Knocked out aboard:** `PlayerPilot.OnCharacterKilled()` checks whether you're inside a ship that isn't yours.
  - **If so:** your inventory moves into that ship's `ShipCargo`, the overflow scatters outside its hull, and you're placed at your home ship's spawn point at full health. A toast says "Knocked out - your gear is in their hold". The captain heals and returns to the helm.
  - **Otherwise:** you die as normal (40% loss).

### Wanted and police
- **`Wanted`** sits on the `PlayerPilot`: `[Sync] IsWanted` and `WantedFor` (seconds). `ReportCrime(victim)` is called by the host when the player's damage lands.
- **Knowing who did it:** `Ship.ApplyDamage` gains an attacker (`GameObject` source). Weapons, projectiles, missiles and the mining laser pass their ship along. `CharacterBase.ApplyDamage` passes the shooter.
- **What counts as a crime:**
  - damage to a ship flown by a non-police NPC;
  - damage to an `NpcCharacter`;
  - either one inside `PoliceRange` of a `PoliceStation` marker on the trade station;
  - any damage to police, anywhere.
- **HUD:** "WANTED 2:41" in red under the health bar, on foot and when piloting.

## Input map changes

None. Hand weapons use the hotbar (1–6) and left click like the Hand Miner. E is still Use: airlock, Cargo Hold.

## Architecture

- **Jobs chain by design.**
  - An NPC ship carries an ordered list of `NpcJob`s (its routine). When the current job reports `Done`, the next one starts.
  - This pass each routine has one looping job. A-life later becomes `MineJob(until hold full) → TravelJob(station) → SellJob → repeat`, without changing the pilot.
- **Orders, not behaviours.** The pilot only knows how to fly an order; jobs decide which one. Police combat, miner flight and explorer travel all share the same steering and avoidance.
- **One container type:**
  - `ItemContainer` is the base; `PlayerInventory` and `ShipCargo` build on it.
  - The Cargo window, the trader (later, NPC sales) and death drops all work on containers.
  - All of it stays plain data (slots of item + count), so saving is still a serialisation job.
- **Host authority:**
  - NPC ships, jobs, captains, `ShipCargo` and `Wanted` are simulated by the host.
  - Player-side actions (take from the hold, fire a hand weapon, report a crime) go through single methods that can become `[Rpc.Host]` calls.
  - As in the meta game, this is untested with more than one player.

## Milestones

**Run them in order, one at a time.**
- **One editor:** every milestone is tested in play mode in the same s&box editor through `sbox-cli`, and most edit `space.scene` or prefabs there. Two sessions can't drive one editor safely.
- **Shared files:** the hot files (`Ship.cs`, `AIPilot.cs`, `PlayerCharacter.cs`, `PlayerHud.razor`, `PlayerPilot.cs`) are touched by several milestones.

The only safe overlap is writing M3's code while M2 is being tested, and M3 must not be tested until M2 is committed. Each milestone also updates the docs (`meta-game.md`, `architecture.md`, `weapons.md`, `README.md` status) and leaves every existing test in `Tools/tests/` passing.

| # | Milestone | Done when |
|---|---|---|
| M1 | **Retire aggro; jobs, spawner, police and explorers** | No NPC ever fires at a non-Wanted player; police circle the station; explorers roam; the spawner keeps the counts and refills losses |
| M2 | **Ship cargo and miners; 40% cargo loss** | Miners mine asteroids into their holds and sit capped when full; a destroyed miner drops 60%; your own death drops 60% |
| M3 | **`CharacterBase` refactor** (no behaviour change) | `PlayerCharacter` builds on `CharacterBase`; every existing test passes unchanged |
| M4 | **Hand weapons and `NpcCharacter` body** | Craft a Pistol, Rifle and rounds; shoot a dummy NPC character inside (walls block) and outside; ammo is used; ships aren't hurt |
| M5 | **Boarding and the captain** | Board a mining miner from its rear airlock; the captain leaves the helm and fights; kill them, collect their drops, loot the hold; knocked-out rule; derelict despawn |
| M6 | **Wanted and police combat** | Crimes near the station make you Wanted; police chase and shoot; miners flee; Wanted expires or clears when your home ship is destroyed (not when knocked out) |
| M7 | **Full regression and balance pass** | Every script in `Tools/tests/` passes in one run; numbers tuned in play with you; docs final |

### M1: Retire aggro; jobs, spawner, police and explorers

**Files:**
- **Removed:** `Code/Game/NpcArrival.cs` and `Tools/tests/npc_arrival.cs`.
- **New:**
  - `Code/Npc/NpcJob.cs` (base and routine);
  - `Code/Npc/PatrolJob.cs`;
  - `Code/Npc/ExploreJob.cs`;
  - `Code/Npc/PoliceStation.cs` (marker: patrol centre and range);
  - `Code/Game/NpcSpawner.cs`.
- **Changed:**
  - `Code/Pilots/AIPilot.cs`: flight orders and `Engage`. The default player target and the always-on `Shoot` go.
  - `Code/Interior/Airlock.cs`: only your own ship, stations and (later) `Boardable` ships let you in from outside.
  - `Code/Ships/Ship.cs`, small: NPC ships are created with `RespawnAfterDeath = false`.
- **Prefabs (in the editor):**
  - new `Assets/prefabs/npcs/police.prefab` (Heavy Fighter variant: blue tint, Pulse Lasers, `AIPilot`, `PatrolJob`);
  - new `Assets/prefabs/npcs/explorer.prefab` (Interceptor variant, unarmed, `ExploreJob`);
  - `Assets/prefabs/stations/trade_station.prefab` gains a `PoliceStation`.
- **Scene:** `Assets/scenes/space.scene` loses Wingman, Hunter, Drifter and the `NpcArrival` on the Game Manager, and gets an `NpcSpawner` (2 police, 2 explorers; the miners come in M2).
- **Tests:** `trade_station.cs` and other scripts that disable `AIPilot`s keep working. `death_respawn.cs` checks "NPC ships still respawn", which changes to "the spawner refills".
- **Docs:** `meta-game.md` (step 6b goes), `weapons.md` (half aggro → police only), `scene-and-content.md`, `architecture.md` (the AIPilot section).

**Test: `Tools/tests/npc_jobs.cs`**
```csharp
// M1: NPC jobs. No aggro; police patrol the station; explorers roam; spawner keeps counts and refills.
// PLAY MODE (WalkableShip), via run_csharp.
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var spawner = scene.GetAllComponents<SpaceBox.NpcSpawner>().FirstOrDefault();
if ( pilot?.HomeShip is null || spawner is null ) return "Need play mode with an NpcSpawner";
var r = new System.Collections.Generic.Dictionary<string, object>();
var station = scene.GetAllComponents<SpaceBox.PoliceStation>().First();
List<SpaceBox.NpcJob> Jobs<T>() where T : SpaceBox.NpcJob => scene.GetAllComponents<T>().Cast<SpaceBox.NpcJob>().ToList();

r["counts at start"] = new { Police = Jobs<SpaceBox.PatrolJob>().Count, Explorers = Jobs<SpaceBox.ExploreJob>().Count };
r["NpcArrival gone"] = scene.GetAllComponents<SpaceBox.AIPilot>().All( a => a.Ship.Weapons.Count == 0 || a.GetComponent<SpaceBox.PatrolJob>() is not null );

// Fly the player near the station and through the explorers' space for 20 s: nobody may fire.
var ship = pilot.HomeShip;
pilot.TakeHelm( ship.GetComponentInChildren<SpaceBox.Helm>() );
SpaceBox.PlayerInventory.Local.Add( SpaceBox.Items.Fuel, 10 );
ship.GetComponent<SpaceBox.ShipLoadout>().LoadFuelFromInventory( SpaceBox.PlayerInventory.Local, Array.FindIndex( SpaceBox.PlayerInventory.Local.Slots, s => s?.Item == SpaceBox.Items.Fuel ) );
ship.WorldPosition = station.WorldPosition + new Vector3( 3000, 0, 0 );
bool anyFired = false; float policeMaxFromStation = 0; float explorerTravel = 0;
var startPos = scene.GetAllComponents<SpaceBox.ExploreJob>().ToDictionary( j => j, j => j.WorldPosition );
var t0 = Time.Now;
while ( Time.Now - t0 < 20f )
{
	foreach ( var a in scene.GetAllComponents<SpaceBox.AIPilot>() ) anyFired |= a.Ship?.LastInput.FirePrimary == true;
	foreach ( var p in scene.GetAllComponents<SpaceBox.PatrolJob>() )
		policeMaxFromStation = MathF.Max( policeMaxFromStation, p.WorldPosition.WithZ( 0 ).Distance( station.WorldPosition.WithZ( 0 ) ) );
	await Task.Delay( 100 );
}
foreach ( var kv in startPos ) explorerTravel = MathF.Max( explorerTravel, kv.Key.WorldPosition.Distance( kv.Value ) );
r["20 s near the station"] = new { anyFired, PoliceMaxFromStation = MathF.Round( policeMaxFromStation ), station.PatrolRadius, ExplorerFurthestTravel = MathF.Round( explorerTravel ) };

// Refill: destroy one explorer; the spawner replaces it after the (shortened) delay.
spawner.RefillDelay = 2f;
var victim = Jobs<SpaceBox.ExploreJob>().First().GetComponent<SpaceBox.Ship>();
victim.TakeDamage( 99999 );
await Task.Delay( 500 );
r["right after the kill"] = new { Explorers = Jobs<SpaceBox.ExploreJob>().Count( j => !j.GetComponent<SpaceBox.Ship>().IsDead ) };
await Task.Delay( 3000 );
r["after refill delay"] = new { Explorers = Jobs<SpaceBox.ExploreJob>().Count( j => !j.GetComponent<SpaceBox.Ship>().IsDead ) };

// NPC airlocks are locked from outside.
var pol = Jobs<SpaceBox.PatrolJob>().First().GetComponentInChildren<SpaceBox.Airlock>();
r["police airlock usable from outside"] = pol.CanInteract( pilot.Character );

pilot.LeaveHelm();
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return "done";
```
**Expect:**
- 2 police and 2 explorers at the start;
- `anyFired` false;
- police within `PatrolRadius` plus a margin;
- explorers have travelled thousands of units;
- the explorer count dips to 1, then refills to 2;
- the police airlock is false.

### M2: Ship cargo and miners; 40% cargo loss

**Files:**
- **New:**
  - `Code/Items/ShipCargo.cs`;
  - `Code/Items/CargoLoss.cs`;
  - `Code/Npc/MineJob.cs`.
- **Changed:**
  - `Code/Items/Inventory.cs`: extract `ItemContainer`; `PlayerInventory` derives from it with no behaviour change.
  - `Code/World/Mineable.cs`: `Mine` takes an `ItemContainer`, and stays silent for NPCs when full.
  - `Code/Weapons/MiningLaser.cs`: routes Rock to the owner's inventory or to the ship's `ShipCargo`.
  - `Code/Pilots/PlayerPilot.cs`: `Die()` applies `CargoLoss` before `Scatter`.
  - `Code/Game/NpcSpawner.cs`: adds the miners (3).
  - `Code/Pilots/AIPilot.cs`: the `Hold` order, if M1 didn't already add it.
- **Prefabs (in the editor):** new `Assets/prefabs/npcs/miner.prefab`, a Prospector variant with `ShipCargo` (24 slots), a Mining Laser in fire group 1, `AIPilot` and `MineJob`.
- **Tests:** update `Tools/tests/death_respawn.cs` to expect 60% drops.
- **Docs:** `meta-game.md` (death rule), `plan-meta-game.md` (death decision row points here).

**Test: `Tools/tests/miner_cargo.cs`**
```csharp
// M2: miners fill their holds; full holds stay capped; destruction drops 60%. PLAY MODE (WalkableShip).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var miners = scene.GetAllComponents<SpaceBox.MineJob>().ToList();
if ( pilot is null || miners.Count == 0 ) return "Need play mode with miners spawned";
var r = new System.Collections.Generic.Dictionary<string, object>();
var m = miners[0];
var cargo = m.GetComponent<SpaceBox.ShipCargo>();
var ship = m.GetComponent<SpaceBox.Ship>();
int Rock() => cargo.Count( SpaceBox.Items.Rock );

// It should reach an asteroid, stop, and mine into its hold.
var t0 = Time.Now; int rock0 = Rock();
while ( Time.Now - t0 < 40f && Rock() == rock0 ) await Task.Delay( 200 );
r["started mining"] = new { Seconds = MathF.Round( Time.Now - t0 ), m.State, Speed = MathF.Round( ship.Speed ), Rock = Rock() };
await Task.Delay( 5000 );
r["5 s later"] = new { Rock = Rock(), Speed = MathF.Round( ship.Speed ), m.State };   // ~4 Rock/s, speed ~0

// Fill the hold: it stays put with the beam on, hold unchanged.
cargo.Clear(); cargo.Add( SpaceBox.Items.Rock, cargo.Capacity( SpaceBox.Items.Rock ) );
await Task.Delay( 3000 );
r["hold full"] = new { Full = !cargo.CanAdd( SpaceBox.Items.Rock, 1 ), m.State, Beam = ship.Weapons.OfType<SpaceBox.MiningLaser>().Any( l => l.BeamOn ), Speed = MathF.Round( ship.Speed ) };

// Destroy it with a known hold: 100 Rock + 1 Pulse Laser -> 60 Rock (+ laser 60% of the time) as pickups.
cargo.Clear(); cargo.Add( SpaceBox.Items.Rock, 50 ); cargo.Add( SpaceBox.Items.Rock, 50 ); cargo.Add( SpaceBox.Items.PulseLaser, 1 );
var at = ship.WorldPosition;
ship.TakeDamage( 99999 );
await Task.Delay( 300 );
var drops = scene.GetAllComponents<SpaceBox.Pickup>().Where( p => p.WorldPosition.Distance( at ) < 1500 ).ToList();
r["destroyed miner drops"] = new { Rock = drops.Where( p => p.Item == SpaceBox.Items.Rock ).Sum( p => p.Count ), Laser = drops.Count( p => p.Item == SpaceBox.Items.PulseLaser ) };

// The rule itself, deterministic.
var stacks = new List<SpaceBox.ItemStack> { new( SpaceBox.Items.Rock, 50 ), new( SpaceBox.Items.Metal, 7 ) };
var kept = SpaceBox.CargoLoss.Apply( stacks, 0.4f, seed: 1 );
r["CargoLoss 50 Rock, 7 Metal"] = kept.Select( s => $"{s.Item.DisplayName} {s.Count}" );   // Rock 30, Metal 4

Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return "done";
```
**Expect:**
- the miner starts mining within 40 s and sits at about 0 speed while mining;
- Rock rises about 4 per second;
- with a full hold it stays put, the beam on and the hold unchanged;
- destroying it drops 60 Rock (the laser drops 0 or 1);
- `CargoLoss` gives 30 Rock and 4 Metal.

`death_respawn.cs` now expects 60% of each stack in the pickups.

### M3: `CharacterBase` refactor (no behaviour change)

**Files:**
- **New:** `Code/Characters/CharacterBase.cs`.
- **Changed:**
  - `Code/Player/PlayerCharacter.cs`: derives from it; the moved code goes.
  - `Code/Weapons/Projectile.cs` and `Code/Weapons/Missile.cs`: use the `CharacterBase.All` registry, filtering to characters that are on a spacewalk, so behaviour is unchanged.
- **Not touched:** `PlayerPilot.cs`, `Ship.cs`, `PlayerHud.razor`.

**Test:** rerun the existing scripts, which must give the same results as before:
- `walkable_ship.cs`;
- `all_ships_walkable.cs`;
- `spacewalk_mining.cs`;
- `build_craft.cs`;
- `trade_station.cs`;
- `death_respawn.cs`;
- `inventory.cs`.

Plus one new smoke test, **`Tools/tests/character_base.cs`**:
```csharp
// M3: the player is a CharacterBase; registry, health and hit test behave as before. PLAY MODE (WalkableShip).
var pilot = SpaceBox.PlayerPilot.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
SpaceBox.CharacterBase b = ch;
r["is CharacterBase, registered"] = new { IsBase = b is not null, Registered = SpaceBox.CharacterBase.All.Contains( b ) };

// Inside: ship weapons can't hurt you (unchanged rule).
ch.ApplyDamage( 30, attacker: null ); await Task.Delay( 100 );
r["damage inside from nowhere"] = ch.Health;            // 100

// Outside: damage applies; the hit test matches the old SegmentHits.
var airlock = pilot.HomeShip.GetComponentInChildren<SpaceBox.Airlock>();
ch.PlaceAt( airlock.GameObject ); airlock.Interact( ch ); await Task.Delay( 100 );
ch.ApplyDamage( 30, attacker: null ); await Task.Delay( 100 );
r["damage on EVA"] = ch.Health;                          // 70
var p = ch.WorldPosition;
r["SegmentHits through / beside"] = new { Through = ch.SegmentHits( p - new Vector3( 100, 0, 0 ), p + new Vector3( 100, 0, 0 ) ), Beside = ch.SegmentHits( p + new Vector3( -100, 200, 0 ), p + new Vector3( 100, 200, 0 ) ) };
airlock.Interact( ch );
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return "done";
```

### M4: Hand weapons and the `NpcCharacter` body

**Files:**
- **New:**
  - `Code/Characters/NpcCharacter.cs` (body, health, death, drops; no brain yet: it stands still);
  - `Code/Weapons/HandWeapon.cs` (the hitscan shot, tracer and ammo, called by `CharacterBase.FireHandWeapon`).
- **Changed:**
  - `Code/Items/ItemDefinition.cs`: `ItemKind.HandWeapon` and its stats group.
  - `Code/Characters/CharacterBase.cs`: `FireHandWeapon`; the damage rule for hand weapons inside the same ship.
  - `Code/Player/PlayerCharacter.cs`: `UseHeldItem` fires a held gun, inside or out.
  - `Code/Interior/ShipInterior.cs`: `ClipSegment` (2D segment vs wall boxes).
  - `Code/Weapons/Effects.cs`: a tracer.
  - `Code/UI/PlayerHud.razor`: the rounds count on the held gun's hotbar slot.
  - `Tools/setup_items.py`: Pistol, Rifle, Small Rounds, and their recipes.
- **Assets:** `Assets/items/pistol.item`, `rifle.item`, `small_rounds.item`, and the matching `Assets/recipes/*.recipe`, written by the script.
- **Docs:** `weapons.md` (hand weapons), `meta-game.md` (controls).

**Test: `Tools/tests/hand_weapons.cs`**
```csharp
// M4: craft guns + rounds, shoot an NPC dummy inside (walls block) and on EVA; ammo used; ships unhurt.
// PLAY MODE (WalkableShip).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
foreach ( var ai in scene.GetAllComponents<SpaceBox.AIPilot>().ToList() ) { ai.Enabled = false; ai.Ship.WorldPosition = new Vector3( 0, 0, -200000 ); }
var ship = pilot.HomeShip; var interior = ship.GetComponentInChildren<SpaceBox.ShipInterior>();

// Craft: Pistol, Rifle, Small Rounds from Metal.
inv.Clear(); inv.GiveStarterKit(); inv.Add( SpaceBox.Items.Metal, 40 );
foreach ( var id in new[] { "craft_pistol", "craft_rifle", "craft_small_rounds" } )
	r[$"craft {id}"] = SpaceBox.Recipes.Get( id ).TryCraft( inv );
r["have"] = new { Pistol = inv.Count( SpaceBox.Items.Pistol ), Rifle = inv.Count( SpaceBox.Items.Rifle ), Rounds = inv.Count( SpaceBox.Items.SmallRounds ) };

// Dummy NPC in our own ship, in clear line of sight.
var dummy = SpaceBox.NpcCharacter.Spawn( interior, interior.SpawnPoint.LocalPosition + new Vector3( 200, 0, 0 ) );
inv.ActiveHotbar = Array.FindIndex( inv.Slots, s => s?.Item == SpaceBox.Items.Pistol );
ch.ScriptedAim = dummy.WorldPosition; ch.ScriptedUse = true;
await Task.Delay( 1100 ); ch.ScriptedUse = false;              // ~3 semi-auto shots
r["pistol, clear shot"] = new { dummy.Health, Rounds = inv.Count( SpaceBox.Items.SmallRounds ) };   // 100-45, rounds -3

// Behind a wall: shots are clipped, dummy unhurt. (Place the dummy across a known bulkhead.)
dummy.Health = dummy.MaxHealth;
dummy.PlaceBehindWallFrom( ch );                              // test helper: picks a point with a wall between
ch.ScriptedAim = dummy.WorldPosition; ch.ScriptedUse = true;
await Task.Delay( 1100 ); ch.ScriptedUse = false;
r["behind a wall"] = new { dummy.Health, Clipped = interior.ClipSegment( ch.LocalPosition, dummy.LocalPosition ).Hit };

// Kill it: drops its gun and rounds as interior pickups.
dummy.ApplyDamage( 999, attacker: ch.GameObject ); await Task.Delay( 300 );
r["dummy killed"] = new { dummy.IsDead, Drops = ship.GetComponentsInChildren<SpaceBox.Pickup>().Select( p => p.Item.DisplayName ) };

// Out of ammo: clicks empty.
inv.Remove( SpaceBox.Items.SmallRounds, inv.Count( SpaceBox.Items.SmallRounds ) );
var hullBefore = ship.Hull;
ch.ScriptedAim = ship.WorldPosition; ch.ScriptedUse = true; await Task.Delay( 500 ); ch.ScriptedUse = false;
r["no ammo"] = new { Fired = ch.ShotsFired, HullUnchanged = ship.Hull == hullBefore };

// EVA: rifle at a spacewalking dummy; asteroids/hulls block, ship hulls never take damage.
inv.Add( SpaceBox.Items.SmallRounds, 30 );
inv.ActiveHotbar = Array.FindIndex( inv.Slots, s => s?.Item == SpaceBox.Items.Rifle );
var airlock = ship.GetComponentInChildren<SpaceBox.Airlock>();
ch.PlaceAt( airlock.GameObject ); airlock.Interact( ch ); await Task.Delay( 100 );
var evaDummy = SpaceBox.NpcCharacter.SpawnInSpace( scene, ch.WorldPosition + new Vector3( 0, 400, 0 ) );
ch.ScriptedAim = evaDummy.WorldPosition; ch.ScriptedUse = true; await Task.Delay( 600 ); ch.ScriptedUse = false;
r["rifle on EVA"] = new { evaDummy.Health, ShipHull = ship.Hull == hullBefore };
airlock.Interact( ch ); ch.ScriptedAim = null;
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return "done";
```
(`PlaceBehindWallFrom`, `ShotsFired` and `SpawnInSpace` are small test hooks, like the existing `ScriptedAim` and `ScriptedUse`.)

### M5: Boarding and the captain

**Files:**
- **New:**
  - `Code/Npc/Boardable.cs`;
  - `Code/Npc/CaptainBrain.cs` (the `NpcCharacter` states; it could also live inside `NpcCharacter.cs`);
  - `Code/Interior/CargoHold.cs`.
- **Changed:**
  - `Code/Characters/NpcCharacter.cs`: helm seat, fight, return.
  - `Code/Interior/Airlock.cs`: `Boardable.CanBoard`.
  - `Code/Interior/Helm.cs`: locked unless it's your ship.
  - `Code/World/Pickup.cs`: interior mode.
  - `Code/Npc/MineJob.cs`: pauses while boarded, resumes when the captain is back.
  - `Code/Pilots/AIPilot.cs`: `Idle` when boarded (if needed).
  - `Code/Pilots/PlayerPilot.cs`: the knocked-out rule in `OnCharacterKilled`.
  - `Code/Player/PlayerCharacter.cs`: `OpenCargo`, and closing it when you walk away.
  - `Code/UI/PlayerHud.razor` (+ `.scss`): the Cargo window (two grids, drag and drop, Take All), and the captain's health bar while you're fighting.
  - `Code/Game/NpcSpawner.cs`: despawns derelicts.
- **Prefabs (in the editor):** `Assets/prefabs/npcs/miner.prefab` gets `Boardable`, and the interior gets a `CargoHold` near the rear airlock.
- **Docs:** `meta-game.md` (boarding in the loop), `walking.md` (other ships' interiors).

**Test: `Tools/tests/boarding.cs`**
```csharp
// M5: park behind a mining miner, board via its rear airlock, captain fights, kill, loot; knocked-out rule.
// PLAY MODE (WalkableShip).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();

// Wait for a miner to be holding station on a rock; give it a known hold.
SpaceBox.MineJob m = null; var t0 = Time.Now;
while ( Time.Now - t0 < 40f && (m = scene.GetAllComponents<SpaceBox.MineJob>().FirstOrDefault( j => j.State == SpaceBox.MineJob.States.Mining )) is null ) await Task.Delay( 200 );
if ( m is null ) return "No miner started mining in 40 s";
var mship = m.GetComponent<SpaceBox.Ship>(); var cargo = m.GetComponent<SpaceBox.ShipCargo>();
var board = m.GetComponent<SpaceBox.Boardable>(); var captain = m.GetComponentInChildren<SpaceBox.NpcCharacter>( true );
cargo.Clear(); cargo.Add( SpaceBox.Items.Rock, 40 ); cargo.Add( SpaceBox.Items.Metal, 10 );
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
r["boarded"] = new { InMiner = ch.Ship == mship, Captain = captain.State.ToString(), mship.CruiseControl, Speed = MathF.Round( mship.Speed ), MinerHelmLocked = !mship.GetComponentInChildren<SpaceBox.Helm>().CanInteract( ch ), HoldWhileAlive = mship.GetComponentInChildren<SpaceBox.CargoHold>().CanOpen( ch ) };

// The captain shoots at us (health drops while we stand there).
await Task.Delay( 3000 );
r["captain fired"] = new { captain.ShotsFired, MyHealth = ch.Health };

// Shoot back until it dies.
inv.ActiveHotbar = Array.FindIndex( inv.Slots, s => s?.Item == SpaceBox.Items.Pistol );
t0 = Time.Now;
while ( !captain.IsDead && Time.Now - t0 < 15f ) { ch.ScriptedAim = captain.WorldPosition; ch.ScriptedUse = !ch.ScriptedUse; await Task.Delay( 200 ); }
ch.ScriptedUse = false; await Task.Delay( 500 );
r["captain dead"] = new { captain.IsDead, board.IsDerelict, Drops = mship.GetComponentsInChildren<SpaceBox.Pickup>().Select( p => $"{p.Item.DisplayName} x{p.Count}" ) };

// Loot: Take All moves the hold into our inventory.
var hold = mship.GetComponentInChildren<SpaceBox.CargoHold>();
r["hold opens"] = hold.CanOpen( ch );
cargo.TakeAllInto( inv );
r["looted"] = new { Rock = inv.Count( SpaceBox.Items.Rock ), Metal = inv.Count( SpaceBox.Items.Metal ), HoldLeft = cargo.TotalCount };

// Knocked out: a fresh miner, let its captain kill us; gear goes to its hold, we wake in our ship.
// (Done on a second miner; the test forces the captain's damage for speed.)
var m2 = scene.GetAllComponents<SpaceBox.MineJob>().First( j => j != m );
var c2 = m2.GetComponentInChildren<SpaceBox.NpcCharacter>( true ); var cargo2 = m2.GetComponent<SpaceBox.ShipCargo>();
cargo2.Clear();
ch.TeleportAboard( m2.GetComponent<SpaceBox.Ship>() ); await Task.Delay( 500 );   // test hook: as if boarded
int carried = inv.TotalCount;
ch.ApplyDamage( 999, attacker: c2.GameObject ); await Task.Delay( 800 );
r["knocked out"] = new { pilot.IsDead, InOwnShip = pilot.Character?.Ship == pilot.HomeShip, Health = pilot.Character?.Health, HoldGot = cargo2.TotalCount, carried, InvNow = inv.TotalCount, Captain = c2.State.ToString() };
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return "done";
```
**Expect:**
- **Before boarding:**
  - the miner is boardable while mining, its captain is at the helm and its airlock is at the rear;
  - the airlock is usable from outside.
- **Once aboard:**
  - the captain is `Fighting`, the ship is on cruise control at about 0 speed, its helm is locked, and the hold is closed while the captain lives;
  - the captain fires, and your health drops.
- **After the kill:**
  - the captain is dead, the ship is derelict, and a pistol and rounds have dropped;
  - the hold opens, and Take All gives you 40 Rock and 10 Metal.
- **Knocked out:**
  - you're not dead and are back in your own ship at 100 health;
  - the second miner's hold holds what you carried, and your inventory is empty;
  - its captain is `Returning` or `AtHelm`.

### M6: Wanted and police combat

**Files:**
- **New:** `Code/Npc/Wanted.cs`.
- **Changed:**
  - `Code/Ships/Ship.cs`: `ApplyDamage(amount, position, attacker)` and the `Damaged` event.
  - `Code/Weapons/Weapon.cs`, `Projectile.cs`, `Missile.cs` and `MiningLaser.cs`: pass the attacker.
  - `Code/Characters/CharacterBase.cs`: reports crimes on character damage.
  - `Code/Npc/PatrolJob.cs`: pursuit and `Engage`.
  - `Code/Npc/MineJob.cs`: flees when damaged.
  - `Code/Pilots/AIPilot.cs`: `Engage` tuning (police damage scale).
  - `Code/Pilots/PlayerPilot.cs`: `Wanted` lives here and clears when the home ship is destroyed (`Die()`), not on a knock-out.
  - `Code/UI/PlayerHud.razor` and `Code/UI/FlightHud.razor`: the WANTED timer.
- **Docs:** `meta-game.md` (consequences), `weapons.md` (police fire replaces half aggro).

**Test: `Tools/tests/wanted_police.cs`**
```csharp
// M6: crimes near the station -> Wanted -> police chase and fire; far away -> unseen; expiry; miners flee.
// PLAY MODE (WalkableShip).
var scene = Game.ActiveScene;
var pilot = SpaceBox.PlayerPilot.Local;
var wanted = pilot?.GetComponent<SpaceBox.Wanted>();
if ( wanted is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
var station = scene.GetAllComponents<SpaceBox.PoliceStation>().First();
var ship = pilot.HomeShip;
var miner = scene.GetAllComponents<SpaceBox.MineJob>().First();
var mship = miner.GetComponent<SpaceBox.Ship>();

// Far from the station: shooting a miner is unseen, but it flees.
mship.WorldPosition = station.WorldPosition + new Vector3( station.PoliceRange + 8000, 0, 0 );
mship.ApplyDamage( 5, mship.WorldPosition, ship.GameObject ); await Task.Delay( 500 );
r["crime far away"] = new { wanted.IsWanted, MinerState = miner.State.ToString() };          // false, Fleeing

// Near the station: Wanted, and police switch to pursuit and fire.
mship.WorldPosition = station.WorldPosition + new Vector3( 4000, 0, 0 );
ship.WorldPosition = station.WorldPosition + new Vector3( 5000, 0, 0 );
mship.ApplyDamage( 5, mship.WorldPosition, ship.GameObject ); await Task.Delay( 300 );
r["crime near station"] = new { wanted.IsWanted, Seconds = MathF.Round( wanted.WantedFor ) };   // true, 180
bool policeFired = false; var t0 = Time.Now; float closest = float.MaxValue;
while ( Time.Now - t0 < 15f )
{
	foreach ( var p in scene.GetAllComponents<SpaceBox.PatrolJob>() )
	{
		policeFired |= p.GetComponent<SpaceBox.Ship>().LastInput.FirePrimary;
		closest = MathF.Min( closest, p.WorldPosition.Distance( ship.WorldPosition ) );
	}
	await Task.Delay( 100 );
}
r["police response"] = new { policeFired, Closest = MathF.Round( closest ), States = scene.GetAllComponents<SpaceBox.PatrolJob>().Select( p => p.State.ToString() ) };

// Expiry (shortened): police return to patrol.
wanted.WantedFor = 1f; await Task.Delay( 2000 );
r["after expiry"] = new { wanted.IsWanted, States = scene.GetAllComponents<SpaceBox.PatrolJob>().Select( p => p.State.ToString() ) };

// Attacking police anywhere: Wanted.
var cop = scene.GetAllComponents<SpaceBox.PatrolJob>().First().GetComponent<SpaceBox.Ship>();
cop.ApplyDamage( 1, cop.WorldPosition, ship.GameObject ); await Task.Delay( 200 );
r["hit police"] = wanted.IsWanted;
// Knocked out aboard a miner: still Wanted.
var m2 = scene.GetAllComponents<SpaceBox.MineJob>().First();
pilot.Character.TeleportAboard( m2.GetComponent<SpaceBox.Ship>() ); await Task.Delay( 500 );
pilot.Character.ApplyDamage( 999, attacker: m2.GetComponentInChildren<SpaceBox.NpcCharacter>( true ).GameObject ); await Task.Delay( 800 );
r["knocked out"] = wanted.IsWanted;                       // true
// Home ship destroyed (a fresh start): Wanted cleared.
ship.TakeDamage( 99999 ); await Task.Delay( 300 );
r["home ship destroyed"] = wanted.IsWanted;              // false
Log.Info( string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) ) );
return "done";
```
**Expect:**
- far away: not Wanted, the miner `Fleeing`; near the station: Wanted, 180 s;
- police in `Pursuit`, closing in and firing; after expiry, back to `Patrol`;
- hitting police: Wanted; knocked out: still Wanted; home ship destroyed: not Wanted.

**As built:** the script in `Tools/tests/wanted_police.cs` adds the admin Rock key (numpad 5, editor only), the miner resuming after a shortened flee, an NPC on foot near and far, and the respawn. See [meta-game.md#wanted-and-police](meta-game.md#wanted-and-police).

### M7: Full regression and balance pass

**Files:**
- **Changed:** prefab and item values only (tuned in play with you), and `Tools/setup_items.py` if recipes change.
- **Docs:** this plan's status, `README.md` status, `meta-game.md` "Known gaps".

**Test:** run every script in `Tools/tests/` in one play session, in this order:
1. `inventory`;
2. `spacewalk_mining`;
3. `build_craft`;
4. `ship_equipment`;
5. `death_respawn`;
6. `trade_station`;
7. `npc_jobs`;
8. `miner_cargo`;
9. `character_base`;
10. `hand_weapons`;
11. `boarding`;
12. `wanted_police`.

Then play the loop by hand: stranded start → craft a pistol → find a miner → board → loot → sell at the station → get Wanted → escape.

**As built (2026-12-03):**
- **Regression:** all 15 scripts pass, each in a fresh WalkableShip play session started 12 s before the script runs:
  - the plan's 12;
  - `inventory_ui`, `walkable_ship` and `all_ships_walkable`.

  `flight_metrics` needs the FlightSandbox start mode (a saved scene change) and wasn't run.
- **The two failures older than M1 were test bugs, not game bugs:**
  - `build_craft` step 5: the "full inventory" setup only filled the empty slots, so the 5-Rock refund merged into the part-full Rock stack and the first removal succeeded. The test now tops up the Rock stacks too: the removal is declined when full and refunded with room.
  - `walkable_ship` step 6: the home ship spawns inside the starter asteroid ring (rocks 800–1,200 units out). The 2,000-unit cruise-control coast rammed one, which read as an instant stop. The test now brakes in open space: a steady ~1,600 u/s², stopped in about 1.5 s.
  - `walkable_ship` step 4 (ram an asteroid) had been skipped silently since asteroids became static colliders. It now finds rocks by `Mineable` and runs again.
- **Balance:** the tunables, their values and where each lives are in [meta-game.md](meta-game.md#balance-knobs). Values change only as the user decides in play.

## Later (noted, not this pass)

- **A-life loop:** `MineJob(until full) → TravelJob(station) → SellJob → repeat`, with real NPC sales at the trader and prices that move.
- **Pirates:** hostile NPCs far from the station that attack miners and you.
- **Faction reputation** instead of a single Wanted flag.
- **Boarding** police and explorers, and **hijacking** (taking a ship as yours, once owning several ships exists).
- **Player ship cargo holds** (the same `ShipCargo`), with the mining laser filling the hold instead of your pockets.
- **Captain pathfinding** (waypoints per interior), crews of more than one, and grenades/melee.
- **Multiplayer testing** of all of the above.

## Risks and notes

- **Prospector size and parking:** the Prospector is about 1,190 units long and your tether is 1,500 from your own airlock. Parking "behind" a miner means within about 1,000 units of its rear door. M5's test parks at 900. If that feels cramped in play, raise `TetherLength` in M7.
- **NPCs in 2× walkable hulls cost more:** every NPC now carries an interior hierarchy (walls, helm, airlock). Seven of them are fine; the A-life later may want a lighter variant for non-boardable jobs.
- **Interior pickups are new:** today pickups only exist in world space. The captain's drops need the interior mode in M5 (they're parented to the ship, so they move with it).
- **The `CharacterBase` refactor touches the most-used file:** M3 is its own milestone with no behaviour change, so any regression shows up in the existing scripts before guns and boarding build on it.
