# Meta game: how it works

The survival, mining, crafting and trading loop from [plan-meta-game.md](plan-meta-game.md), as built (2026-12-03).

## The loop in play

1. You spawn **on foot in a Fighter with an empty fuel tank** and a **Hand Miner** in hotbar slot 1.
2. Walk to the **airlock** at the back of the ship (E) to go on a **spacewalk**. You're tethered to your ship.
3. Hold left click on an asteroid to mine **Rock** into your inventory. Mineable asteroids are the tinted ones on your level; the darker ones below are background.
4. Back inside (E at the airlock), press **B** and place a **Smeltery** (5 Rock). E opens it: turn Rock into **Fuel** (1 Rock each) and **Metal** (2 Rock each).
5. Open the inventory (**Tab**) and drag Fuel into the ship's **FUEL** slot. Take the **helm** (E at the nose) and fly.
6. Build a **Crafting Station** (5 Metal), craft a **Mining Laser** (5 Metal), and drag it into a **Fire 1** slot. Mine from the ship at about 5× the hand rate. Weapons and ammo cost much more.
   The Crafting Station also makes **hand weapons**: a **Pistol** (8 Metal), a **Rifle** (20 Metal) and **Small Rounds** (2 Metal → 30). Drag a gun into the hotbar, select it and left click to shoot, inside ships and on spacewalks ([details](weapons.md#hand-weapons-on-foot)). Use them to board NPC miners (step 6c).
6b. **The sector has NPC ships doing jobs**, and none of them shoot you unless you're **Wanted** (step 6d): **police** (blue Heavy Fighters) circle the trade station, unarmed **explorers** (Interceptors) cruise across the sector, and **miners** (Prospectors) park at asteroids and mine them into their holds. Their airlocks are locked, except a miner's while it sits mining. Blowing up a miner spills 60% of its hold as pickups. See [NPC jobs](#npc-jobs).
6c. **Board a miner and loot it** (better than blowing it up, which loses 40%). See [Boarding](#boarding):
   - park behind a miner that's sitting at a rock (your tether reaches 1,500 units from your own airlock), spacewalk to its **rear airlock** and press E;
   - the ship stops on cruise control and the **captain** leaves the helm and shoots at you (a weak pistol: 8 damage, bursts, not very accurate). Its health shows at the top of the screen;
   - kill the captain: it drops its **pistol and rounds** on the floor (walk over them), and the ship is **derelict**;
   - E on the **Cargo Hold** crate by the airlock opens the hold next to your inventory: drag items across or press **Take All**. While the captain lives it says "The captain won't let you". The helm is locked ("this isn't your ship");
   - **knocked out aboard** (killed by the captain): not death. What you carried goes into their hold (whatever doesn't fit floats outside), and you wake up in your own ship at full health. The captain heals and goes back to mining, with your stuff aboard;
   - leave mid-fight and the captain walks back to the helm after a few seconds and the miner carries on. A looted derelict is cleared away once nobody's near it, and a new miner arrives later.
6d. **Consequences: Wanted.** Shooting a miner (or any non-police NPC ship, or an NPC on foot) **within 26,000 units of the trade station** makes you **Wanted** for 3 minutes; every new crime restarts the clock. **Attacking police** makes you Wanted anywhere. Far from the station nobody sees it. While you're Wanted the HUD shows a red **WANTED 2:41** (under your health on foot, in the ship panel when flying), and police that see you inside their range leave the patrol, chase your ship and shoot it. Run (past about 33,800 units from the station they give up) or wait it out. A miner you shoot **flees** at full speed for 20 s (it can't be boarded while it runs), then goes back to its rock. See [Wanted and police](#wanted-and-police).
   - Wanted clears **only** when the timer runs out or when your **home ship is destroyed** and you start over in a new one (you've lost the ship and its loot). Being knocked out aboard a miner doesn't clear it. (Paying a fine comes later.)
7. Fly to the **trade station** (about 34,500 units from spawn, ~33,000 across) and **fly straight into a dock** at the end of a spoke (Dock 1 faces the spawn). Park on a pad, and your airlock steps you off onto the dock. Walk down the spoke to the hub and sell to the trader for **credits**. Your ship waits in the dock; its dock airlock takes you back aboard. See [the station](#the-trade-station).
8. **If you die** (ship destroyed, or killed on a spacewalk; being knocked out aboard an NPC ship is softer, see 6c):
   - the ship is gone for good (a spacewalk death loses it too), and with it your **Wanted** status;
   - of your cargo, plus the ship's fitted modules and fuel, **40% is destroyed** and the rest floats where you died as pickups. Each stack keeps `floor(count × 0.6)`; a single item (count 1) survives with a 60% chance. The same rule applies to a destroyed NPC's hold (`CargoLoss`);
   - you respawn in a fresh Fighter.

   Running out of fuel isn't death: it just means hand-mining your way back, which is the punishment.

## Controls

| Key | On foot (inside) | Spacewalk | Piloting |
|---|---|---|---|
| WASD | Walk | Jetpack (drifts) | Fly |
| Mouse | Face the cursor (locked while the inventory is open) | Face the cursor | Aim |
| Left click | Use the held hotbar item: a gun fires (Pistol per click, Rifle while held); the Hand Miner works outside | Same | Fire 1 |
| Right click | – | – | Fire 2 |
| 1–6 | Hotbar slot | Hotbar slot | – |
| E | Helm, airlock (in a dock: step off, or back aboard your docked ship), Smeltery, Crafting Station, trader | Airlock (yours, or a dock's outer door) | – |
| F | – | – | Leave the helm |
| B | Build mode: left click places, R rotates, right click removes (with refund) | – | – |
| Tab | Inventory (plus ship slots when aboard) | Inventory | Inventory (plus ship slots) |
| Numpad 5 | **Admin, editor only:** +100 Metal, +50 Fuel, +500 Rock (each as much as fits) | Same | Same |

`Inventory` (Tab), `BuildMode` (B) and `BuildRotate` (R) are new input actions. Until you restart the editor they work through the raw-key fallback.

The **numpad 5** admin key (`PlayerPilot.GiveAdminKit`, raw key `KP_5`, not an input action; Metal and Fuel go in before Rock so a full bag of Rock can't crowd them out) is a playtest shortcut to skip the stranded-start grind. It only works when `Game.IsEditor` is true, i.e. playing inside the s&box editor, not in a published game. The top-row 5 stays hotbar slot 5.

## What's where

| Piece | File | Notes |
|---|---|---|
| Items and recipes | `Code/Items/` (`ItemDefinition`, `RecipeDefinition`), assets in `Assets/items`, `Assets/recipes` | Data assets you can edit in the editor. `Tools/setup_items.py` writes the starting balance |
| Inventory | `Code/Items/Inventory.cs` (`ItemContainer`, `PlayerInventory`) | `ItemContainer` is the shared slot storage (`Add`, `Remove`, `Exchange`, `Move`, `TakeAllInto`...). `PlayerInventory` adds 6 hotbar + 24 bag slots, the starter kit and credits |
| Ship cargo | `Code/Items/ShipCargo.cs`, `Code/Items/CargoLoss.cs` | A ship's hold (an `ItemContainer`, 24 slots on the miner). On `Ship.Destroyed` it applies `CargoLoss` and scatters the rest |
| Ship slots and fuel | `Code/Ships/ShipLoadout.cs` (`ShipLoadout`, `Hardpoint`) | Each hardpoint is a slot; equipping spawns the item's weapon. Fuel burns while piloted |
| Mining Laser | `Code/Weapons/MiningLaser.cs` | Continuous synced beam; Rock goes to `Ship.OwnerInventory`, or to the ship's `ShipCargo` on an NPC ship |
| Spacewalk, health, hand miner | `Code/Player/PlayerCharacter.cs`, `Code/Interior/Airlock.cs` | Tether to your own ship; projectiles and missiles hit spacewalkers |
| Hand weapons | `Code/Weapons/HandWeapon.cs`, `CharacterBase.FireHandWeapon`, `ShipInterior.ClipSegment` | Pistol, Rifle, Small Rounds. Hitscan; walls block inside, asteroids and hulls outside; characters only |
| NPC characters | `Code/Characters/NpcCharacter.cs`, `CaptainBrain.cs` | A body with 60 health that drops its pistol and rounds when killed. With `IsCaptain` it runs the captain's brain (at the helm, fighting, returning, dead) |
| Boarding | `Code/Npc/Boardable.cs`, `Code/Interior/CargoHold.cs` | `Boardable` on the miner prefab: `CanBoard` (mining or derelict), lets go of the AI while boarded, `IsDerelict` once the captain dies. `CargoHold` opens the Cargo window (derelict only) |
| Asteroids | `Code/World/Mineable.cs`, `Code/Game/AsteroidField.cs` | Static; deplete; respawn. A starter cluster is guaranteed near the spawn: 4 rocks in random slices of an 8-slice ring (750–1,350 out), two neighbouring slices always left empty as a way out; a mined-out starter rock comes back in its own slice |
| Pickups | `Code/World/Pickup.cs` | Pulled in when you're close (on a spacewalk, or flying past). Interior pickups (`SpawnInterior`) lie on a ship's floor and are collected by walking over them |
| Building | `Code/Building/BuildMode.cs`, `CraftingBench.cs` | Grid placement in ship space; placed pieces become walls |
| Trading, station | `Code/Building/Trader.cs`, `Code/Interior/DockZone.cs`, `Tools/setup_station.py` | The station is a static `Ship` with a walkable grey-box interior: four rooms round the hub, four ship docks at the spoke ends |
| Death | `PlayerPilot.Die()` | `CargoLoss` (40% destroyed), scatter the rest, lose the ship, clear Wanted, respawn the starter Fighter |
| Wanted | `Code/Npc/Wanted.cs` (on the player pilot), `PatrolJob`, `MineJob` | Crimes reported from `Ship.ApplyDamage` / `CharacterBase.ApplyDamage` (which now carry the attacker); police pursuit; miners flee. HUD timer in `PlayerHud` and `FlightHud` |
| NPC ships | `Code/Npc/`, `Code/Game/NpcSpawner.cs` | Jobs give the `AIPilot` flight orders; the spawner keeps the counts. Destroyed NPCs don't respawn in place: the spawner sends a replacement after `RefillDelay` |
| HUD | `Code/UI/PlayerHud.razor` | Hotbar, health, inventory with drag and drop, ship slots, build, bench and trade windows, toasts, death screen |

## Tests (`Tools/tests/`, run in play mode via `sbox-cli run_csharp`)

| Script | Checks |
|---|---|
| `inventory.cs` | Stacking, overflow, exchanges declined when full, merge and swap, equip / swap / unequip, fuel loading |
| `spacewalk_mining.cs` | Airlock out and in, tether limit, hand miner yield, a bolt hurting a spacewalker, pickup collection |
| `build_craft.cs` | Placement rules, smelting, crafting, declines (too expensive), removal declined with no room for the refund, removal refunded with room |
| `ship_equipment.cs` | Stranded with no thrust → refuel → fly; mining laser 13 Rock in 3 s (about 5× the hand miner); ammo use |
| `death_respawn.cs` | Both ways to die: ship lost, 60% of each stack scattered (singles 0 or 1), respawn with only the starter kit |
| `npc_jobs.cs` | 2 police and 2 explorers; nobody fires in 20 s near the station; police stay on their ring; explorers travel; a destroyed explorer is replaced; NPC airlocks are locked from outside |
| `trade_station.cs` | The ring stops a ship; fly into Dock 1 (roof hides); step off onto the dock; sell (50 CR); back aboard from the dock airlock; the spacewalk way in through the dock's outer door |
| `miner_cargo.cs` | A miner reaches an asteroid, stops and mines ~4 Rock/s into its hold; a full hold stays capped with the beam on; a destroyed miner drops 60%; the `CargoLoss` rule |
| `character_base.cs` | The player is a `CharacterBase`; registry, damage inside vs on a spacewalk, the hit test |
| `boarding.cs` | Board a mining miner from the rear; captain fights (helm locked, hold shut, ship on cruise control); kill it, collect its drops, Take All; knocked out aboard a second miner; leave a fight; derelict despawn and refill |
| `wanted_police.cs` | Admin Rock key; a crime far from the station is unseen but the miner flees (not boardable) and later resumes; an NPC on foot near vs far; a crime near the station makes you Wanted (180 s), police pursue and fire on your ship; expiry sends them back to patrol; hitting police far away is a crime; knocked out keeps Wanted; home ship destroyed clears it |
| `station_housing.cs` | Flood-fills one housing hall on a 50-unit grid from the road: no sealed rooms, and the road runs dock to dock |
| `hand_weapons.cs` | Craft Pistol, Rifle and rounds; pistol hits an NPC dummy inside, a wall blocks it, ship damage can't reach it inside; it drops its gun and rounds; empty clicks; rifle on a spacewalk; a hull blocks the shot; ships never hurt |

## The trade station

Station_01 (the 4-spoke wheel) at **1.5× real size**: ~33,300 across (ring band 13,200–16,630 from the centre), big enough to fly your ship into. Built by `Tools/setup_station.py`, which writes `prefabs/stations/trade_station.prefab` through the editor; the scene instance sits at 34000, 6000. Only the trader works so far; the other rooms are empty, ready for their features. All six Synty stations are imported (`models/props/sm_ship_station_0N`) for other stations later: [side by side](images/station-candidates.png) (top 01, 02, 03; bottom 04, 05, 06).

![Walkable layout, hull hidden](images/station-layout.png)

- **Hub:** a 12-sided room (apothem 2,450) with a cross-shaped plaza and a room in each quadrant, each opening onto the plaza: Shipyard (-X,+Y), Missions (+X,+Y), Trader (-X,-Y), Bar & Casino (+X,-Y).
- **Spokes:** a 2,600-wide corridor down each (nearly the spoke tube's full width), hub to dock, ~10,850 long (~45 s walking). It opens into the hub through a doorway as wide as the plaza arm (1,000).
- **Housing** (the ring halls): a curved hall through the ring between each pair of neighbouring docks (radius 14,000–16,400), open at both ends onto the docks' sides. Across it: a row of houses against the inner wall (850 deep), a 700-wide **road** down the middle, and a row against the outer wall. Two 600-wide cross **alleys** cut each row into three blocks. Each block is a run of houses 950–1,500 wide with party walls between them; each house has 2–4 rooms that only open onto each other, 1 (sometimes 2) doors onto the road and, at a block's end, sometimes a side door onto the alley. Every house gets its own floor tint (neighbours differ). The layout comes from a fixed seed per hall (`random.Random(hall name)` in `housing()`), so rebuilding gives the same streets; change the constants under "Housing" in the script to reshape them. Built for later "break in and clear the house" missions. [Close-up](images/station-housing.png).
- **Docks** (one per spoke end: Dock 1 at -X facing the spawn, Dock 2 +Y, Dock 3 +X, Dock 4 -Y): 8,240 wide × 2,750 deep, open to space on the outside (a low rail stops walkers, ships fly over it). Three marked pads, each 2,500 × 2,000 (the Bomber, the biggest player ship, is ~1,730 × 2,370), and a walkway along the hub side.
  - A `DockZone` marks each dock. While you're over one (flying in, parked or walking), the station's hull is hidden for your camera so you can see under the roof.
  - Your ship's airlock with its door inside a dock steps you straight onto the dock (**Disembark**); the dock's airlock takes you straight back aboard your ship if it's parked in that dock (**Board your ship**). Parked outside, you can still spacewalk to a dock's **outer door** and **Enter station**.
- **Floor** at z -400, ships hover over it at z 0. Each room has a tinted floor (`InteriorBox.GreyboxColor`) and a floor label (`TextRenderer`).
- **Hull collider:** a hub cylinder, spoke boxes, dock back walls and 72 ring segments that leave a gap at each dock mouth, so ships fly into the docks but not through the ring. `Ship.FootprintOverride` (16,630) gives `Ship.Radius` for AI avoidance and keep-outs.
- **Keep-outs:** the asteroid field skips anything within a station's footprint + 2,000, and the NPC spawner re-rolls rim spawns that land inside one (+1,500).

## NPC jobs

The first steps of [plan-npc-life-boarding.md](plan-npc-life-boarding.md) (M1 and M2), as built (2026-12-03).

- **No aggro.** No NPC fires unless its pilot has been told to `Engage` a target, and only police do that, at a Wanted player ([Wanted and police](#wanted-and-police)).
- **Population:** an `NpcSpawner` on the Game Manager holds a table of entries (name, prefab, count, spawn area). Today: **2 Police** spawned on the station's patrol ring, **2 Explorers** and **3 Miners** spawned on the sector rim.
- **Losses:** a destroyed NPC ship is cleared after `WreckLifetime` (3 s) and a replacement arrives after `RefillDelay` (30 s).
- **Police** (`prefabs/npcs/police.prefab`, `PatrolJob`): circle the nearest `PoliceStation` at its `PatrolRadius` (20,000, outside the hull), drifting in and out by `Jitter` (700) at 60% throttle. The marker sits on the trade station prefab with `PoliceRange` 26,000 (how far they see crimes).
- **Explorers** (`prefabs/npcs/explorer.prefab`, `ExploreJob`): cruise at 80% throttle between far waypoints across the asteroid field's radius, passing the station on about a quarter of legs.
- **Miners** (`prefabs/npcs/miner.prefab`, `MineJob`): Prospectors with a Mining Laser in fire group 1 and a 24-slot `ShipCargo`. Each claims the nearest asteroid no other miner has claimed (leaving rocks within 5,000 units of a player's ship alone), flies to a standoff point just outside the rock, `Hold`s there nose-on and keeps the beam on (about 4 Rock/s into the hold). A mined-out rock means on to the next. **A full hold is capped:** the miner stays put with the beam on and nothing is added. (Later the A-life "go and sell" step starts there.) Shot, it flees (below).
- **Destroyed NPCs** spill their hold: 40% is destroyed, the rest floats out as pickups (same rule as your own death).
- **Airlocks:** from outside, only your own ship, stations and a boardable miner (mining or derelict) let you in.

## Boarding

M5 of [plan-npc-life-boarding.md](plan-npc-life-boarding.md), as built (2026-12-03).

- **`Boardable`** (on `prefabs/npcs/miner.prefab`): `CanBoard` while the `MineJob` is `Mining` or the ship is derelict. While a player is aboard, or the captain is away from the helm, it tells the `AIPilot` to `Idle` and switches it off: the ship sits on cruise control and the job pauses, keeping its rock. When the captain is seated again, both resume.
- **The captain** is the `Captain` child of the miner prefab (`NpcCharacter`, `IsCaptain`, 60 health). States: **AtHelm** (hidden at the helm stand point), **Fighting** (appears at the stand point, faces the nearest player aboard; with line of sight it strafes, keeps 180-550 units away and fires bursts of 2-4 shots, 0.5 s apart with 1-2 s pauses, 8 damage, up to 40 units off sideways; without line of sight it slides along walls toward you), **Returning** (walks to the stand point, snapping there if stuck, then heals) and **Dead**. It never runs out of rounds; it drops 12.
- **Killed:** the ship turns derelict (AI and job off for good), the gun and rounds drop as interior pickups, and the hold opens.
- **Knocked out** (`PlayerPilot.OnCharacterKilled` while aboard a ship that isn't yours and has a `ShipCargo`): inventory into that hold, overflow scattered outside its airlock, you wake at your ship's spawn point at full health, the captain heals and heads back. Anywhere else, normal death.
- **Despawn:** `NpcSpawner` removes a derelict that nobody has been aboard or within `Boardable.WatchDistance` (9,000) of for `DerelictDespawnTime` (45 s); a new miner comes after `RefillDelay`.

## Wanted and police

M6 of [plan-npc-life-boarding.md](plan-npc-life-boarding.md), as built (2026-12-03).

- **Who did it:** `Ship.ApplyDamage(amount, position, attacker)` and `CharacterBase.ApplyDamage(amount, attacker)` carry the attacker (the firing ship for ship weapons, projectiles, missiles and the mining laser; the shooter for hand weapons). Where damage lands, `Wanted.ReportDamage` traces it to a player (their character, the ship they fly, or their home ship).
- **Crimes** (`Wanted.ReportCrime`): damage to a ship with an `AIPilot` (non-police) or to an `NpcCharacter` inside the nearest `PoliceStation`'s `PoliceRange` (26,000); damage to police (`PatrolJob`) anywhere. Your own ship and stations don't count. Each crime sets `WantedFor` to `Duration` (180 s). A toast says "WANTED - ..." when it starts and "No longer wanted" when it runs out.
- **Clearing:** the timer, or `PlayerPilot.Die()` (your home ship destroyed, or a spacewalk death, which also loses it). Not a knock-out. No fines yet.
- **Police** (`PatrolJob`): `Pursuit` while a Wanted player is within `PoliceRange` of their station (kept up to `GiveUpRangeScale` 1.3× that): `Chase` the ship you fly, or your home ship if you're on foot, and `Engage` it (bursts from the Pulse Lasers, [numbers](weapons.md#npc-fire)). Their guns can't reach you inside a ship, but they can destroy it, and a spacewalker near it can be hit. Back to `Patrol` when Wanted clears.
- **Miners** (`MineJob`): any hit (from anyone but itself) → `Fleeing`: full speed 15,000 units away from the attacker, beam off, until 20 s after the last hit, then back to the claimed rock. Not boardable while fleeing.
- **HUD:** red "WANTED m:ss" under the health bar on foot (`PlayerHud`) and in the ship panel while piloting (`FlightHud`).

## Balance knobs

The numbers to tune in play, as of the M7 pass (2026-12-03). Code defaults apply unless a prefab or scene overrides them. Item and recipe values go through `Tools/setup_items.py` (run it with only the changed keys); prefab and scene values go through the editor.

| Knob | Value | Where |
|---|---|---|
| Police damage | Pulse Laser 7 per bolt × `EngageDamageScale` 0.4 = 2.8 per bolt | `AIPilot` default (`Code/Pilots/AIPilot.cs`); the police prefab doesn't override it. It also scales every AI weapon, including a miner's laser on ships |
| Police bursts and aim | `BurstLength` 0.5–1.2 s, `BurstPause` 1.5–3.5 s, `FireCone` 18°, `AimError` 300, `FireRange` 6,825 | `AIPilot` defaults |
| Police gun-run standoff | `ChaseDistance` 2,625 | `AIPilot` default |
| Police chase range and give-up | Pursue inside `PoliceRange` 26,000 of the station; give up past 1.3× (`GiveUpRangeScale`) | `trade_station.prefab` (`PoliceStation`), `PatrolJob` default |
| Patrol ring | `PatrolRadius` 20,000 ± `Jitter` 700 | `trade_station.prefab`, `PatrolJob` |
| Wanted | `Duration` 180 s; crimes count inside `PoliceRange` 26,000 | `Wanted` default (`Code/Npc/Wanted.cs`), `trade_station.prefab` |
| Miner flee | `FleeTime` 20 s after the last hit, `FleeDistance` 15,000 | `MineJob` defaults |
| Captain | `MaxHealth` 60, `CaptainDamage` 8 per shot, `AimError` 40, `Rounds` 12 (never runs dry); bursts of 2–4 shots at `ShotInterval` 0.5 s, `BurstPause` 1–2 s, `ReactionTime` 0.8 s, `ReturnDelay` 4 s | `miner.prefab` (Captain object) + `CaptainBrain` defaults |
| Pistol | 15 damage, 0.35 s, semi-auto, 900 range, 1.5° spread; recipe 8 Metal | `items/pistol.item`, `recipes/craft_pistol.recipe` |
| Rifle | 10 damage, 0.1 s, automatic, 1,300 range, 3° spread; recipe 20 Metal | `items/rifle.item`, `recipes/craft_rifle.recipe` |
| Small Rounds | 2 Metal → 30 rounds, stack 100 | `recipes/craft_small_rounds.recipe`, `items/small_rounds.item` |
| Spawner | 2 police, 2 explorers, 3 miners; `RefillDelay` 30 s | `space.scene` (Game Manager `NpcSpawner`) |
| Derelict despawn | 45 s out of view (`DerelictDespawnTime`; "in view" = a player within `WatchDistance` 9,000) | `NpcSpawner` default, `miner.prefab` (`Boardable`) |
| Tether vs parking | `TetherLength` 1,500 from your airlock; a Prospector is ~1,400 long, so park within ~1,000 of its rear door | `PlayerCharacter` default (`player.prefab` doesn't override it) |

## Known gaps and honest notes

- **Drag and drop isn't covered by the scripts:** they can't click the UI. The equip/move logic underneath is tested; the mouse handling needs you to try it. That includes the **Cargo window** (hold ↔ inventory drag and drop); only Take All is scripted.
- **Not covered by scripts, only by play:** the E toasts ("The captain won't let you", "Locked - this isn't your ship"), how the captain fight feels (pace, cover, accuracy), and the full loop by hand (craft a pistol → board → loot → sell → get Wanted → escape).
- **Police shoot your parked ship while you're boarding:** their guns can't reach you inside a miner, so they shoot your empty home ship. If they destroy it, that counts as your death and also clears Wanted.
- **`flight_metrics.cs` isn't in the regular run:** it needs the FlightSandbox start mode (a saved scene change).
- **NPCs, boarding and Wanted aren't multiplayer-tested:** the host-authority shape is there, but all of it has only run with one player.
- **Multiplayer:** item, credit, fitting, fuel, mining, pickup and quest changes run on the host, reached through requests (`PlayerInventory.Request*`). Calling a change method like `Add` directly on a client logs a warning and does nothing. Craft, sell, equip, build, death drop and quests are still untested from a client. See [plan-multiplayer.md](plan-multiplayer.md).
- **Newly created assets load with default values:** after creating item or recipe assets with `sbox-cli create_asset`, the editor's in-memory copies keep default values until they're reloaded. `Tools/setup_items.py` runs `Tools/reload_resources.cs` for this; an editor restart also works.
- **Placeholder visuals:** item icons are coloured tiles with short names; the Smeltery and Crafting Station are grey-box machines; the trader is a plain citizen.
- **The Striker** still has only a narrow corridor inside (hull re-tune pending).
