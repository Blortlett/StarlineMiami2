# Walking inside ships

In the default game mode you spawn **on foot inside your own ship**. **Every player ship is walkable**: all six are 2× real size, and the number keys swap your home ship (you come with it). You start in the Heavy Fighter. You walk to the helm to fly. When you leave the helm, the ship brakes itself to a stop. The background to this is in [plan-walkable-ships.md](plan-walkable-ships.md).

## Controls

| On foot | |
|---|---|
| WASD | Walk, relative to the screen |
| Mouse | Face the cursor (you always strafe) |
| E | Use what's in front of you (the HUD shows a prompt, e.g. "[E] Take helm") |
| Mouse wheel | Zoom |
| 1–6 | Swap your home ship in place (keeps momentum; you move to the new ship's spawn point, or stay at the helm if you were flying) |

| At the helm | |
|---|---|
| Normal flight controls | See [flight-model.md](flight-model.md#controls) |
| F | Leave the helm: you stand up in front of it, and cruise control takes over |

## How it works

| Piece | File | Job |
|---|---|---|
| `PlayerPilot` | `Code/Pilots/PlayerPilot.cs` | In walkable mode, spawns your **home ship** and your character. `TakeHelm` / `LeaveHelm` switch between walking and flying. `CurrentShip` is the ship you're flying, or your home ship when on foot |
| `CharacterBase` | `Code/Characters/CharacterBase.cs` | What any person shares: a citizen model parented to the ship, walking in the ship's local space (`WalkLocal`: fast acceleration, faster deceleration, no momentum, walls via `ResolveCircle`), health and the hit test. The base for the player now and NPC crew later ([architecture](architecture.md#characters-characterbasecs-playercharactercs)) |
| `PlayerCharacter` | `Code/Player/PlayerCharacter.cs` | Your body, a `CharacterBase`: turns WASD into a walk wish, faces the mouse, and picks the nearest `Interactable` in range as its `Focus`. Also spacewalks, the hand miner and build mode |
| `ShipInterior` | `Code/Interior/ShipInterior.cs` | Sits on an `Interior` child of a walkable ship. Collects the walls, handles the character's wall collision, draws the grey-box, and hides the hull for your camera while you're on foot |
| `InteriorBox` | `Code/Interior/InteriorBox.cs` | A wall or floor panel with a size and an editor gizmo. **Not a collider**: walls never affect the ship's physics |
| `Interactable` / `Helm` | `Code/Interior/` | Things you can press E on. The helm hands the ship to your pilot and has a `StandPoint` you return to when you leave. An interactable can also be shown but refused (`Refusal`): E then shows a toast instead, e.g. another ship's helm, "Locked - this isn't your ship" |
| `CargoHold` | `Code/Interior/CargoHold.cs` | E opens the Cargo window on the ship's `ShipCargo` (on an NPC ship only once it's derelict) |
| `Ship` cruise control | `Code/Ships/Ship.cs` | With no active pilot, the ship brakes on its reverse thrusters and stops spinning. The HUD shows "CRUISE CONTROL" |
| `ShipCamera` on-foot mode | `Code/Camera/ShipCamera.cs` | Closer in (`FootHeight`), centred on you, and **turns with the ship** so the interior always looks upright. Blends smoothly between modes; each mode keeps its own zoom |

### Why walls are local-space maths, not physics

The ship moves on the physics tick but is *drawn* smoothed between ticks. A physics trace checks where the ship physically was on the last tick, while you see the character where the ship appears. At cruise speed those can differ by about 50 units, enough to walk through a wall.

So the character moves in the ship's own coordinates, and the walls are rectangles in those same coordinates. The two can never disagree, the interior never changes the ship's mass or how it hits asteroids, and it costs almost nothing.

### Hiding the hull (and later just the roof)

`ShipInterior` gives the objects listed in `HideWhenInside` a tag unique to that ship; by default that's the whole `Visual`. While you're on foot aboard, *your* camera stops rendering that tag. Other players still see the hull, and so do you when flying. Once the hull is split into roof and body in Blender, list only the roof in `HideWhenInside`.

### Verified (`Tools/tests/walkable_ship.cs`)

| Check | Result |
|---|---|
| Walls, ship stationary | Never overlapped |
| Walls, ship at 2,600 u/s spinning 90°/s | Never overlapped |
| Walls, while ramming an asteroid | Never overlapped |
| Drift relative to the ship with no input | 0 units |
| Take the helm | The pilot gets the ship, the body hides, cruise control turns off |
| Leave the helm | You're placed exactly on the stand point, cruise control turns on |
| Cruise control | From 2,500 u/s + 60°/s it brakes at a steady ~1,600 u/s² and stops in about 1.5 s (Fighter, in open space: the test moves clear of the starter asteroid ring first) |

## The ships' interiors

![Every player ship's hull from above, with its interior walls (orange), floors (blue), helm (green bar), helm stand point (green dot) and spawn point (yellow).](images/interiors.png)

*Regenerate this picture with `python Tools/interior_overlay.py`.*

- **Heavy Fighter:** a hand-made layout (hall plus cockpit).
- **Other five:** generated from their hull meshes by `Tools/greybox_interiors.py`:
  1. `Tools/hull_profile.py` rasterises the hull triangles into a top-down height map.
  2. It finds the body along the length: the contiguous strip around the centre line that's at least 55% as thick as the thickest point. Wings and fins are thin, so they drop out.
  3. The generator smooths the widths and merges them into sections.
  4. It adds side walls, bulkheads where the width steps, and end walls, then puts the helm at the nose and the spawn point in the widest section.

| Ship | Interior length (units) | Notes |
|---|---|---|
| Interceptor | ~690 | Cabin that widens in the middle |
| Fighter | ~400 | Compact cabin plus a narrow cockpit |
| Striker | ~620 | **Tight spine corridor only (~40 wide).** The body is a thin spine between two side pods; it needs a custom layout that uses the pods |
| Heavy Fighter | ~780 | Hand-made |
| Bomber | ~1,240 | Seven sections, the roomiest |
| Prospector | ~1,190 | Big front hall plus a long tail corridor |

`Tools/tests/all_ships_walkable.cs` swaps through all six. On every ship it checked:
- spawn and stand points are clear of walls;
- you never walked through a wall, with the ship still or at 2,600 u/s spinning 90°/s;
- the helm round trip works.

It also checked that swapping ship while flying puts you at the new helm.

## Making a ship walkable

1. **Scale it up.** Give the model a class scale in `Tools/import_art.py` (`CLASS_SCALE`), e.g. `2.0`, and run the script. Move its hardpoints out to match (`Tools/mount_loadouts.py`).
   - **Quick route:** add it to `SHIPS` in `Tools/greybox_interiors.py` and run that script; it generates the interior (steps 2–4) and sets the mass. Check the result with `Tools/interior_overlay.py`, then fine-tune in the editor.
2. **Add an `Interior` child** to the ship prefab, with a `ShipInterior` component. Set its `FloorHeight` (ship-local z the character stands at) and its `SpawnPoint`.
3. **Lay out `InteriorBox`es** as children of the interior:
   - **Walls** block the character.
   - **Floors** are only drawn.
   - Rotate boxes around Z only.
   - Measure the hull first. The Heavy Fighter numbers came from slicing the mesh along its length; see `Tools/greybox_heavy_interior.py` for the layout and how it was derived.
4. **Add a `Helm`.** Give it a wall box of its own so you can't walk through the console, plus a `StandPoint` child facing it.
5. **Make it the home ship.** Set the player prefab's `StartingShip` to it. The Game Manager's `Mode` must be `WalkableShip`.
6. **Test it.** Run `Tools/tests/walkable_ship.cs` in play mode.

`Tools/greybox_interiors.py` rebuilds interiors through the editor and can be re-run. It replaces the whole `Interior` child, so once you start editing a ship's interior by hand, remove that ship from the script's list (or move its layout into `PRESETS`).

## Other ships' interiors

You can walk inside ships that aren't yours: stations (through their airlock) and boarded NPC miners ([boarding](meta-game.md#boarding)). It works the same way as your own ship: the character becomes a child of that ship, walks in its local space, and that ship's hull hides for your camera. Leaving through its airlock puts you on a spacewalk tethered to your own ship, as always. Aboard someone else's ship you can be shot by hand weapons fired aboard it (the captain), the helm is locked, and items on the floor (the captain's drops) are collected by walking over them.

## Known limits / next up

- **Grey-box only:** for now the whole hull hides while you're on foot. The next art step is slicing the body roof in Blender and building the interior from the pack's modular kit.
- **Animation helper:** `CitizenAnimationHelper` is marked obsolete by the engine (it uses the older animation-graph system). It still animates the citizen. The phase 3 polish would move to the newer animation graph parameters.
- **Bigger ships feel slower:** the five ships moved to 2× kept their speeds in units, so relative to their size they feel slower (and heavier). Re-tune per ship if any feel off. Their masses went up ×4.
- **Ship swapping:** number keys are a stand-in for a shipyard or hangar later.
- **Character size on screen:** the citizen is small at the default on-foot zoom (`FootHeight` 1400). Zoom in with the wheel, or lower `FootHeight` on the Camera.
- **Not built yet:**
  - other players can't walk on your ship;
  - there's no knockback when the ship is hit;
  - if your ship is destroyed while you're aboard, you vanish with it and reappear standing where you were when it respawns.
