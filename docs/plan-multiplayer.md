# Multiplayer plan

Status: **assessment and plan, not started** (2026-12-04). The held-weapon, animation and shot-visibility fixes from the same session are done (see [architecture.md](architecture.md#networking)).

## Should we build client prediction and server reconciliation?

**Not now, and probably not ever for SpaceBox.** Here's why.

### How s&box networking works

s&box networking is **owner-authoritative**, not server-authoritative:
- Every networked object has an owner (a connection). The owner simulates it: it runs `OnUpdate`/`OnFixedUpdate` with `IsProxy == false`.
- Everyone else gets a proxy. The proxy receives the owner's transform (interpolated) and `[Sync]` properties.
- RPCs (`[Rpc.Broadcast]`, `[Rpc.Owner]`, `[Rpc.Host]`) carry events and requests.
- There's no built-in input-command pipeline, rollback or reconciliation. Facepunch's own games build on ownership.

Client prediction exists to hide the round-trip when the **server** moves your character from your inputs. In s&box your own machine already moves your character, so input applies on the same frame with zero latency. Prediction would solve a problem the engine doesn't have.

### What was measured (2026-12-04)

A host plus a scriptable client (see [workflow.md](workflow.md#multiplayer-testing)). The client walked its own character for 2 s:
- **Average speed:** 240 u/s, exactly `MaxSpeed`.
- **Snap-backs:** none. Nothing on the network fights the client's own movement.
- **Frame rate:** about 60 fps (a background window is capped by `fps_max_inactive`), with uneven frame times of 3–35 ms and GC pauses. Two copies of the game on one PC make each other worse.

### Causes of the bad client feel

| Problem | Cause | Fix |
|---|---|---|
| **A client can't fly a ship it didn't spawn** | Dock ships (and every host-spawned ship) are owned by the host. When a client takes the helm, the client's copy is a proxy, so `Ship.OnFixedUpdate` skips it. The host's copy has no pilot, because `Possess` and `ClaimHomeShip` ran only on the client. The claim and rename never reach the host either. | Phase 1 (ownership) |
| Low or uneven client frame rate when testing on one PC | Two instances share one CPU and GPU, and the unfocused one is capped. GC pauses add to it. | Test across two PCs; profile GC (`perf_memory`) later |
| Inventory, asteroids and pickups differ per machine | Run locally on each client, not networked | Phase 2 (host-validated actions) |

## The recommended model

**Owner-authoritative movement, host-authoritative economy.**
- **You own your body and the ship you fly:** zero input lag, no prediction needed.
- **The host owns the world:** NPCs, asteroids, pickups, docks, quests and the economy.
- **Players request changes:** a player asks the host to change shared state (`[Rpc.Host]`), and the host validates and applies them.
- **Shooting favours the shooter:** the shooter detects hits on what they see, and the victim's owner applies the damage (as now).

The trade-off is cheating: a modified client could teleport or speed-hack its own body. For co-op or PvE with friends, that's the right trade. For public PvP, add host-side sanity checks (Phase 4) rather than full prediction.

## Phases

### Phase 1: ship ownership (fixes the client flying problem)
**Done 2026-12-04** (as built: `OwnerTransfer.Fixed`, so only the host hands ships out; `PlayerPilot.RequestHelm`/`HelmRefusal`; `Ship.IsClaimed`/`ClaimedBy` synced from the host; `SpaceGameManager.OnDisconnected` unclaims a leaver's ships). Tested: a client claims a dock ship, owns it and flies it, and the host sees it move. The two-client race is untested (the host handles requests one at a time, so the second sees the ship claimed).

1. Spawn ships with `OwnerTransfer.Request` (dock ships, NPC ships) or `Takeover`.
   - Taking the helm asks the host: an `[Rpc.Host]` request.
   - The host checks the ship is free (no other pilot, unclaimed or yours) and calls `AssignOwnership(caller)`.
   - The client possesses the ship once it owns it.
2. Make `Ship` react when ownership changes (`IGameObjectNetworkEvents` / checking `IsProxy` each tick). Today `Body.MotionEnabled` is set once in `OnStart` (`Ship.cs:183`). A ship whose owner changes must switch its rigidbody between simulated and kinematic, and hand over its velocity.
3. Move the claim to the host: `ClaimHomeShip` becomes a host-validated request.
   - Home ship, name and `RespawnAfterDeath` are `[Sync]`, or are set by the host.
   - Losing the claim when a player disconnects: `SetOrphanedMode` → host, and the ship becomes unclaimed again (or is despawned).
4. Leaving the helm keeps ownership (cruise control runs on the owner). Give the ship back to the host when its owner leaves the game.
5. **Test:** a client claims a dock ship, flies it, docks it, leaves the helm and walks off. The host sees all of it. Two clients race for one ship, and only one gets it.

### Phase 2: host-validated actions (the economy)
**Done 2026-12-04.** Every change goes through `PlayerInventory.Request*` ([PlayerInventory.Requests.cs](../Code/Items/PlayerInventory.Requests.cs)), `AsteroidField.RequestMine` and `QuestLog.RequestAccept`; the host checks ownership and where the player is, and the contents, credits, fittings, fuel, rocks and quests come back through `[Sync( SyncFlags.FromHost )]`. Ammo is spent on the client straight away (`ConsumePredicted`) and charged on the host when the shot's broadcast arrives. Pickups are host-run. Tested from a client: a direct `Add` is refused, move, fuel unload/load, mining, mining too fast (capped), ship weapon shots seen by the host. Not yet tested from a client: craft, sell, equip, build, death drop, quests.

The code already funnels these through single methods ([meta-game.md](meta-game.md)), so each becomes an `[Rpc.Host]` request plus a synced result:
- **Inventory:** each player's inventory stays player-owned for display. Moves, crafts, trades, sells, quest rewards and pickups are requests the host validates.
- **Asteroids:** owned by the host, with depletion synced (`[Sync]` amount, or a host broadcast). Mining is a request.
- **Pickups:** the host decides who got it (first request wins) and destroys it everywhere.
- **Cargo holds and boarding loot:** the same pattern as pickups.
- **Wanted:** the host already keeps it; check the RPC paths with a client attacker.

### Phase 3: how others look (proxy feel)
**Started:** `NetBodyRotation` (where a proxy looks and aims) and `Ship.EngineOutput` are interpolated. The rest below still needs a look in play.

- Proxies are interpolated by default, which puts them about 100 ms in the past. Fine for walking.
- **Fast ships:** if hits on another player's ship feel unfair, sync velocity and extrapolate visually, or lead the hit test by ping. Measure first.
- **Elevators:** check `HorizontalElevator` with a client rider. Each machine moves its own riders against its own copy of the platform.

### Phase 4: only if there's public PvP
**Done 2026-12-04:**
- **Health is the host's.** `CharacterBase.Health` and `Ship.Hull`/`Shield`/`IsDead` are `[Sync( SyncFlags.FromHost )]`. Both `ApplyDamage`s are `[Rpc.Host]`. Regen, death and ship respawn run on the host; the owner hears through `[Rpc.Owner]` calls (`DamageLanded`, `HitFeedback`, `MoveForRespawn`) and the `BroadcastDeath` broadcast, which raises `Ship.Destroyed` on every machine.
- **The host settles deaths.** When the host kills a player's character or claimed ship it takes the drop (or the knock-out into an NPC hold) right then (`PlayerInventory.HostCharacterKilled`/`HostShipLost`). The player's machine only plays the death out, so skipping it saves nothing.
- **Damage checks** (`DamageCheck.Allow`, [DamageCheck.cs](../Code/Game/DamageCheck.cs)): a client's damage must be credited to something it owns that's alive and armed, the target must be within the attacker's longest weapon reach (plus slack), and damage per target is held to the attacker's weapons' top damage per second (`Weapon.MaxDps`/`MaxHit`/`MaxReach`) with 50% slack and a two-volley burst.
- Tested from a client: writing your own health or hull, unarmed hits, damage credited to another ship and a 5000-point hit are all refused; a legitimate hit lands; the host destroying a client's ship takes the drop and the client respawns.

- **Speed and teleport checks** (`MotionCheck`, [MotionCheck.cs](../Code/Game/MotionCheck.cs)): every 0.5 s the host compares each client-owned character and ship with its last good position, and pulls back (`[Rpc.Owner] PullBack`) a move faster than its top speed ×1.5 plus a flat allowance. Characters aboard are measured ship-locally at `SprintSpeed`, or the elevator's `TopSpeed` along an elevator track; spacewalkers at `EvaMaxSpeed` plus their ship's speed (the tether drags them), and never further from their ship than the tether reaches. Ships at `MaxSpeed × BoostSpeedMultiplier`. A violation must last 0.25 s, because a boarding's position update can reach the host just before its parent change. A move to another frame (boarding, airlock, spacewalk) starts a fresh baseline instead of being measured. Tested from a client: walking and full-speed flight pass; a 3000-unit character teleport and a 20000-unit ship teleport are pulled back; boarding isn't disturbed. Not tested: spacewalks, the elevator.
- **Ships come from the host.** Players never spawn ships: `PlayerPilot.RequestShip` (`[Rpc.Host]`) checks the request, clones the prefab, gives the caller ownership (`OwnerTransfer.Fixed`), claims it for them and hands it over (`[Rpc.Owner] ShipGranted`). A starter ship is only given without a station start and while you have no ship; swaps (`SwapToShip`, `SwapHomeShip`) only in the flight sandbox or while the host runs in the editor (`SpaceGameManager.ShipSwapsAllowed`). Tested from a client: a starter ship asked for in station mode is refused; a swap mid-flight gives the client the new ship, removes the old one and puts them back at the helm. Not tested: the walkable start and the flight sandbox start with a client (both now go through the request).
- **Boarding check:** a character changing frame (ship to ship, ship to spacewalk and back) must go through a door, judged once the change settles (`PlayerCharacter.BoardingAllowed`): out of an airlock to its outer door, in from an outer door to its airlock, or across a dock from one ship's airlock to the other's airlock or the dock's entry with the two ships together. A move the host makes itself is let through (`ExpectAboard`, the knock-out wake-up); a re-parent within one ship is fine if it doesn't move. Anything else is sent back aboard where it came from (`[Rpc.Owner] SendBack`), and that character isn't judged again for a second, so the send-back can land. New characters are parented to the ship's `Interior` too. Tested from a client: a teleport from the station into a far NPC ship is sent back to the same spot; boarding a docked ship from the station's dock airlock and disembarking back are allowed. Not tested: a spacewalk out and back in.
- **Tests that teleport on purpose** with a client connected: set `SpaceBox.MotionCheck.Enabled = false` on the host first (and back to true after).

- **Fuel check** (`ShipLoadout.OnFixedUpdate`, host only, for client-flown ships): the owner counts `FuelBurned`, so the host keeps its own count from what it sees. Fuel burns while the ship isn't on cruise control, or whenever its observed velocity or heading changes (thrust, whatever the client claims). If the owner's count falls more than a unit behind, the host charges the gap by lowering `FuelLoaded`. An empty ship that still speeds up has the speed taken back (`[Rpc.Owner] Ship.SetVelocityFromHost`); a knock from a collision or a blast on an empty tank can trip this too. Tested from a client: honest flight is charged nothing; a client that stops counting is charged at the host's rate until empty; accelerating on an empty tank toward 2500 peaked at 756 and was pulled down.

**Still to test from a client:** player-vs-player hand-weapon fights, missiles, being knocked out aboard an NPC ship, a spacewalk out and back in, the elevator, and the walkable and flight-sandbox starts.

## If prediction is ever really needed

You'd need it only if the host must own every player's movement (competitive PvP with strong anti-cheat). Know the cost first:
- **Control:** the host owns all player bodies and ships. Clients send input structs (`ShipInput` is already one) with sequence numbers.
- **Simulation:**
  - The host simulates the authoritative state and returns it (`SyncFlags.FromHost`).
  - The client simulates the same inputs at once, keeps a history, and replays from the host's state when it disagrees.
- **Ships are the hard part.** They're `Rigidbody` physics, and s&box can't rewind and re-step a single body. Ships would need their own deterministic kinematic integrator.
- **Walking would be easy:** `WalkLocal` is already nearly a pure function of (state, input, dt).
- **Estimated cost:** weeks, with constant tuning of corrections, for latency the owner model doesn't have.

To keep that door open cheaply:
- Keep movement as functions of state, input and dt (`WalkLocal`, the ship's `ApplyThrust`/`ApplyRotation` from a `ShipInput`).
- Don't read input deep inside simulation code.
