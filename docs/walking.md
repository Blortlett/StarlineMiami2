# Walking inside ships

In the default game mode you spawn **on foot inside your own ship**, the Heavy Fighter (scaled to 2× real size as a starter mobile base). You walk to the helm to fly. When you leave the helm, the ship brakes itself to a stop. The background to this is in [plan-walkable-ships.md](plan-walkable-ships.md).

## Controls

| On foot | |
|---|---|
| WASD | Walk, relative to the screen |
| Mouse | Face the cursor (you always strafe) |
| E | Use what's in front of you (the HUD shows a prompt, e.g. "[E] Take helm") |
| Mouse wheel | Zoom |

| At the helm | |
|---|---|
| Normal flight controls | See [flight-model.md](flight-model.md#controls) |
| F | Leave the helm: you stand up in front of it, and cruise control takes over |

## How it works

| Piece | File | Job |
|---|---|---|
| `PlayerPilot` | `Code/Pilots/PlayerPilot.cs` | In walkable mode, spawns your **home ship** and your character. `TakeHelm` / `LeaveHelm` switch between walking and flying. `CurrentShip` is the ship you're flying, or your home ship when on foot |
| `PlayerCharacter` | `Code/Player/PlayerCharacter.cs` | The on-foot body: a citizen model parented to the ship, moving in the ship's local space. Fast acceleration, faster deceleration, no momentum. Picks the nearest `Interactable` in range as its `Focus` |
| `ShipInterior` | `Code/Interior/ShipInterior.cs` | Sits on an `Interior` child of a walkable ship. Collects the walls, handles the character's wall collision, draws the grey-box, and hides the hull for your camera while you're on foot |
| `InteriorBox` | `Code/Interior/InteriorBox.cs` | A wall or floor panel with a size and an editor gizmo. **Not a collider**: walls never affect the ship's physics |
| `Interactable` / `Helm` | `Code/Interior/` | Things you can press E on. The helm hands the ship to your pilot and has a `StandPoint` you return to when you leave |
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
| Cruise control | From 2,500 u/s it brakes at a steady ~1,400 u/s² (Heavy Fighter) |

## Making a ship walkable

1. **Scale it up.** Give the model a class scale in `Tools/import_art.py` (`CLASS_SCALE`), e.g. `2.0`, and run the script. Move its hardpoints out to match (`Tools/mount_loadouts.py`).
2. **Add an `Interior` child** to the ship prefab, with a `ShipInterior` component. Set its `FloorHeight` (ship-local z the character stands at) and its `SpawnPoint`.
3. **Lay out `InteriorBox`es** as children of the interior:
   - **Walls** block the character.
   - **Floors** are only drawn.
   - Rotate boxes around Z only.
   - Measure the hull first. The Heavy Fighter numbers came from slicing the mesh along its length; see `Tools/greybox_heavy_interior.py` for the layout and how it was derived.
4. **Add a `Helm`.** Give it a wall box of its own so you can't walk through the console, plus a `StandPoint` child facing it.
5. **Make it the home ship.** Set the player prefab's `StartingShip` to it. The Game Manager's `Mode` must be `WalkableShip`.
6. **Test it.** Run `Tools/tests/walkable_ship.cs` in play mode.

`Tools/greybox_heavy_interior.py` builds the Heavy Fighter's interior through the editor and can be re-run. Once you start editing the interior by hand in the editor, stop using the script, because it replaces the whole `Interior` child.

## Known limits / next up

- **Grey-box only:** for now the whole hull hides while you're on foot. The next art step is slicing the body roof in Blender and building the interior from the pack's modular kit.
- **Animation helper:** `CitizenAnimationHelper` is marked obsolete by the engine (it uses the older animation-graph system). It still animates the citizen. The phase 3 polish would move to the newer animation graph parameters.
- **Character size on screen:** the citizen is small at the default on-foot zoom (`FootHeight` 1400). Zoom in with the wheel, or lower `FootHeight` on the Camera.
- **Not built yet:**
  - other players can't walk on your ship;
  - there's no knockback when the ship is hit;
  - if your ship is destroyed while you're aboard, you vanish with it and reappear standing where you were when it respawns.
