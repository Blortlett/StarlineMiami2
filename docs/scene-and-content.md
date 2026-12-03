# Scene and content

## `scenes/space.scene` (the startup scene)

| Object | Components | Notes |
|---|---|---|
| Sun | DirectionalLight | Angled from above for shading; a dark blue ambient sky colour |
| Camera | CameraComponent, ShipCamera, Bloom | FOV 40, ZFar ~118000 (far enough for the backdrop); on-foot mode added (see [walking.md](walking.md)) |
| HUD | ScreenPanel, FlightHud | |
| Game Manager | SpaceGameManager, NpcSpawner | Spawns `prefabs/player.prefab`. `Mode`: **WalkableShip** (default: on foot in your home ship) or **FlightSandbox** (always flying, 1–6 swap ships). The spawner keeps 2 Police (`prefabs/npcs/police.prefab`, on the station's patrol ring), 2 Explorers (`prefabs/npcs/explorer.prefab`) and 3 Miners (`prefabs/npcs/miner.prefab`), both from the sector rim, alive, refilling losses after 30 s |
| Asteroid Field | AsteroidField | 90 solid rocks on the flight plane plus 260 decorative ones below; seed 1337, radius ~31500, keeps ~3150 units clear around the spawn point, apart from the starter cluster: `StarterCount` 4 rocks in random slices of `StarterSegments` 8, with two neighbouring slices always empty so the ship can't be boxed in |
| Trade Station | (prefab `prefabs/stations/trade_station.prefab`) | At 34000, 6000. Station_01 at 1.5× real size (~33,300 across) with four fly-in ship docks; hull collider built from pieces with gaps at the dock mouths. Carries a `PoliceStation` marker (`PatrolRadius` 20000, `PoliceRange` 26000). Layout: [The trade station](meta-game.md#the-trade-station) |
| Backdrop (Nebula) | ModelRenderer, Backdrop | Dev plane scaled ×1312 at z −52500 with `nebula_01.vmat`, dimmed by its tint |
| Stars | Starfield | 700 points, z −36700 to −6560, size 21–58 |
| Space Dust | Starfield | 300 faint points, z −4000 to −1400 (below the station's interior floor at −400), size 10–24 |
| Set Dressing | (49 model children) | Capital ships, stations and wreckage under the plane |

The player's ship and character aren't in the scene: they're spawned at runtime from the player prefab. NPC ships aren't either: the `NpcSpawner` spawns them.

### NPC prefabs (`prefabs/npcs/`)

| Prefab | Based on | Adds |
|---|---|---|
| `police.prefab` | Heavy Fighter (a copy, so later Heavy Fighter edits don't flow through) | Blue tint and engine glow, 2× Pulse Laser in fire group 1, secondaries empty, `AIPilot`, `PatrolJob`, infinite fuel |
| `explorer.prefab` | Interceptor (a copy) | No weapons, `AIPilot`, `ExploreJob`, infinite fuel |
| `miner.prefab` | Prospector (a copy) | Mining Laser in fire group 1, secondary empty, `ShipCargo` (24 slots), `AIPilot`, `MineJob`, infinite fuel |

## Background layers, from far to near

The camera only ever looks down, so "background" means "below the flight plane". Things lower down move across the screen more slowly, which is where the sense of depth comes from.

1. **Nebula backdrop, z −52500:** the pack's skybox "Down" images (four variants, `nebula_01`–`04`) on a huge plane. `Backdrop` keeps it centred under the camera, letting it fall behind by 3% of the distance flown (`Parallax` 0.97) and by at most 15750 units (`MaxSlide`), so you never see its edge.
2. **Stars, z −36700 to −6560:** `Starfield` places a fixed set of glowing points at random depths. Any point that leaves the view wraps to the other side, so the field is endless without spawning anything new. How far each point can stray before wrapping scales with its distance from the camera.
3. **Capital ships and stations, z −42000 to −15700:** Colossal, Station_01 and Station_03, Massive Transport, Galactic Carrier. Tinted darker the deeper they are, to suggest distance.
4. **Cruisers, z about −7900:** four parked cruisers.
5. **Wreckage, z −4200 to −920:** 40 tumbled debris pieces scattered 3900–28900 units from the origin.
6. **Space dust, z −2360 to −315:** the closest layer, so it moves fastest and gives the strongest sense of speed.
7. **Flight plane, z 0:** ships and solid asteroids. Asteroids have sphere colliders and heavy rigidbodies, so you bounce off them and they barely move.

Everything except the Set Dressing objects is generated at runtime and never saved into the scene. To change those layers, tune their components. To rearrange Set Dressing, move its objects in the editor.

## Art pipeline

**Source:** the Synty *POLYGON Sci-Fi Space* pack, at `C:\Users\John\Documents\GameDev\space` (outside the repo).

- Every ship, prop and asteroid uses one shared texture atlas, `PolygonSciFiSpace_Texture_01_A`, plus an emissive map for the cockpit glow.
- Planets use their own planet textures, so they would look wrong with the atlas. They haven't been imported.
- The pack's low-poly characters aren't used. People will be the default s&box citizen.

**`Tools/import_art.py`** copies what we use into `Assets/` and writes the s&box wrapper files:

| Output | What |
|---|---|
| `models/ships/*.vmdl`, `models/asteroids/*.vmdl`, `models/props/*.vmdl` | One per FBX. All use the atlas material. Scaled 0.3937 (FBX centimetres → s&box inches = real size, matching the citizen) × the model's **class scale** (`CLASS_SCALE`; all six player ships are 2×, NPC fighters 1×) |
| `materials/scifi_space/polygon_scifi_space.vmat` | Atlas material with the emissive glow |
| `materials/scifi_space/star.vmat` | Plain white glowing material; `ModelRenderer.Tint` sets the colour and brightness |
| `materials/scifi_space/nebula_0N.vmat` | Glowing nebula backdrop materials |
| `models/fx/sm_misslebody.vmdl` | Missile body (from `FBX/FX_Meshes`) |

Hand-written, not generated by the script:
- `shaders/glow_unlit.shader` and `materials/scifi_space/glow.vmat`: an unlit material that outputs exactly `ModelRenderer.Tint`, used for weapon effects.

Facts confirmed in the engine:
- These FBXs import **nose-forward (+X)**, so no rotation is needed.
- Model sizes after import (real scale) include: fighters about 430–520 units long, the 2× Heavy Fighter about 1050, Cruiser_01 about 2050, Colossal about 24100.
- The world moved to real scale on 2026-12-03 (everything ×2.62); see [plan-walkable-ships.md](plan-walkable-ships.md#world-scale-phase-1).
- Synty's FBX files point to textures in an old Dropbox folder, which causes "could not be made content-relative" errors in the log. They're harmless, because our material replaces those textures.

**The script never touches prefabs or scenes.** The editor owns those, and ship stats live in the prefabs. To add art: add the FBX name to a list in the script, run it, then place or use the model in the editor.

```powershell
python Tools/import_art.py
```

## Prefabs

| Prefab | Contents |
|---|---|
| `prefabs/player.prefab` | `PlayerPilot` with the six ship prefabs in number-key order; `StartingShip` = 4 (the Heavy Fighter, your walkable home ship) |
| `prefabs/ships/*.prefab` | Root: `Rigidbody` (Z/pitch/roll locked, mass per ship), `BoxCollider` (fitted to the model at runtime), `Ship` (stats). Child `Visual`: `ModelRenderer`. Children `Hardpoint N (...)`: one weapon each (see [weapons.md](weapons.md#default-loadouts)) |
| `prefabs/ships/*.prefab` (all six) | Each also has an `Interior` child: `ShipInterior`, wall and floor `InteriorBox`es, the `Helm`, a stand point and a spawn point (see [walking.md](walking.md)) |

## Tool scripts (`Tools/`)

| Script | What it does | Run with |
|---|---|---|
| `import_art.py` | Copies FBX/PNG from the art pack and writes `.vmdl`/`.vmat` at real scale × class scale. Never touches prefabs or scenes | Plain Python |
| `mount_loadouts.py` | Rewrites each ship prefab's `Hardpoint` children (weapons) | Editor open |
| `greybox_interiors.py [ships]` | Builds every player ship's grey-box `Interior` (Heavy Fighter from a preset, the rest generated from the hull) and sets masses | Editor open |
| `hull_profile.py <model> [scale]` | Prints a hull's walkable body profile (used by the generator) | Plain Python |
| `interior_overlay.py` | Draws every hull with its interior overlaid → `docs/images/interiors.png` | Plain Python |
| `rescale_world.py <factor>` | Multiplies distances and speeds in the ship prefabs and the open scene (used once for the move to real scale) | Editor open, not playing |
| `tests/flight_metrics.cs` | Flies every ship with scripted inputs and reports scale-free feel numbers | `run_csharp`, play mode, FlightSandbox |
| `tests/walkable_ship.cs` | Walls, drift, asteroid ram, helm round trip and cruise control on the current home ship | `run_csharp`, play mode, WalkableShip |
| `tests/all_ships_walkable.cs` | Swaps through all six ships: spawn and stand points clear, walls hold (still and spinning at speed), helm round trip, swap while flying | `run_csharp`, play mode, WalkableShip |
