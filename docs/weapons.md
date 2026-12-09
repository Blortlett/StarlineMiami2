# Weapons and combat

## Firing

| Input | Fires |
|---|---|
| Left mouse | Fire group 1 (`FireGroup.Primary`) |
| Right mouse | Fire group 2 (`FireGroup.Secondary`) |

Guns are fixed to the nose but can **swivel** up to `GimbalAngle` toward the mouse. Paired guns converge on the cursor, and the ship still has to point roughly where you're shooting. Bolts inherit the ship's velocity, so shots fired mid-drift carry that drift.

## Weapon types

Distances and speeds are real-scale units (1 unit = 1 inch).

All three are in `Code/Weapons/`. Their defaults are set in each class's constructor and can be overridden per hardpoint in the inspector.

| Weapon | Class | Fire interval | Damage | Speed | Range | Spread | Notes |
|---|---|---|---|---|---|---|---|
| Pulse Laser | `PulseLaser` | 0.2 s | 7 | 13125 | 8400 | 0.4° | Cyan bolt with a small light. Accurate all-rounder |
| Gatling Cannon | `GatlingCannon` | 0.22 s → 0.07 s | 2.5 | 11025 | 6825 | 2.2° | Spins up over 0.6 s; orange tracers; swivels 8° |
| Heavy Missile | `HeavyMissileLauncher` | 1.8 s reload | 55 splash | 1310 → 6825 | 4 s fuel | – | Homing; turns 150°/s; blast radius 680 |

**Heavy missile behaviour:**
- **Targeting:** locks onto the ship nearest the cursor, within `LockRadius` (2360). The HUD shows "LOCK <name>" under the missile row.
- **No lock:** it flies to the point you aimed at, then carries on straight.
- **Detonation:** on contact, on a proximity fuse near its target, or when its fuel runs out.
- **Splash damage:** full damage within half the radius, falling to 30% at the edge. It can hit you too, and it shoves asteroids.

## Default loadouts

Each ship has at most two weapon *types*. Lasers and gatlings can be paired within one group; paired guns alternate shots.

| Key | Ship | Left click | Right click |
|---|---|---|---|
| 1 | Interceptor | 2× Pulse Laser | Heavy Missile |
| 2 | Fighter | 2× Pulse Laser | Gatling Cannon |
| 3 | Striker | 2× Gatling Cannon | Heavy Missile |
| 4 | Heavy Fighter | 2× Pulse Laser | 2× Gatling Cannon |
| 5 | Bomber | Pulse Laser | Heavy Missile |
| 6 | Prospector | Pulse Laser | Gatling Cannon |
| – | Police (NPC Heavy Fighter, blue) | 2× Pulse Laser (fired only at Wanted players) | – |
| – | Explorer (NPC Interceptor) | – | – |

Loadouts live on the prefabs, as child objects named `Hardpoint N (...)` placed at each muzzle. To change one:
- **In the editor:** add, remove or move hardpoints and their weapon components.
- **Or by script:** edit `LOADOUTS` in `Tools/mount_loadouts.py` and run it with the editor open. It rewrites only the `Hardpoint` children through the editor, so anything else you've changed on the prefab is kept.

```powershell
python Tools/mount_loadouts.py
```

## NPC fire

NPCs never shoot on their own. `AIPilot` only fires while it has been told to **`Engage(target)`**, and only **police** are ever told to: while you're **Wanted** and inside police range they chase your ship and shoot it ([Wanted](meta-game.md#wanted-and-police)). This replaces the old "half aggro" `Shoot`. Miners and explorers are unarmed (a miner's beam only mines).

While engaged, `AIPilot` (Combat group) fires **only fire group 1**, in short bursts, and only when the target is within `FireRange` (6825) and within `FireCone` (18°) of its nose. Police are Heavy Fighters with 2× Pulse Laser, so in pursuit that's roughly 28 damage a second during a burst, about a third of the time, before shields and armor (tuned in M6, balance pass in M7):

| Setting | Default | Effect |
|---|---|---|
| `BurstLength` | 0.5–1.2 s | How long each burst lasts |
| `BurstPause` | 1.5–3.5 s | Rest between bursts |
| `AimError` | 300 | Its aim point wobbles around the target by this much, so some shots miss |
| `EngageDamageScale` | 0.4 | Multiplies its damage: a laser hit does 2.8 instead of 7 |

Within `FireRange` of the ship it's engaging, a chasing pilot makes a **gun run**: nose on the target, holding about `ChaseDistance` (2,625) off. Against a parked Fighter, two police took its shield (60) in about 15 s in testing. While chasing, a police pilot ignores the extra personal space it normally keeps around player ships (`PlayerSpaceScale`) for the ship it's engaging, or it could never get inside gun range.

NPC weapons need no ammo.

## Hand weapons (on foot)

Guns you carry, used on foot inside ships and on spacewalks. They're **items** (`ItemKind.HandWeapon`), so a new gun is just a new `.item` asset; the stats live in its **Hand Weapon** group.

| Item | Damage | Fire interval | Mode | Range | Spread (either side) | Recipe (Crafting Station) |
|---|---|---|---|---|---|---|
| Pistol | 15 | 0.35 s | Semi-auto (one shot per click) | 900 | 1.5° | 8 Metal |
| Rifle | 10 | 0.1 s | Automatic (hold) | 1,300 | 3° | 20 Metal |
| Small Rounds (ammo, stack 100) | – | – | One per shot | – | – | 2 Metal → 30 |
| Shotgun | 9 × 6 pellets | 0.8 s | Semi-auto, 5-shell tube | 650 | 8° | 14 Metal |
| Shotgun Shells (ammo, stack 50) | – | – | Loaded one at a time | – | – | 2 Metal → 12 |

- **Using one:** put the gun in a hotbar slot, select it (1–6) and left click. The hotbar shows the rounds left on the held gun's slot (red at 0). With no rounds it clicks empty (a small shake and a "*click*" toast).
- **Melee (Baseball Bat):** `ItemKind.MeleeWeapon`. Left click swings (once per click, `FireInterval` 0.75 s apart) using the citizen's **Swing** hold type, whose attack animation plays on the upper body only, so you keep walking. The hit lands `HitDelay` (0.2 s) after the click, when the animation connects: everyone within `Range` (60) past their body and inside `SwingArc` (100°) in front of you takes `Damage` (25). Inside, a wall between protects them; on a spacewalk anything a trace hits does. Code: `Melee.Swing`, started from `CharacterBase.FireHandWeapon`. Model: the cloud package `klian.weaponmodels` (`weaponmodels/baseball_bat/mod_baseball_bat.vmdl`, held at angles 33.5,0,0). Sounds: `bat_swing.sound` on every swing (Volume 2.5, the whooshes are quiet), `bat_hit.sound` once when a swing connects. Recipe: 4 Metal. Only one swing animation exists, so there's no combo.
- **Magazine guns (Shotgun):** `MagazineSize` > 0 means the gun holds rounds of its own. **R** (or pulling the trigger while it's empty) loads shells from the bag one at a time, `ReloadTime` (0.5 s) each, until it's full or you run out; firing a loaded shell stops the reload. The hotbar shows `loaded/in bag` (with `R` while loading). Loaded shells are tracked per character per gun type, not per gun item. Guns with `MagazineSize` 0 (Pistol, Rifle) still fire straight from the bag.
- **Pellets:** each of a gun's `Pellets` is its own hitscan shot with its own spread and the full `Damage`, so a point-blank blast lands most of them.
- **The shot** (`HandWeapon.Fire`, called from `CharacterBase.FireHandWeapon(aim)`, which handles the rate and ammo):
  - hitscan toward the aim point with random spread, out to the gun's range, flattened to the play plane;
  - **inside a ship**: worked out in ship-local 2D. Interior walls aren't colliders ([why](walking.md#why-walls-are-local-space-maths-not-physics)), so `ShipInterior.ClipSegment` stops the shot at the first wall rectangle; then the nearest character aboard the same ship in the line is hit;
  - **outside** (spacewalk): a `Scene.Trace`, so asteroids and hulls block the shot; then the nearest spacewalker in the line is hit;
  - a short tracer (`Effects.Tracer`; parented to the ship inside, so it rides along) and a small flash where it lands.
- **Bolts hit characters only.** Hand weapons never damage ships or asteroids.
- **Who can be hurt where** (`CharacterBase.CanBeDamaged`): on a spacewalk, anything hurts you (ship weapons too). Inside a ship, only a hand weapon fired by a character aboard **that same ship** (the attacker passed to `ApplyDamage` is the shooter). Ship weapons still can't reach anyone inside.
- **NPC characters** (`NpcCharacter`, 60 health) carry a pistol and 12 rounds and drop both as pickups when killed: inside a ship they lie on the floor (parented to the ship) and you collect them by walking over them. In M4 they have no brain and just stand there; the boarding captain (M5) builds on them.
- **Multiplayer:** the shooter works out hits and damage, then a broadcast RPC (`CharacterBase.ShotEffects`) shows the recoil, tracer and impact on every machine. The damage itself goes to the host (`CharacterBase.ApplyDamage` is `[Rpc.Host]`), which checks it against the gun's damage, fire rate and range (`DamageCheck`).

### Weapon tiers

Each gun comes in three tiers. All three share one model; the tier is a material swap on the held model (`HeldMaterial` on the `.item`), plus a `Tier` number (1–3) that's never shown to the player.

| Tier | Items | Look | Stats vs. tier 2 |
|---|---|---|---|
| 1 | Rusty Pistol / Rusty Rifle / Rusty Shotgun (`rusty_*.item`) | Rust brown, matte (`materials/weapons/weapon_rusty.vmat`) | Damage ×0.75, 20% slower fire, spread ×1.6, range ×0.85, smaller magazine (8 / 20 / 4), 30% slower reload, sells for 40% |
| 2 | Pistol / Rifle / Shotgun | Stock Synty atlas | – |
| 3 | Exotic Pistol / Exotic Rifle / Exotic Shotgun (`exotic_*.item`) | Polished gold, violet tracers (`weapon_exotic.vmat`) | Damage ×1.35, 15% faster fire, spread ×0.6, range ×1.2, bigger magazine (15 / 40 / 7), 20% faster reload, sells for 4× |

- The tier materials use recoloured copies of the atlas. `python Tools/make_weapon_tiers.py` rebuilds them (edit the `TIERS` gradients to change the look). Synty guns only sample their own swatches of the atlas, so recolouring the whole atlas recolours just the gun. A new tier is a new gradient plus a `.vmat` pointing at it.
- The tier items aren't in `Tools/setup_items.py`. Tune them in the editor like the tier 2 guns.
- **NPCs carry rusty guns:** every armed NPC that defaults to a pistol or rifle (gangs, alley gangs, police, the gang raid quest) gets the Rusty version, and drops it when killed. Ship captains are the exception: they keep the tier 2 Pistol.
- Exotic guns aren't handed out anywhere yet. Code can get any tier through `Items.RustyPistol` … `Items.ExoticShotgun`.

## Damage, death and respawn

- `Ship.ApplyDamage(amount, position)` is the entry point. It's an `[Rpc.Owner]` call, so any client can call it and the ship's owner applies it.
- The shield absorbs first, then armor reduces what reaches the hull (see [flight-model.md](flight-model.md#durability)). The local player's camera shakes a little on each hit.
- **At 0 hull:**
  - the ship explodes (broadcast to everyone);
  - it is hidden and stops colliding for `RespawnDelay` (4 s), while the HUD shows "SHIP DESTROYED – respawning in N";
  - it then comes back at full health at a random point 3940–9190 units from the origin.
- **Override points for subclasses:** `OnDestroyed()`, `Respawn()`, `GetRespawnPosition()`.

## How it's built

```
Weapon (abstract)                 FireGroup, FireInterval, Damage, GimbalAngle, stagger, Readiness
 ├─ ProjectileWeapon (abstract)   Speed, Range, Spread, Color, Brightness, Length/Width, LightRadius
 │   ├─ PulseLaser
 │   └─ GatlingCannon             + spin-up
 └─ HeavyMissileLauncher          + homing/blast settings, lock-on
Projectile (local-only component) straight flight, sweep-trace hits, impact flash
 └─ Missile                       steering, proximity fuse, splash explosion
Effects (static)                  CreateGlow / Impact / Explosion / Tracer / camera shake; FlashEffect, FadeEffect fade them
HandWeapon (static)               hand-weapon hitscan: ship-local wall clipping inside, scene trace outside
```

- **Firing:** `Ship.UpdateWeapons` passes the trigger state to each weapon every physics tick (owner only). `Ship.RefreshWeapons()` collects every `Weapon` under the ship and sets `PhaseOffset` so pairs alternate. Call it again if you add or remove weapons at runtime; that's the hook for player-equippable weapons later.
- **Networking:**
  - A weapon decides to fire on the owner's machine, then calls an `[Rpc.Broadcast]` so **every client spawns its own local copy** of the bolt or missile.
  - Only the shooter's copy (`Authoritative`) deals damage and pushes physics objects. The other copies are visual only.
  - Missiles send their lock target, so they home the same way everywhere.
  - None of this has been tested with real clients.
- **Hit detection:** each frame a bolt sweeps a sphere from its last position to its new one with `Scene.Trace`, ignoring the shooter's own hierarchy. Fast bolts can't pass through thin ships.
- **Visuals:** placeholders built from stretched spheres using `materials/scifi_space/glow.vmat`. Its custom unlit shader (`shaders/glow_unlit.shader`) outputs exactly the renderer's `Tint` × brightness, so colours stay true, and values above 1 feed the camera's bloom. The plan is to swap these for particles or the pack's FX meshes later.

### Why spawned FX use `GameObjectFlags.NoInterpolation`

Weapons fire inside the physics tick (`OnFixedUpdate`). s&box smooths any transform changed during a fixed update by blending it over the next frame. For a freshly spawned object, that blend starts from its default pose, which made bolts visibly swing into their heading as they appeared.

Bolts, flashes and missile parts move themselves every frame, so they set `NoInterpolation` and appear in their correct pose immediately. If projectile pooling is added later, re-used objects should also call `Transform.ClearInterpolation()` when they're re-armed.
