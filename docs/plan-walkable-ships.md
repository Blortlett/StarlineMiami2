# Plan: walkable ships

**Status:** approved 2026-12-03. Phases 1, 2 and 4 are done; phase 3 is mostly done; phase 5 (art) is next. See [walking.md](walking.md) for how it works now.
**Test ship:** Heavy Fighter (`SM_Ship_Fighter_Heavy_02`) at **2× real scale**

## Goal

Let the player get out of the pilot's seat and walk around inside their own ship. The view is top-down, Hotline Miami style: always strafing, always facing the mouse, no sliding. A helm lets them take control of the ship and release it again. When nobody is at the helm, the ship brakes itself to a stop.

This is a test of the idea on one ship. If walking on a moving ship feels right, the rest of the walkable-ship work (mobile bases, capital ships, stations, chests, furnaces, hangars) builds on it.

## Decisions

| Topic | Decision |
|---|---|
| World scale | **Real scale, matching the s&box citizen** (1 unit = 1 inch, citizen about 72 units / 1.83 m). The whole world moves up ×2.62 from the old 0.38× scale ("option A"). Ships are huge next to people, Elite Dangerous style |
| Ship classes | Each class has a scale relative to real (see [Size classes](#size-classes)). **Update 2026-12-03:** all six player ships became walkable at 2× (fighters too), and NPC fighters stay at 1×. Sit-in-only craft come back later as hangar-launched fighters |
| Walking on a moving ship | Simple approach first: the character is parented to the ship and moves in the ship's local space. Only add complexity if this doesn't hold up |
| Character physics | Kinematic, no physics body. High friction: quick to start, stops dead when you let go, never slides |
| Character controls | Always strafing, always facing the mouse. WASD moves relative to the screen |
| Helm | **Use (E)** on foot takes the helm. **F** leaves it, putting you in front of the helm |
| At the helm | The character is **hidden** for now (sitting comes with the art pass) |
| Empty helm | Cruise control turns on automatically and brings the ship to a halt |
| On-foot camera | Rotates with the ship, so the interior always looks upright on screen |
| Roof | Only the **body** of the ship gets a removable roof. The wings are never walkable |
| Ownership | Players walk only on their own ship for now |

## World scale (phase 1)

Before this milestone, every Synty asset was imported at 0.15 of its source centimetres, which is 0.38× real size in s&box inches. The only thing at true scale was the s&box citizen, which is why people looked tiny compared with the art.

The move to real scale:
- **Art:** `Tools/import_art.py` imports at 0.3937 (centimetres → inches), multiplied by each ship's class scale.
- **Numbers:** every value that is a distance or a speed is multiplied by 2.6247 (0.3937 / 0.15). That covers flight stats, weapon speeds, ranges and sizes, AI distances, camera heights, the asteroid field, star and dust depths, the backdrop, set-dressing positions, hardpoint positions and the respawn ring.
- **Unchanged:** angles and turn rates, times, damage, health, and the assist and boost ratios.
- **Why it plays the same:** in a top-down game, how fast something feels is ship-lengths and screen-heights per second. Scaling lengths, speeds and the camera by the same factor keeps it identical. This is measured before and after, not eyeballed.
- **`Tools/rescale_world.py`** does the conversion through the editor. If we ever need to re-scale, it can be run again with a new factor.

## Size classes

| Class | Examples | Scale vs. real | Walkable? | Rough length |
|---|---|---|---|---|
| Cockpit craft | Interceptor, Fighter, Striker, Bomber, Prospector | 1× | No, you sit in it | 12–25 m (470–1,000 units) |
| **Walkable small** (starter mobile base) | **Heavy Fighter (test)** | **2×** | Body only | ~27 m (~1,050 units) |
| Walkable medium | Cruisers | ~1.5–2× | Yes | 80–100 m |
| Capital | Colossal, Carrier, Massive Transport | ~1–2× | Yes | 300–1,200 m, "really large" |
| Stations | Station_01 to Station_06 | Matches capital | Yes | Huge |

Only the Heavy Fighter changes class in this milestone. The rest of the table is the direction of travel.

### The Heavy Fighter at 2×

| | Real size | At 2× | Notes |
|---|---|---|---|
| Overall length | 13.4 m | 26.7 m (~1,050 units) | About an Elite Cobra Mk III |
| Wingspan | 16.6 m | 33 m | Wings aren't walkable |
| Hull height | 5.6 m | 11 m | Lots of headroom |
| Body width (rear 8.4 m) | ~5.2 m | ~10.4 m (~410 units) | About 12 citizens across |
| Body length (rear section) | ~8.4 m | ~17 m (~660 units) | Plus a ~6 m cockpit nose for the helm |

That's about 175 m² of floor, small-apartment sized, with room for a chest and furnace along the walls. The scale is one number in `import_art.py`; we'll revisit it once you've walked around in the grey-box.

## Floating origin (future, not now)

Real scale makes coordinates bigger. Float precision stays fine within tens of kilometres, which covers everything planned so far. If the world ever spans many kilometres, we'll need to re-centre the world on the player periodically.

## How it will work

### New pieces

| Piece | Kind | Job |
|---|---|---|
| `ShipInterior` | Component on a walkable ship | Holds the interior: walls, hull and roof renderers, spawn point, the helm. Hides the roof (the whole hull until it's sliced) for the local on-foot player |
| `Interactable` | Base component | Anything you can press Use on: a prompt ("Take helm"), a range, and an `Interact(character)` call. The helm is the first one; chest and furnace come later |
| `Helm` | Interactable | Hands control of the ship to the player's pilot. Has a stand point |
| `PlayerCharacter` | Component | The on-foot controller: citizen model and animations, local-space movement, mouse aim, Use key |
| `Player` (existing prefab) | Object | Gains a state, either **On foot** or **At helm**, and switches between the character and the existing `PlayerPilot` |
| `ShipCamera` | Existing component, updated | Two modes: flying (as now, world-aligned) and on foot (closer in, centred on the character, rotating with the ship) |
| `Ship` | Existing component, updated | Cruise control: with no active pilot, brake to a stop and stop rotating |
| `ScriptedPilot` | Test helper | A pilot whose input is set from code, so flight can be measured automatically |

### Walking on the ship (the risky part)

- **Movement:** the character is a child of the ship and moves in the ship's **local** space each frame. Ship movement, turns and collision spins carry it along for free.
- **Collision:** interior walls are `BoxCollider`s tagged `interior` and set as triggers, so they never affect the ship's physics. The character sweeps against those only. If triggers inside the ship's rigidbody cause trouble, the fallback is plain box-overlap maths in local space.
- **Jitter:** the ship moves on the physics tick and the engine smooths it between ticks. The character has to follow that smoothed transform. This is the main risk, and phase 2 is there to find out early.
- **Ship takes a hit or rams an asteroid:** the character just goes with it. No knockback for now.
- **Ship destroyed while you're aboard:** you respawn with it, standing at the helm.

### The helm

1. **Taking control:** on foot near the helm, press **E** to take control. The character is hidden, the `PlayerPilot` possesses the ship, and the camera switches to flying.
2. **Leaving:** at the helm, press **F**. The pilot releases, the character appears at the stand point facing the helm, and the camera switches to on foot.
3. **Cruise control:** with nobody at the helm, the ship has no active pilot, so it brakes to a halt. NPCs can still shoot it; the shield regenerates.

### Camera on foot

- **Framing:** top-down, much closer in, centred on the character, with a small lean toward the mouse.
- **Rotation:** turns with the ship's heading, so the cockpit is always at the top of the screen.
- **Transitions:** a short blend when switching modes.

### Roof

- **Art:** the hull is split into **body roof** and **everything else** in Blender: two FBX files, imported as two models on the Visual child.
- **Behaviour:** the roof is hidden only for the local player while they're on foot aboard.
- **Until the roof is sliced:** the grey-box phase hides the whole hull while you're on foot and draws a placeholder floor and walls.

## Phases

**Progress (2026-12-03):**
- **1 done.** Flight feel measured the same before and after the rescale (≤3% difference); the Heavy Fighter is at 2×.
- **2 done.** One deliberate change: walls are local-space maths, not trigger colliders, because physics traces lag the drawn ship by up to about 50 units per tick.
- **3 mostly done.** Citizen model, mouse aim and snappy movement work. Moving the animation to the newer animation-graph system is still to do.
- **4 done.**
- **5 next:** the art pass.
- **6 done** for this stage.

| # | Phase | Done when |
|---|---|---|
| 1 | **Real scale.** `import_art.py` at 0.3937 × class scale; `rescale_world.py` over scene, prefabs and code defaults; the Heavy Fighter at 2× with its hardpoints moved and its flight re-tuned | Measured flight feel (ship-lengths and screen-heights per second) matches the old numbers for every ship except the deliberately re-tuned Heavy Fighter |
| 2 | **Grey-box interior.** `ShipInterior` with a placeholder floor, walls, helm and stand point; hull hidden on foot; simple `PlayerCharacter` walking in local space | You can walk around inside while the ship drifts, spins and bumps asteroids, with no jitter or wall clipping, measured by script |
| 3 | **Character.** Citizen model and animations, mouse aim, friction tuning, on-foot camera | Feels like Hotline Miami: snappy, no slide, always facing the mouse |
| 4 | **Helm and states.** `Interactable` and `Helm`, the On foot / At helm switch, E and F, cruise control, HUD prompt, camera transitions, spawning on foot in your own ship | Walk to the helm, fly, leave the helm, and the ship brakes to a stop by itself |
| 5 | **Art.** Slice the body roof in Blender; import hull and roof; roof toggling; interior from the pack's modular kit | Looks like a real ship interior from above |
| 6 | **Docs** | `docs/` updated, including "how to make a ship walkable" |

## What happens to existing features

| Feature | Plan |
|---|---|
| 1–6 ship swapping | Kept as a **flight sandbox** mode, switched by a setting on `SpaceGameManager`. The new default spawns you on foot in your own walkable Heavy Fighter |
| AI ships | Unchanged, apart from scale |
| Weapons | Only while at the helm |
| Multiplayer | Code stays owner-authoritative: the character and ship are owned by the same player. Still untested |

## Out of scope for this milestone

- Walking on other players' ships, or several players on one ship.
- Hangars, and launching or docking fighters.
- Chests, furnaces and other ship modules (the `Interactable` base is ready for them).
- Making cruisers, capital ships and stations walkable at their class scales.
- On-foot combat, boarding, and character damage.
- Floating origin.
