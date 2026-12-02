# SpaceBox docs

SpaceBox is a 2.5D top-down spaceship game for s&box. The long-term plan is mining, combat and incremental progression, with multiplayer. So far, it's a ship controller that's fun to fly.

| Doc | What's in it |
|---|---|
| [flight-model.md](flight-model.md) | Controls, flight modes, flight assist, the physics behind them, and the six ship types with their stats |
| [weapons.md](weapons.md) | Weapons, default loadouts, NPC "half aggro" fire, damage, death and respawn, and how it's built |
| [architecture.md](architecture.md) | The code: `Ship`, pilots (player and AI), camera, HUD, multiplayer prep, how to add a new ship type |
| [scene-and-content.md](scene-and-content.md) | What's in `space.scene`, the background layers, the AI test ships, and how art gets from the Synty pack into the game |
| [walking.md](walking.md) | Walking inside ships: on-foot controls, the helm, cruise control, how it works, and how to make a ship walkable |
| [plan-walkable-ships.md](plan-walkable-ships.md) | The walkable-ships plan: real world scale, size classes, phases and status |
| [plan-meta-game.md](plan-meta-game.md) | **Draft:** the meta game — inventory, spacewalks and mining, building and crafting, ship equipment and fuel, death, trade station |
| [workflow.md](workflow.md) | Working with the s&box editor through `sbox-cli`, the art import script, git setup, known issues |

## Status (2026-12-03)

**Done**
- Ship controller with Strafe mode (aim at the mouse) and Drive mode (steer with A/D), plus a flight-assist toggle.
- Six playable ships with different stats; the 1–6 keys swap them mid-flight (speed and heading carry over). In walkable mode you're carried into the new ship.
- Top-down camera that never rotates and leans toward the mouse, with scroll zoom.
- AI pilots with Orbit, Chase and Wander behaviours. They keep clear of other ships and give the player extra room.
- Background: nebula backdrop, starfield, space dust, capital ships and wreckage below the flight plane, and asteroids you can bump into.
- HUD with ship name, shield/hull/armor, speed, current mode and key hints.
- **Weapons:** pulse lasers, gatling cannons and homing heavy missiles on two fire groups (left and right click), with a default loadout per ship.
- **NPCs:** in "half aggro" mode they fire short, wobbly bursts at you with reduced damage.
- **Damage:** shields, then armor, then hull. At zero hull the ship explodes and respawns after 4 s.
- **Real world scale** (matching the s&box citizen), with each ship class at its own size. Flight feel was measured to be unchanged.
- **Walkable ships:** all six player ships are 2× and walkable (grey-box interiors, five generated from their hull meshes). You spawn on foot in the Heavy Fighter, walk to the helm (E) to fly, and leave it (F). With nobody flying, cruise control stops the ship.

**Not done yet**
- Interior art: the roof slice and the modular-kit interior (the grey-box is a placeholder).
- Player-equippable weapons (loadouts are fixed per ship for now).
- Ammo, heat or energy limits.
- Real particle effects and sound (thrusters, trails, impacts; weapon visuals are placeholder glows).
- Mining, resources and the incremental meta game.
- Multiplayer has not been tested (see [architecture.md](architecture.md#networking)).
