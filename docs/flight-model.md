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
| F | Leave the helm (walkable ships) | Same |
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
| 1 | Interceptor | Stealth_05 | 2800 | 60 | 0 | 40 | 3543 | 3937 | 1837 | 320 | 1800 | 3937 | 0.75 |
| 2 | Fighter | Fighter_01 | 4800 | 100 | 15 | 60 | 2887 | 2756 | 1575 | 250 | 1200 | 2887 | 0.6 |
| 3 | Striker | Stealth_03 | 4000 | 80 | 5 | 55 | 3806 | 3018 | 1181 | 200 | 800 | 1181 | 0.45 |
| 4 | **Heavy Fighter** (start ship) | Fighter_Heavy_02 | 9000 | 180 | 45 | 90 | 2362 | 1969 | 1312 | 120 | 400 | 2493 | 0.55 |
| 5 | Bomber | Bomber_01 | 18000 | 260 | 60 | 160 | 1969 | 1102 | 840 | 110 | 280 | 1312 | 0.5 |
| 6 | Prospector | Bomber_04 | 16000 | 220 | 80 | 60 | 1837 | 1102 | 1181 | 140 | 450 | 2362 | 0.4 |

These are **real-scale** numbers (see [plan-walkable-ships.md](plan-walkable-ships.md#world-scale-phase-1)). Every distance and speed is 2.62× what it was before the rescale, and they play identically, which was measured with `Tools/tests/flight_metrics.cs`. Since then, **all six are walkable 2× ships** (see [walking.md](walking.md)). Their masses went up ×4 for the size; speeds stayed the same in units, so they feel slower relative to their length. The Heavy Fighter was also re-tuned to turn slower.

How they're meant to feel:
- **Interceptor:** twitchy, grips hard, fragile.
- **Fighter:** the all-rounder baseline.
- **Striker:** fastest top speed but low grip, so it drifts constantly.
- **Heavy Fighter:** armored brawler that's slow to rotate.
- **Bomber:** heavy and sluggish, so you plan turns ahead, with a big shield.
- **Prospector:** the future mining ship (the model with the claws), with strong side thrusters for lining up on rocks.

Number keys only swap ships in the **flight sandbox** mode (set on the Game Manager). In the default walkable mode you spawn on foot in your Heavy Fighter; see [walking.md](walking.md).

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
