# SpaceBox docs

SpaceBox is a 2.5D top-down spaceship game for s&box. The long-term plan is mining, combat and incremental progression, with multiplayer. So far, it's a ship controller that's fun to fly.

| Doc | What's in it |
|---|---|
| [flight-model.md](flight-model.md) | Controls, flight modes, flight assist, the physics behind them, and the six ship types with their stats |
| [weapons.md](weapons.md) | Weapons, default loadouts, NPC fire (only when engaged), damage, death and respawn, and how it's built |
| [architecture.md](architecture.md) | The code: `Ship`, pilots (player and AI), camera, HUD, multiplayer prep, how to add a new ship type |
| [scene-and-content.md](scene-and-content.md) | What's in `space.scene`, the background layers, the AI test ships, and how art gets from the Synty pack into the game |
| [walking.md](walking.md) | Walking inside ships: on-foot controls, the helm, cruise control, how it works, and how to make a ship walkable |
| [plan-walkable-ships.md](plan-walkable-ships.md) | The walkable-ships plan: real world scale, size classes, phases and status |
| [meta-game.md](meta-game.md) | **The game loop as built:** inventory, spacewalks and mining, building and crafting, ship slots and fuel, death, trading, and their tests |
| [plan-meta-game.md](plan-meta-game.md) | The meta-game plan and decisions |
| [plan-npc-life-boarding.md](plan-npc-life-boarding.md) | NPC jobs, on-foot guns and boarding: decisions and milestones M1–M7 (done) |
| [plan-multiplayer.md](plan-multiplayer.md) | Multiplayer: the s&box ownership model, why not client prediction, and the phased plan (ship ownership first) |
| [workflow.md](workflow.md) | Working with the s&box editor through `sbox-cli`, the art import script, git setup, known issues |

## Status (2026-12-03)

**Done**
- **Flight:** Strafe mode (aim at the mouse) and Drive mode (steer with A/D), flight assist, boost; a top-down camera that never rotates.
- **Six walkable ships** at 2× real size with grey-box interiors. You start in the **Fighter**; the others aren't obtainable yet.
- **On foot:** walk inside your ship, take the helm (E) and leave it (F); cruise control stops an unflown ship.
- **Weapons:** pulse lasers, gatling cannons, homing heavy missiles and the mining laser, as craftable modules you fit into your ship's slots. Gatlings and missiles use ammo.
- **NPCs:** have jobs and don't shoot you unless you're Wanted: police circle the trade station, explorers roam the sector, miners mine asteroids into their cargo holds, and an `NpcSpawner` keeps the counts and replaces losses. A destroyed miner (or you) loses 40% of its cargo; the rest floats out. With a crafted pistol or rifle you can **board a mining miner**, fight its captain and loot its hold ([boarding](meta-game.md#boarding)). Attacking NPCs near the station (or police anywhere) makes you **Wanted** for 3 minutes: police chase and shoot you, and shot miners flee ([Wanted](meta-game.md#wanted-and-police)). The plan is done: every test script in `Tools/tests/` passes ([plan](plan-npc-life-boarding.md)), and balance values are tuned in play ([balance knobs](meta-game.md#balance-knobs)).
- **Meta game:** stranded start with no fuel, spacewalks with a tether, hand and ship mining, build mode with a Smeltery and Crafting Station, inventory and hotbar, death with 60% of your cargo scattered, and a trade station with a trader and credits. See [meta-game.md](meta-game.md).
- **World:** real scale (matching the s&box citizen), mineable asteroids with a starter cluster, nebula, stars, dust and set dressing.

**Not done yet**
- Buying ships, ship insurance, ship cargo storage, more module types (shields, thrusters, cargo bays).
- Multiplayer authority for inventory, asteroids and pickups. Joining works and NPCs spawn once ([two-player test](architecture.md#two-player-test-2026-12-04)); gameplay from a client (including boarding and Wanted) is untested.
- NPC A-life (mine → sell → repeat), pirates, paying off Wanted, boarding police and explorers, hijacking, player ship cargo holds.
- Interior art (roof slice, modular kit), item icons, real effects and sound.
- Hull re-tune for some generated interiors (e.g. the Striker).
