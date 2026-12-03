# Plan: the meta game (survival → mining → crafting → trading)

**Status:** all six milestones built and tested (2026-12-03). See [meta-game.md](meta-game.md) for how it works now and the known gaps.
**Builds on:** walkable ships ([walking.md](walking.md)), weapons ([weapons.md](weapons.md)), flight ([flight-model.md](flight-model.md)).

## The goal

SpaceBox is a sandbox with no win state. The long-term aim is to **make lots of money and own a big ship**; later, to build space stations and hold territory.

The feel we're after is Forager: squeeze everything out of the resources around you, using mechanics that start restricted and open up as you progress.

**The loop this feature set builds:**

1. Your starter Fighter is **out of fuel**.
2. Spacewalk out of the airlock and hand-mine nearby asteroids into **Rock**.
3. Come back inside, enter **build mode**, and place a **Smeltery**. Process Rock into **Fuel** and **Metal**.
4. Fuel the ship and fly.
5. Build a **Crafting Station** and craft a **Mining Laser** to mine far faster from the ship. Later craft weapons and ammo.
6. Board a **trade station** and sell goods to a trader for **credits** (last milestone).

## Decisions

| Topic | Decision |
|---|---|
| Starter ship | **Fighter**, always: at first spawn and after every death. No other ships are available until buying exists (not this pass) |
| Owning ships | One ship per player for now. Buying a ship will *replace* the old one (buying is out of scope this pass) |
| Death | The ship is **completely lost**. Cargo (the player inventory) **scatters as pickups** where you died. You respawn in a fresh starter Fighter with the starter kit. **Changed by [plan-npc-life-boarding.md](plan-npc-life-boarding.md#decisions) (M2, built):** 40% of what you carried, fitted and fuelled is destroyed; 60% scatters |
| Insurance | **Later:** buy your destroyed ship back cheaply. Noted, not built |
| Saving | Server-side concern, not built now. All game state is designed as plain, serialisable data from day one (see [Architecture](#architecture)) |
| Start state | Spawn on foot in the Fighter, **out of fuel**. Asteroids are guaranteed near the spawn |
| Out of fuel | Thrusters are dead until refuelled. **That is the punishment:** with no ship mining laser, you spacewalk, hand-mine Rock (slower) and smelt it into Fuel. Nothing extra to build |
| Stranded later | **Later:** when you break down, an asteroid drifts past so you can never be truly stranded. Noted, not built |
| Leaving the ship | The **helm is at the nose** (E to pilot); the **airlock is at the rear** (E to go outside, and E at it from outside to come back in) |
| Spacewalk (EVA) | Light jetpack drift. Tethered to the ship by a soft pull-back near the limit, with a visible line. Camera world-aligned, keeping you and the ship in view |
| Player health | Yes. NPCs shoot your ship as now, and can **hit you directly during a spacewalk** |
| NPCs | Unchanged: half-aggro bursts at your ship (and you, outside) |
| Number keys | **Hotbar only.** The debug ship-swap keys are removed |
| Hotbar | 6 slots. Keys 1–6 hold, equip or use the item in a slot (tools, weapons, consumables). Only the stack count is drawn, and only when above 1 |
| Inventory | Tab. A 6×4 grid at the bottom centre, above the hotbar, never covering it. Semi-transparent black so you can still see what's happening |
| Inventory open | The camera centres on you and stops following the mouse; your aim rotation is locked. You can still walk (WASD) |
| HUD | On foot: hotbar and health. Piloting: ship HUD. The inventory can open in either; while piloting it may hide the ship HUD |
| Ship equipment | One slot per hardpoint the ship has, shown under **Fire group 1** and **Fire group 2**, plus a **fuel tank** slot. Drag items from the inventory to equip. Any weapon fits any slot |
| Ammo | Gatling and missiles draw ammo from the **player inventory** |
| Fuel burn | Every tick while piloted, at a per-ship base rate (cheap for all ships). **Later:** thrusters change the rate |
| Asteroids | **Static** (they no longer drift when hit), host-owned, mineable, deplete and respawn. Clearly different from background rocks |
| Hand miner | A pistol-like tool that fires a **beam**, not a projectile. Mined Rock goes straight into your inventory |
| Build mode | **B** toggles it, on foot aboard your own ship only (not outside, and no ship build mode yet). Pick a piece from a list UI and place it by hand |
| Removing placed pieces | Building pieces (Smeltery, Crafting Station) **refund their materials** to your inventory. Ship modules (weapons, later thrusters and shields) **return whole** as items. If your inventory can't take it, the action is **declined** with a warning to make room |
| Crafting | Instant. The Smeltery only processes Rock; the **Crafting Station** crafts ship modules and ammo. Each has its own UI. Output goes to your inventory; if there's no room, the craft is declined |
| Craftable modules | **Mining Laser**, **Pulse Laser**, **Gatling Cannon**, **Heavy Missile Launcher**. Weapons cost much more than the Mining Laser. Shields, thrusters and cargo bays come later |
| Trade station | **Last milestone.** You board it on foot and sell to a trader in person |

## Content (starting numbers, all tunable as data)

### Items

| Item | Kind | Stack | Notes |
|---|---|---|---|
| Rock | Resource | 50 | Raw asteroid chunks. Hand miner or mining laser |
| Fuel | Resource | 50 | Goes in the ship's fuel tank slot |
| Metal | Resource | 50 | The crafting backbone |
| Gatling Rounds | Ammo | 200 | One per gatling shot |
| Heavy Missile | Ammo | 10 | One per launch |
| Hand Miner | Tool | 1 | Starter kit, in hotbar slot 1 |
| Mining Laser | Ship module | 1 | A beam weapon that mines; fits any weapon slot |
| Pulse Laser / Gatling Cannon / Heavy Missile Launcher | Ship module | 1 | The existing weapons, now as items |
| Smeltery / Crafting Station | Placeable | – | Not inventory items: placed directly from the build list |

### Recipes

| Where | Makes | From |
|---|---|---|
| Build mode | Smeltery | 5 Rock |
| Build mode | Crafting Station | 5 Metal |
| Smeltery | 1 Fuel | 1 Rock |
| Smeltery | 1 Metal | 2 Rock |
| Crafting Station | Mining Laser | 5 Metal |
| Crafting Station | Pulse Laser | 20 Metal |
| Crafting Station | Gatling Cannon | 30 Metal |
| Crafting Station | 50 Gatling Rounds | 3 Metal |
| Crafting Station | Heavy Missile Launcher | 40 Metal + 10 Fuel |
| Crafting Station | 2 Heavy Missiles | 3 Metal + 2 Fuel |

Rows are in the order each station lists them (`RecipeDefinition.SortOrder`, set by `Tools/setup_items.py`).

### Rates

| What | Rate |
|---|---|
| Hand miner | 1 Rock every ~1.2 s, about 450-unit range |
| Mining laser | About 5× the hand miner, longer range |
| Asteroids | 15–80 Rock depending on size; shrink as mined; respawn elsewhere after a while |
| Fighter fuel burn | About 1 Fuel per 20 s of piloting; bigger ships burn a bit more |
| Player health | 100. An NPC laser hit on a spacewalking player does a few points; it regenerates slowly when out of combat |

## How each piece works

### Inventory and hotbar
- **Storage:** player storage is 6 hotbar slots plus 24 inventory slots. Each slot holds an item and a count, up to the item's stack size.
- **Adding items:** fills existing stacks first, then empty slots. If nothing fits, the action that produced the items is declined, or for mining, the miner shows "Inventory full".
- **Drag and drop:** between inventory, hotbar and ship slots. Dropping onto a stack of the same item merges it; onto a different item, swaps them.
- **Hotbar keys:** 1–6 select the active slot. Left click uses it: fires the hand miner, or consumes a consumable.

### Spacewalks (EVA)
- **Airlock:** an `Interactable` on the rear wall of each ship interior; generated interiors get one automatically. Using it un-parents the character from the ship and puts you outside next to the hull.
- **Movement:** jetpack-style with a little drift (separate tuning from walking indoors).
- **Tether:**
  - *Range:* about 80% of what keeps the ship on screen.
  - *Pull-back:* soft, growing near the limit.
  - *Visual:* a line drawn to the airlock.
- **Getting back in:** E at the airlock.
- **Camera:** world-aligned, framing you and the ship.
- **Getting hit:** the character gets a hitbox in world space while outside, so NPC bolts and splash damage can hit you. Inside the ship you can't be hit.

### Asteroids
- **Two kinds:**
  - *Mineable:* static on the flight plane, solid, with a visual tell (brighter material with ore streaks, plus a hover outline and a health bar).
  - *Background:* below the plane, darker and desaturated, no collision.
- **Owned by the host** and synced, so every player sees the same depletion.
- **A guaranteed cluster** sits near each spawn point.
- **Respawn:** depleted rocks reappear elsewhere in the field after a delay.

### Building (B)
- **Where:** only on foot, aboard your own ship.
- **Placing:** pick a piece from the list. A ghost snaps to a grid in the ship's own coordinates (R rotates). It shows red where placement isn't allowed:
  - outside the floor;
  - overlapping a wall or another piece;
  - blocking the helm, the airlock or a doorway.

  Left click places it if you have the materials.
- **Removing:** right click on a placed piece removes it and refunds its materials, or is declined if your inventory is full.
- **Pieces become walls:** a placed piece is an interior box, so you walk around it.

### Smeltery and Crafting Station
- **Using them:** walk up and press E to open its UI: a recipe list, each recipe's inputs and output, and a Craft button.
- **Crafting:** instant. Takes inputs from your inventory and adds the output; declined with a warning if there's no room.

### Ship equipment and fuel
- **Hardpoints become slots:** each ship's hardpoints become **empty slots** keeping their fire group. The starter Fighter has 2 slots in fire group 1 and 1 in fire group 2, all empty.
- **Equipping:** dragging a module item into a slot equips it (spawns the weapon on that hardpoint). Dragging it out returns the item, which needs room.
- **Ammo:** weapons that use ammo draw it from your inventory; with none, they click empty.
- **Fuel:** the **fuel tank slot** takes Fuel items. The ship burns from it every tick while piloted. At zero, thrusters and rotation are dead and the HUD shows **OUT OF FUEL**. Cruise control still slowly bleeds off speed, so you drift to a halt.
- **Where you can equip:** the ship panel appears above the inventory whenever it's open and you're aboard (on foot inside, or piloting). Not during a spacewalk.

### Death and respawn
- **What counts as death:**
  - your ship is destroyed (while you're aboard or outside);
  - your health hits zero (while outside).
- **What happens:**
  1. Your whole inventory scatters as pickups around the spot.
  2. The ship and everything built in it are gone (equipped modules and fuel included; see question 1).
  3. You respawn on foot in a new Fighter at a spawn point, out of fuel, with a Hand Miner, next to asteroids.
- **Pickups:** float in place and get pulled in when you're close, on a spacewalk or flying past.

### Trade station (last)
- **The station:** one station on the flight plane, using a station model. It has a walkable interior built with the same system as ships, a docking zone, and an airlock-style entrance.
- **The trader:** an NPC interactable with a sell UI. You sell inventory items for **credits** (shown on the HUD).
- **Buying:** nothing to buy yet; ship buying comes next pass.

## Input map

| Key | On foot (inside) | Spacewalk | Piloting | Build mode |
|---|---|---|---|---|
| WASD | Walk | Jetpack | Fly | Walk |
| Mouse | Aim (locked while inventory open) | Aim | Aim / steer | Place ghost |
| Left click | Use hotbar item | Use hotbar item | Fire group 1 | Place |
| Right click | – | – | Fire group 2 | Remove piece |
| 1–6 | Hotbar slot | Hotbar slot | – | – |
| E | Use (helm, airlock, smeltery, station, trader) | Airlock (re-enter) | Strafe right | – |
| F | – | – | Leave helm | – |
| B | Toggle build mode | – | – | Exit build mode |
| R | – | – | – | Rotate piece |
| Tab | Inventory | Inventory | Inventory (+ ship slots) | – |

The old **Score** action on Tab gets rebound. The flight-sandbox mode stays as a developer option, without number keys.

## Architecture

- **Data-driven content:** items, recipes and buildable pieces are **s&box game resources** (`.item`, `.recipe`, `.buildable`), editable in the editor, so balance changes need no code.
- **State as plain data:**
  - `Inventory`: a list of slots with item and count.
  - Ship loadout: what's in each slot, plus fuel.
  - Placed pieces: type and position in the ship's coordinates.
  - Asteroid state.

  Scene objects are built *from* this data. That's what makes server-side saving a matter of serialising the data later.
- **Host-authoritative actions:** move item, craft, build, remove, equip, sell are requests the host validates and applies. In single player the host is you, so this costs little now and avoids a rewrite for multiplayer.
- **UI as one HUD panel** with modes:
  - on-foot HUD (hotbar, health);
  - piloting HUD (the existing ship panel);
  - inventory overlay with the ship-equipment section;
  - crafting window;
  - build list;
  - warning toasts.

## Milestones

Each ends with something testable in the editor and an automated check where it makes sense.

| # | Milestone | Done when |
|---|---|---|
| 1 | **Items and inventory.** Item resources, `Inventory`, hotbar (1–6), Tab inventory UI with drag and drop, HUD split (on foot vs piloting), camera and aim lock while open, number-key swapping removed, Tab rebound | Items can be given, stacked, dragged, swapped and selected; the UI rules hold |
| 2 | **Spacewalks and mining.** Airlock on every ship, spacewalk movement, tether, camera, player health and hitbox; static host-owned mineable asteroids with a visual tell, depletion and respawn; starter cluster; hand-miner beam; pickups | Walk out, mine Rock into your inventory, walk back in; NPC fire can hurt you outside |
| 3 | **Building and crafting.** Build mode (B, list, ghost, grid, rotate, place, remove with refund); Smeltery and Crafting Station with their UIs and recipes; warning toasts | Build a Smeltery from Rock, smelt Fuel and Metal, build a Crafting Station |
| 4 | **Ship equipment and fuel.** Hardpoints become empty slots; ship-equipment UI; equip by drag; Mining Laser (beam weapon that mines); craftable weapons; ammo from inventory; fuel tank slot and burn; out-of-fuel state; start out of fuel | The full early loop works: from being stranded, to flying, to mining with the laser |
| 5 | **Death and respawn.** Ship lost, inventory scattered as pickups, fresh Fighter and starter kit at a spawn point | Die, collect your scattered cargo with the new ship |
| 6 | **Trade station.** Boardable station interior, docking, trader NPC, sell UI, credits | Fly there, walk in, sell, see your credits |

## Later (noted, not this pass)

- Buying ships (replaces your current one), then owning several.
- Ship insurance to buy back a destroyed ship cheaply.
- A rescue asteroid drifting past a broken-down player.
- Shields, thrusters (which affect fuel burn), extra cargo bays and other modules.
- Ship cargo storage (only player storage exists now).
- Build mode from the ship, for space stations, then territory.
- Server-side saving.
- Hull mesh re-tune for some generated interiors (e.g. the Striker).
- A light objectives/tutorial tracker, Forager-style juice (pickup popups, sounds, effects) and item icons (placeholders at first).

## Open questions (my defaults in brackets; say if wrong)

1. **On death, items in the ship's slots** (equipped weapons, fuel): scatter with your cargo, or are they destroyed with the ship? [Scatter: they're items too]
2. **Removing a building piece:** right click in build mode on the piece? [Yes]
3. **Mining with the ship laser:** Rock goes straight into your inventory even while piloting? [Yes, since there's no ship cargo yet]
4. **Picking up scattered cargo:** can the ship collect pickups by flying through them, as well as a spacewalking character? [Yes]
5. **Spacewalk death:** if you die outside while your ship is fine, the ship is still lost (as written), or do you respawn inside your intact ship? [Ship lost; death is death]
6. **Number balance:** the costs and rates above are a starting guess; fine to tune in play?
