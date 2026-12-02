# Flight model

All ships fly on the horizontal plane (z = 0). The physics body can only move in X/Y and rotate around Z (yaw); its Z position, pitch and roll are locked. The ship model leans into turns visually, but that never affects the physics.

## Controls

| Key | Strafe mode (default) | Drive mode |
|---|---|---|
| Mouse | Ship turns to face the cursor | (not used) |
| W / S | Thrust forward / reverse (brakes first) | Same |
| A / D | Strafe left / right | Turn left / right |
| Q / E | Strafe left / right | Strafe left / right |
| Shift | Afterburner (while thrusting forward) | Same |
| C | Switch to Drive | Switch to Strafe |
| Space | Toggle flight assist | Same |
| 1–6 | Swap ship | Same |
| Left / right click | Fire group 1 / 2 (see [weapons.md](weapons.md)) | Same |
| Mouse wheel | Zoom | Same |

The bindings are input actions in `ProjectSettings/Input.config` (`FlightMode`, `FlightAssist`, `StrafeLeft`, `StrafeRight`, `Boost`), so players can rebind them. The editor only reads that file at startup. If a new action isn't loaded yet, `PlayerPilot` falls back to the raw key so the controls still work.

## Flight assist

Flight assist is **on** by default.

| | Assist ON | Assist OFF |
|---|---|---|
| Sideways drift | Cancelled at `AssistGrip` units/s². Part of the cancelled speed (`AssistRedirect`) is added to forward speed, so turns carve like a drifty car instead of scrubbing speed | Kept: full Newtonian sliding |
| Backwards drift | Cancelled unless you're holding S | Kept |
| Forward momentum | Never touched, so you coast | Kept |
| Rotation, Strafe mode | The ship turns to the mouse and stops itself on target | Same (the ship always controls its own rotation when aiming) |
| Rotation, Drive mode | A/D set a turn *rate*; let go and the ship stops turning | A/D apply turn *acceleration*; you have to counter-steer to stop spinning |

Some things apply whether assist is on or off:
- **Soft speed cap:** going faster than `MaxSpeed` (for example after a collision or when the boost ends) bleeds off at `OverspeedDeceleration`, so speed can't keep stacking forever.
- **Drag:** a tiny amount of space friction (`Drag`, 0.05/s).

## How a physics tick works

The logic is in `Ship.ApplyThrust` and `Ship.ApplyRotation`. Each fixed update:

1. The pilot provides a `ShipInput`: throttle, strafe, turn, aim point and boost.
2. The ship's velocity is split into a forward part (`vF`) and a sideways part (`vR`), relative to the nose.
3. Thrust is added to each part, but only while that part is below its limit (`MaxSpeed` × boost, `MaxReverseSpeed`, `MaxStrafeSpeed`). Braking uses the stronger of reverse thrust and 75% of forward thrust, so stopping feels responsive.
4. Flight assist (if on) pulls `vR`, and any backwards `vF`, toward zero, and redirects part of that into forward speed.
5. The soft cap and drag are applied, and the result is written to `Rigidbody.Velocity`.
6. Rotation:
   - **Strafe mode:** turns toward the mouse along a time-optimal curve: the fastest turn rate it can still brake from in time, softened near the target so it doesn't jitter.
   - **Drive mode:** works as described in the flight assist table above.

   Each tick starts from the physics body's actual spin rate, so a collision that spins the ship is respected.

Changes are made to velocity directly rather than by applying forces, so how a ship handles depends only on its stats. Mass only matters in collisions.

## Ship types

The stats live on each ship prefab's `Ship` component (`Assets/prefabs/ships/*.prefab`); tune them in the editor inspector. Units: speed in units/s (1 unit = 1 inch), acceleration in units/s², turning in deg/s and deg/s².

| Key | Ship | Model | Mass | Hull | Armor | Shield | Max speed | Accel | Max strafe | Turn rate | Turn accel | Assist grip | Redirect |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | Interceptor | Stealth_05 | 700 | 60 | 0 | 40 | 1350 | 1500 | 700 | 320 | 1800 | 1500 | 0.75 |
| 2 | **Fighter** (start) | Fighter_01 | 1200 | 100 | 15 | 60 | 1100 | 1050 | 600 | 250 | 1200 | 1100 | 0.6 |
| 3 | Striker | Stealth_03 | 1000 | 80 | 5 | 55 | 1450 | 1150 | 450 | 200 | 800 | 450 | 0.45 |
| 4 | Heavy Fighter | Fighter_Heavy_02 | 2200 | 180 | 45 | 90 | 900 | 750 | 500 | 180 | 700 | 950 | 0.55 |
| 5 | Bomber | Bomber_01 | 4500 | 260 | 60 | 160 | 750 | 420 | 320 | 110 | 280 | 500 | 0.5 |
| 6 | Prospector | Bomber_04 | 4000 | 220 | 80 | 60 | 700 | 420 | 450 | 140 | 450 | 900 | 0.4 |

How they're meant to feel:
- **Interceptor:** twitchy, grips hard, fragile.
- **Fighter:** the all-rounder baseline.
- **Striker:** fastest top speed but low grip, so it drifts constantly.
- **Heavy Fighter:** armored brawler that's slow to rotate.
- **Bomber:** heavy and sluggish, so you plan turns ahead, with a big shield.
- **Prospector:** the future mining ship (the model with the claws), with strong side thrusters for lining up on rocks.

Every ship also has `ReverseAcceleration`, `MaxReverseSpeed`, `StrafeAcceleration`, `BoostSpeedMultiplier` / `BoostAccelerationMultiplier`, `ShieldRegen` / `ShieldRegenDelay`, and Feel settings: `BankPerTurnRate`, `BankPerStrafe`, `MaxBank`, `EngineColor`.

### Tuning tips
- **More drift:** lower `AssistGrip`.
- **Carve through corners without losing speed:** raise `AssistRedirect` toward 1.
- **Heavier feel:** lower `TurnAcceleration`, not `MaxTurnRate`.
- **Snappier stops:** raise `ReverseAcceleration`.

## Durability

Damage goes through `Ship.TakeDamage`:
1. The shield absorbs damage first.
2. The rest reaches the hull, reduced by armor: `damage × 100 / (100 + Armor)`.
3. The shield regenerates at `ShieldRegen` per second, starting `ShieldRegenDelay` seconds after the last hit.

At 0 hull the ship explodes and respawns. See [weapons.md](weapons.md#damage-death-and-respawn).
