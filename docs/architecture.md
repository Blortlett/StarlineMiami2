# Architecture

All game code is in the `SpaceBox` namespace under `Code/`.

```
Code/
  Ships/Ship.cs            Base ship component: stats, physics, banking, damage
  Ships/ShipInput.cs       ShipInput struct + FlightMode enum
  Pilots/ShipPilot.cs      Abstract "something that flies a ship"
  Pilots/PlayerPilot.cs    Keyboard/mouse pilot; walkable mode (home ship, helm) or flight sandbox
  Pilots/ScriptedPilot.cs  Pilot driven from code (automated tests)
  Characters/CharacterBase.cs Shared person: citizen body, interior walking, health, hit test, registry, hand-weapon firing
  Characters/NpcCharacter.cs An NPC body: health, death, drops its gun and rounds
  Characters/CaptainBrain.cs The captain's states on NpcCharacter: at the helm, fighting, returning, dead
  Player/PlayerCharacter.cs The player's body (CharacterBase + input, hotbar, spacewalks, building; see walking.md)
  Interior/                ShipInterior, InteriorBox, Interactable, Helm, CargoHold (see walking.md)
  Input/InputActions.cs    Action-with-raw-key-fallback helpers
  Pilots/AIPilot.cs        Flies flight orders (GoTo, Hold, OrbitPoint, Chase, Idle) with avoidance; fires only when engaged
  Npc/                     NpcJob + NpcRoutine, PatrolJob (police), ExploreJob, MineJob, PoliceStation marker, Boardable, Wanted
  Camera/ShipCamera.cs     Top-down camera: flying (world-aligned) and on-foot (ship-aligned) modes
  Weapons/                 Weapon base, PulseLaser, GatlingCannon, HeavyMissileLauncher,
                           Projectile, Missile, Effects, HandWeapon (on-foot guns) (see weapons.md)
  Game/SpaceGameManager.cs Spawns a player per connection
  Game/NpcSpawner.cs       Keeps NPC counts per job prefab, refills losses, clears derelicts
  Game/AsteroidField.cs    Procedural asteroids (solid on the plane, decorative below)
  Game/Starfield.cs        Wrapping parallax stars / dust
  Game/Backdrop.cs         Nebula plane that follows the camera
  UI/FlightHud.razor(.scss) HUD
```

## The core idea: ships and pilots are separate

```
 PlayerPilot ─┐                         ┌─> Rigidbody (velocity, spin)
 AIPilot ─────┼─ BuildInput() ─> ShipInput ─> Ship ─┤
 (future: replay, network, turret...) ─┘   └─> Visual child (banking)
```

- **`Ship`** knows how to fly but not who is flying. Each fixed update it asks its `Pilot` for a `ShipInput` and turns that into physics.
- **`ShipPilot`** is anything that produces a `ShipInput`. A pilot `Possess`es a ship; a ship has at most one pilot.
- **`ShipInput`** is a plain struct (throttle, strafe, turn, aim point, boost). Players and AI produce the same thing, so every stat or flight-model change applies to AI automatically. It's also small enough to send over the network or record later.

### Ship (`Ship.cs`)

A `Component` on the ship's root object, alongside a `Rigidbody` and `BoxCollider`. The 3D model sits on a child object named `Visual`, which the code rotates for banking (the physics root never banks).

On start, the ship:
- configures the rigidbody (no gravity, no built-in damping, locked to the plane);
- resizes the box collider to fit the model (`AutoFitCollider`);
- works out `Radius`, which the AI uses for spacing;
- adds an engine-glow light behind the collider.

Methods marked `virtual` are the extension points:

| Override | For |
|---|---|
| `ApplyThrust(input, dt)` | Different engines, for example a ship with no reverse thrust or a mining ship that locks lateral movement |
| `ApplyRotation(input, dt)` | Different turning behaviour |
| `OnShipFixedUpdate(input, dt)` | Per-tick extras: mining lasers, cloaking, heat |
| `TakeDamage(amount)` / `OnDestroyed()` / `Respawn()` / `GetRespawnPosition()` | Special shields, death behaviour, spawn rules |
| `UpdateWeapons(input, dt)` | Custom firing rules (heat, linked fire) |
| `UpdateVisuals(dt)` | Custom banking or effects |

**Cruise control:** when the ship has no active pilot (nobody at the helm, or the pilot component is disabled), `ApplyCruiseControl` brakes it on its reverse thrusters and stops it spinning; `CruiseControl` is synced for the HUD. Override it for different idle behaviour, e.g. station-keeping.

Public commands: `ToggleFlightMode()`, `ToggleFlightAssist()`, `SetMotion(velocity, yawRate)` (hands over momentum when you swap ships), `ApplyDamage(amount, position, attacker = null)` (an `[Rpc.Owner]` call, so any client can deal damage; the attacker is the shooter's ship or character, raised as the `Damaged(ship, amount, attacker)` event and reported to `Wanted`), and `RefreshWeapons()`.

A disabled pilot component means hands off: the ship gets no input from it.

### Adding a new ship type

**With stats only (most cases):**
1. Add its FBX name to `SHIPS` in `Tools/import_art.py` and run the script.
2. Duplicate a prefab in `Assets/prefabs/ships/`, swap the model on its `Visual` child, and tune the `Ship` stats.
3. Add the prefab to `ShipPrefabs` on `Assets/prefabs/player.prefab`. Its position in the list is its number key.

**With new behaviour:** subclass `Ship` (`public class MiningShip : Ship`), override the hooks above, and use that component on the prefab instead of `Ship`.

### PlayerPilot (`PlayerPilot.cs`)

- **Where it lives:** on the player's own object, not on a ship, so the player can switch between ships. `PlayerPilot.Local` is the pilot for this machine.
- **Two modes (`WalkableMode`, set by the Game Manager):**
  - *Walkable:* spawns your `HomeShip` and a `PlayerCharacter` on foot inside it. `TakeHelm(helm)` possesses the ship and hides the character; `LeaveHelm()` (F) releases it and stands the character at the helm's stand point.
  - Number keys call `SwapHomeShip(i)`: a new home ship in the same spot with the same momentum; the character moves aboard, staying at the helm if you were flying.
  - *Flight sandbox:* starts flying; number keys call `SwapToShip(i)`.
- **`CurrentShip`:** the ship you're flying, or your home ship when on foot. The camera, HUD and hit shake use this.
- **Every frame:** reads the toggles (C, Space, number keys) and projects the mouse onto the flight plane to get the aim point (`MouseOnPlane`).
- **Every physics tick:** `BuildInput` reads the movement keys and maps A/D to strafe or turn depending on the current mode.
- **`SwapToShip(index)`:** spawns the chosen prefab where the current ship is, copies over its mode, assist setting and momentum, possesses it, and destroys the old ship.

### Characters (`CharacterBase.cs`, `PlayerCharacter.cs`, `NpcCharacter.cs`)

- **`CharacterBase`** (abstract component) is what every person shares, player or NPC:
  - the citizen body (`CreateBody`) and its `CitizenAnimationHelper` (`Animate`, fed by the virtual `WorldVelocity`);
  - `Ship` / `Interior`, `PlaceAt(marker)` and `WalkLocal(wish, dt)`: no-momentum walking in ship-local space, walls from `ShipInterior.ResolveCircle`;
  - `Health` (`[Sync]`), `MaxHealth`, `HealthRegen` (`RegenHealth`, 5 s after the last hit);
  - `ApplyDamage(amount, attacker = null)` (`[Rpc.Owner]`). Subclasses decide with `CanBeDamaged(attacker)` and react in `OnDamaged` / `OnKilled`;
  - `SegmentHits(from, to, extra)`: the flattened point-to-segment test projectiles use;
  - `CharacterBase.All`, every enabled character, and `CharacterBase.Spacewalkers`, the ones with `IsEva` set that `CanBeShot`. `Projectile` and `Missile` test `Spacewalkers`, so ship weapons still only reach people outside;
  - the damage rule (`CanBeDamaged`): on a spacewalk anything lands; inside a ship only damage whose attacker is a character aboard the same ship (a hand-weapon shot);
  - hand weapons: `FireHandWeapon(aim)` checks `HeldWeapon`, the fire interval and ammo (`TakeRound`), counts `ShotsFired` and calls `HandWeapon.Fire` ([weapons.md](weapons.md#hand-weapons-on-foot)).
- **`PlayerCharacter`** adds input (WASD, mouse aim, hotbar keys), spacewalks and the tether, the hand miner, focus/interact, the bench and trader windows and build mode. It uses the base damage rule; a hit shakes the camera, and death calls `PlayerPilot.OnCharacterKilled`. Its `HeldWeapon` is the selected hotbar item when it's a gun, rounds come from the inventory, and it can't be shot while seated at the helm.
- **`NpcCharacter`** is an NPC body (M4): `Spawn(interior, localPos)` inside a ship or `SpawnInSpace(scene, pos)` as a spacewalker; 60 health; carries a pistol and 12 rounds and drops them on death (interior pickups inside a ship). With `IsCaptain` it runs the captain's brain (`CaptainBrain.cs`, a partial of the same class): `AtHelm`, `Fighting`, `Returning`, `Dead` ([boarding](meta-game.md#boarding)); a captain fires the pistol at `CaptainDamage` (8) via the `HandWeaponDamage` hook and never runs dry. Placed in a prefab it builds its body and finds its ship in `OnStart`. Test hooks: `PlaceBehindWallFrom(character)`; on the player, `TeleportAboard(ship)`.

### AIPilot (`AIPilot.cs`)

The pilot has no opinions of its own: it flies the **flight order** it was last given, and an `NpcJob` decides which. Each order produces a `ShipInput`, and then avoidance adjusts it.

| Order | Mode | What it does |
|---|---|---|
| `Idle()` | Drive | Retro thrust until stopped (the default) |
| `GoTo(point, speed)` | Drive | Steers at the point; throttle is a P controller on forward speed that falls off near the point. Boosts when far and at full speed. `Arrived(tolerance)` tells the job when it's there |
| `Hold(point, yaw)` | Strafe | Nose to a heading; PD on position along the ship's axes holds it on the point |
| `OrbitPoint(centre, r, dir, speed)` | Drive | `GoTo` a carrot point a little ahead on the circle |
| `Chase(ship)` | Drive | Steers to a point `ChaseDistance` behind the target and matches speed with it. Never accelerates toward the target when inside 60% of that distance. **Gun run:** if the chased ship is also the `EngageTarget` and within `FireRange`, it points its nose at the target instead (the guns only fire inside `FireCone`) and throttles to hold about `ChaseDistance` off, backing off when closer |

**Combat is a separate switch:** `Engage(target)` turns on burst fire at that ship and `Disengage()` turns it off (see [weapons.md](weapons.md#npc-fire)). Only police engage, and only a Wanted player's ship (`PatrolJob`), so no NPC fires at anyone else.

**Mining is another:** `FireAt(point)` holds fire group 1 down aimed at a point (no bursts, no target) and `HoldFire()` lets go. `MineJob` uses it to keep a miner's beam on its asteroid. `Engage` wins if both are set.

On possessing a ship the AI sets its loadout to infinite fuel and `RespawnAfterDeath = false` (that's also the `Ship` default now): destroyed NPCs are replaced by the spawner, not respawned in place.

**Avoidance** (`AvoidShips`):
- For every other live ship, compares positions both now and `LookAheadTime` seconds ahead.
- If either is inside `(Radius + other.Radius) × AvoidRadiusScale`, it pushes away using throttle and strafe. Player ships count for twice that distance (`PlayerSpaceScale`), except the ship we're engaging. Static ships (stations) only get `their Radius + ours × AvoidRadiusScale`, so a patrol can circle close to one.
- This works in either flight mode, because throttle and strafe are always available.

**Asteroids** (`AvoidRocks`, applied before `AvoidShips`, for every order):
- Ships don't bounce off rocks: without this, an NPC that flies into one stays pinned against it at full throttle (explorers and police did, until 2026-12-03).
- Every solid rock on the flight plane is a `Mineable` with a static sphere collider; the avoidance uses the sphere's world centre (the collider's `Center` is offset from the object) and radius.
- It looks along our motion for `RockLookAhead` seconds (at least two ship radii). If that path crosses a rock's clearance circle (rock radius + our `Radius` + `RockClearance`), it strafes us sideways off the line (passing on the right if dead centre) and eases the throttle the closer the rock is, never below 15%, so the strafe can carry us round. Inside the circle, it pushes straight out.
- **The rock we're firing at is exempt** (`FirePoint` within its radius): a miner's standoff point is outside the circle anyway, and it must never be pushed off it.
- Stations are handled by `AvoidShips` (static ships get their hull radius plus ours).

### NPC jobs (`Code/Npc/`)

- **`NpcJob`** (component on the NPC ship, host only): `Begin`, `Tick` (every physics tick while the ship is alive and its pilot is enabled), `End`. A job sets `IsDone` when its goal is met.
- **Chaining:** an `NpcRoutine` on the same ship runs its `Jobs` in order, starting the next when the current one is done and looping. Without a routine, a job is its own routine and restarts itself when done. Today every NPC has one job and no routine.
- **`PatrolJob`:** `Patrol`: `OrbitPoint` around the nearest `PoliceStation` at `PatrolRadius` ± `Jitter`. `Pursuit`: when a `Wanted` player is inside the station's `PoliceRange`, `Chase` + `Engage` their ship (`Wanted.PursuitTarget`: the ship they fly, else their home ship); dropped when Wanted clears or they're `GiveUpRangeScale` (1.3) × the range away.
- **`ExploreJob`:** each leg is a `GoTo` to a far waypoint (or past a station); arriving, or `LegTimeout`, finishes the leg.
- **`MineJob`:** `States` `Searching` → `Travelling` (`GoTo` the standoff point: rock radius + laser muzzle offset + `StandoffGap` out from the rock, on our side) → `Mining` (`Hold` nose-on + `FireAt` the rock). Claims the nearest undepleted `Mineable` that no other `MineJob` has as its `Target`, skipping rocks within `PlayerClearance` of a player's home ship. Re-searches when the rock is depleted or after `TravelTimeout`. A full `ShipCargo` changes nothing (`HoldFull` is exposed for the A-life step later). **`Fleeing`:** on `Ship.Damaged` (from anyone but itself) it `GoTo`s `FleeDistance` (15,000) straight away from the attacker at full speed, beam off, until `FleeTime` (20 s) after the last hit; then it re-plans the standoff to its claimed rock. Not boardable while fleeing.
- **`PoliceStation`:** a marker with `PatrolRadius` and `PoliceRange`, on the trade station prefab.
- **`Wanted`** (on the `PlayerPilot`'s object, added by it): `[Sync] IsWanted`, `WantedFor` (seconds left, `Duration` 180). `Ship.ApplyDamage(amount, position, attacker)` and `CharacterBase.ApplyDamage(amount, attacker)` call `Wanted.ReportDamage(victim, attacker)`, which finds the player behind the attacker (`PlayerOf`: their character, the ship they fly, or their home ship) and calls `ReportCrime(victim)`: police anywhere, or an NPC ship / `NpcCharacter` inside `PoliceRange`, (re)starts the timer. `Clear()` is called only by `PlayerPilot.Die()` (home ship lost). Weapons pass their ship as the attacker (`Projectile`/`Missile` `Settings.Shooter`, `MiningLaser`), hand weapons the shooter.
- **`NpcSpawner`** (Game Manager): `Entries` of name → prefab → count → spawn area (`Station` ring or `SectorEdge`). Spawns them all on start, then watches for losses: a dead ship's wreck is destroyed after `WreckLifetime`, and a replacement spawns after `RefillDelay`.

### ShipCamera (`ShipCamera.cs`)

- **Two modes:** flying (below), and on foot: closer (`FootHeight`), centred on the character, and yawed with the ship so the interior is upright. Switching blends height and rotation, and eases the focus point in with a decaying offset, so it still tracks exactly otherwise. Each mode keeps its own zoom.
- **View (flying):** looks straight down (screen-up = world +X) and never rotates.
- **Position:** the ship's position plus a look-ahead offset of up to `MouseLookAhead × height`, toward the mouse. The offset is calculated in screen space, so the camera and the aim point can't feed back into each other.
- **Height:** mouse wheel zoom between `MinHeight` and `MaxHeight`. With `ScaleWithShipSize`, bigger ships get a slightly higher camera.

### HUD (`FlightHud.razor`)

A `PanelComponent` showing ship name, description, shield/hull bars, armor, a speed bar (orange while boosting), the current mode and assist state, the ship list with the active ship highlighted, and context-sensitive key hints.

## Networking

The code is written for multiplayer. It has had one two-player test (host plus one local client, 2026-12-04, see below); most features are still untested with more than one player:

- **Who decides what:** owner-authoritative for movement (you simulate your own body and the ship you fly), host-authoritative for the world and economy (items, credits, asteroids, pickups, claims, quests). Clients ask through `[Rpc.Host]` requests; results come back through `[Sync( SyncFlags.FromHost )]` state. `Net` ([Net.cs](../Code/Game/Net.cs)) holds the helpers (`IsAuthority`, `CallerOwns`, `InventoryOf`). Details: [plan-multiplayer.md](plan-multiplayer.md).
- **Ships change hands:** taking a helm asks the host (`PlayerPilot.RequestHelm`), which claims the ship if it's free and gives the caller ownership. `Ship` switches its rigidbody between simulated and kinematic when `IsProxy` changes and carries the velocity over (`NetVelocity`, `NetYawRate`).
- **Characters aboard are parented to the ship's `Interior` object, not the ship root.** The engine lets a client parent its networked object only under a networked object it controls (`GameObject.CanChangeParent`), so a client can't parent its character to a ship someone else owns (a dock ship, an NPC ship, another player's ship) and `SetParent` silently does nothing. `Interior` is a plain child at the ship's origin, so `LocalPosition` is still ship-local.
- **Authority:** `Ship` only simulates when `!IsProxy`, so the owner runs the physics and everyone else receives the synced transform. Proxies have `Rigidbody.MotionEnabled = false`.
- **Synced state:** `[Sync]` on `Mode`, `FlightAssist`, `Hull`, `Shield`, `IsDead` and `EngineOutput` (the engine glow, so proxies light up too).
- **Weapons:** the owner decides to fire, then a broadcast RPC spawns a local visual copy of the projectile on every client. Only the shooter's copy deals damage, and that damage goes through the host (`ApplyDamage` is `[Rpc.Host]`, checked by `DamageCheck`); health, death and respawn are the host's. See [weapons.md](weapons.md#how-its-built) and Phase 4 of [plan-multiplayer.md](plan-multiplayer.md).
- **Banking on proxies:** comes from observed motion, so it needs no extra network data.
- **Spawning:** `SpaceGameManager` spawns the player prefab locally when offline. When hosting, `INetworkListener.OnActive` spawns one per connection, owned by that connection. Player ships are made by the host and handed to the player (`PlayerPilot.RequestShip`), never spawned by the client.
- **Station start on clients:** the host sets `PlayerPilot.StartStation` before spawning a pilot, but that property isn't networked. The owner's `OnStart` fills it from `SpaceGameManager.StationStartFor(Scene)`, which each machine works out from its own copy of the scene.
- **Local only:** the background (`AsteroidField`, `Starfield`, `Backdrop`) is generated on each client from a seed and is never networked. Asteroid depletion is the exception: mining asks the host (`AsteroidField.RequestMine`, rate- and reach-checked), and the host broadcasts each rock's state; joiners get it in `OnActive`.
- **Characters on other machines:** a character's owner simulates it and publishes what a proxy needs to draw it: `NetVelocity` (interpolated), `NetHeldWeapon` (item resource path), and the body's visibility, pose and tint (`NetBodyShown`, `NetBodyRotation`, `NetBodyTint`). `IsEva` and `IsOnFoot` are `[Sync]` too. A proxy runs `CharacterBase.ProxyUpdate`: it finds the `Body` that came with the network spawn, works out `Ship`/`Interior` from its parent (so the shooter's hit test sees remote players and NPCs aboard), and animates from the synced values.
- **Hand-weapon shots:** the shooter works out the hit and damage (`HandWeapon.Fire`, no effects), then `CharacterBase.ShotEffects` (`[Rpc.Broadcast]`) plays the recoil, tracer and impact on every machine. Inside a ship the points are sent in the ship's frame.
- **Host-only scene components:** objects saved in the scene (not network-spawned) are never proxies, so `IsProxy` is false on every client. A scene component that must run only on the host checks `Networking.IsHost` too (`NpcSpawner.IsSimulator`).

### Two-player test (2026-12-04)

`network_start_hosting`, then a client instance (see [workflow.md](workflow.md#multiplayer-testing) for one that `sbox-cli` can script), with checks run through `run_csharp` on both sides.
- **Works:** joining (about 17 s), both players on foot in the station plaza, one set of NPCs, client-owned objects replicating their motion to the host, no exceptions on either side.
- **Fixed in this test:**
  - Every joining client spawned its own set of NPCs.
  - Joining clients started in a new Fighter at the world origin instead of at the station.
  - Other players' and NPCs' characters didn't animate or show their held gun on other machines.
  - Hand-weapon shots were drawn only on the shooter's machine.
- **Fixed later the same day:** a client couldn't fly a ship it didn't spawn (Phase 1 of [plan-multiplayer.md](plan-multiplayer.md)), and couldn't even board one (the parenting rule above). The economy moved to the host (Phase 2). Start the test with `network_start_hosting` from a stopped editor: if play was already running, the scene's runtime objects (dock ships) reach the client as unowned local copies.
- **Open:**
  - Both players spawn on the same spot in the plaza.
  - The client logs 41 `ERROR_FILEOPEN` errors for compiled `.item`, `.recipe` and NPC prefab files (`items/*.item_c`, `recipes/*.recipe_c`, `prefabs/npcs/police.prefab_c`). Items still resolve on the client (it loads `items/rifle.item` for a held gun), so these look harmless. Watch for them if items go missing.
  - Walking, flying, docking, combat, mining and boarding haven't been tested from the client's side.

Likely work for the multiplayer pass (the full plan is [plan-multiplayer.md](plan-multiplayer.md)):
- NPC ships are spawned and simulated by the host (`NpcSpawner` and jobs skip proxies). After a host migration the new host's `NpcSpawner` starts with empty lists and would likely spawn a fresh set; untested.

The editor's `network_*` tools (see [workflow.md](workflow.md)) can host and spawn a local client to test this.
