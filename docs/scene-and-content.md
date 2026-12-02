# Scene and content

## `scenes/space.scene` (the startup scene)

| Object | Components | Notes |
|---|---|---|
| Sun | DirectionalLight | Angled from above for shading; a dark blue ambient sky colour |
| Camera | CameraComponent, ShipCamera, Bloom | FOV 40, ZFar 45000 (far enough for the backdrop) |
| HUD | ScreenPanel, FlightHud | |
| Game Manager | SpaceGameManager | Spawns `prefabs/player.prefab` |
| Asteroid Field | AsteroidField | 90 solid rocks on the flight plane plus 260 decorative ones below; seed 1337, radius 12000, keeps 1200 units clear around the spawn point |
| Wingman (AI Orbit) | Ship, AIPilot | Fighter_04 model, circles the player |
| Hunter (AI Chase) | Ship, AIPilot | Fighter_Heavy_04 model, tails the player |
| Drifter (AI Wander) | Ship, AIPilot | Fighter_02 model, cruises around |
| Backdrop (Nebula) | ModelRenderer, Backdrop | Dev plane scaled ×500 at z −20000 with `nebula_01.vmat`, dimmed by its tint |
| Stars | Starfield | 700 points, z −14000 to −2500, size 8–22 |
| Space Dust | Starfield | 300 faint points, z −900 to −120, size 4–9 |
| Set Dressing | (49 model children) | Capital ships, stations and wreckage under the plane |

The player ship isn't in the scene: it's spawned at runtime from the player prefab.

## Background layers, from far to near

The camera only ever looks down, so "background" means "below the flight plane". Things lower down move across the screen more slowly, which is where the sense of depth comes from.

1. **Nebula backdrop, z −20000:** the pack's skybox "Down" images (four variants, `nebula_01`–`04`) on a huge plane. `Backdrop` keeps it centred under the camera, letting it fall behind by 3% of the distance flown (`Parallax` 0.97) and by at most 6000 units (`MaxSlide`), so you never see its edge.
2. **Stars, z −14000 to −2500:** `Starfield` places a fixed set of glowing points at random depths. Any point that leaves the view wraps to the other side, so the field is endless without spawning anything new. How far each point can stray before wrapping scales with its distance from the camera.
3. **Capital ships and stations, z −16000 to −6000:** Colossal, Station_01 and Station_03, Massive Transport, Galactic Carrier. Tinted darker the deeper they are, to suggest distance.
4. **Cruisers, z about −3000:** four parked cruisers.
5. **Wreckage, z −1600 to −350:** 40 tumbled debris pieces scattered 1500–11000 units from the origin.
6. **Space dust, z −900 to −120:** the closest layer, so it moves fastest and gives the strongest sense of speed.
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
| `models/ships/*.vmdl`, `models/asteroids/*.vmdl`, `models/props/*.vmdl` | One per FBX. All use the atlas material and are scaled ×0.15 (the FBX is in centimetres, so a 13 m fighter becomes about 195 units) |
| `materials/scifi_space/polygon_scifi_space.vmat` | Atlas material with the emissive glow |
| `materials/scifi_space/star.vmat` | Plain white glowing material; `ModelRenderer.Tint` sets the colour and brightness |
| `materials/scifi_space/nebula_0N.vmat` | Glowing nebula backdrop materials |

Facts confirmed in the engine:
- These FBXs import **nose-forward (+X)**, so no rotation is needed.
- Model sizes after import include: fighters about 165–200 units long, Cruiser_01 about 780, Colossal about 9200.
- Synty's FBX files point to textures in an old Dropbox folder, which causes "could not be made content-relative" errors in the log. They're harmless, because our material replaces those textures.

**The script never touches prefabs or scenes.** The editor owns those, and ship stats live in the prefabs. To add art: add the FBX name to a list in the script, run it, then place or use the model in the editor.

```powershell
python Tools/import_art.py
```

## Prefabs

| Prefab | Contents |
|---|---|
| `prefabs/player.prefab` | `PlayerPilot` with the six ship prefabs in number-key order; `StartingShip` = 2 (Fighter) |
| `prefabs/ships/*.prefab` | Root: `Rigidbody` (Z/pitch/roll locked, mass per ship), `BoxCollider` (fitted to the model at runtime), `Ship` (stats). Child `Visual`: `ModelRenderer` |
