# Plan: sectors, jump drive and the pirate station

**Status:** approved 2026-12-05. Builds on the station streaming done in phases 0-2 (see [Station streaming](#done-station-streaming-phases-0-2)). Milestones 1-7 done; milestone 8 (later) is on hold.

## Goal

Turn the one-station world into a small solar system: four planets, each with its own patch of space (a **sector**), stations around two of them, and a pirate station around a third. Players fly between sectors with a **jump drive**: a real, straight-line flight at huge speed, not a teleport. Everything loads in around the players and unloads when nobody is near, on the host and on each client.

## Decisions

| Topic | Decision |
|---|---|
| Sectors | **4 planets**, one sector each. The star is only drawn on the system map: no sector, no 3D art |
| Order from the star | 1. **Cinder**: small lava planet, pirates, dense asteroids · 2. **Haven**: earth-like, trade station, **starter**, light asteroids · 3. **Ridgeway**: mars-like, copy of the trade station, light asteroids · 4. **Blight**: small toxic planet, pirates, dense asteroids, **the permanent pirate station** (names are placeholders) |
| Starter | All new players spawn at Haven's station |
| Planet art | The pack's 14 planet models (`SM_Env_Planet_01`-`14`); the look comes from material tints. Pick 4 from a rendered lineup |
| Pirate station | `SM_Ship_Station_04` at **2.2×** (~22,300 across). **Two bays** in opposite ring modules, open to space, **2 pads side by side** each (bay ~5,800 × 2,750). Rest of the interior: plain grey-box floor and outer walls, no rooms, no dressing |
| Pirate missions | Later: a pirate base spawns at either pirate planet. For now one permanent pirate station at Blight |
| Jump drive | Costs fuel, scaled by distance (a full 50-fuel tank: ~10 to a neighbour, ~35 across the system). Can jump from anywhere. Real straight-line flight at ~50,000 u/s, 5-20 s a trip |
| World layout | Sectors sit where the map says, ~250,000-1,000,000 units apart (float precision stays ~0.06 units). Each sector's sun light points from the star |
| Disconnect | The ship stays where it was (frozen). The character disappears; on reconnect you respawn aboard your ship, or at the starter station with no ship. Credits, inventory, quests and home ship are kept by Steam id until the server restarts |
| Parties | Not yet: quests are for the player who took them |
| Admin teleports | Numpad keys keep working, scoped to the starter station. **Numpad 1** goes to the pirate station's first bay |
| Persistence | In memory only; nothing survives a server restart |

## How it fits together

**World → Sector → Site → Section.**
- **System** (data): the sectors and where each sits on the map.
- **Sector** (data): position, planet backdrop, sun, asteroid density, NPC traffic, and its sites.
- **Site**: one station or field, built from a prefab.
- **Section**: a streamed piece of a site's visuals with baked walls (already built).

**Every machine builds a site itself.** Each machine builds the site from the same prefab (`SiteSpawn`), giving every object an id worked out from the site's own id. So the trader, houses and docks have the same ids everywhere. That is what quests (which refer to houses by id) and players and NPCs (whose parent is the station) need. Only the things that move or change (players, NPCs, ships, pickups) are network-spawned.

**Site objects must stay networkable (snapshot mode), not `NetworkMode.Never`.** The engine only parents a networked object to a networkable parent: with a `Never` station, a client puts every player and NPC at the scene root (34,000 units off), and `SetParent` on a proxy is reset by the network. A client joining mid-game receives the site in the host's snapshot and `SiteSpawn` adopts it (same root id) instead of building a duplicate. Only streamed section visuals and runtime meshes are `Never`. `NetParent` (synced parent id) re-attaches proxies whose parent is built late.

## Milestones

1. ✅ **Sites built at runtime, same ids everywhere.** The trade station stops being a prefab placed in `space.scene`. A site spawner builds it on every machine with ids worked out from a fixed site id, and the editor still previews it. Must still work in multiplayer (host plus a local client). Riskiest step, so first.
2. ✅ **Sector data and streaming.** System, sector and site data files. A sector streamer: the host loads a sector while a player is in it or heading there; clients load the one they're in and their jump destination. Today's world becomes Haven with no visible change. Mined asteroids are kept while a sector is unloaded.
3. ✅ **The four sectors.** Import the planets, pick four, add backdrops, sun direction and asteroid densities, put the second trade station at Ridgeway, re-dress the space around Haven's station, and give each sector its own NPC traffic.
4. ✅ **The pirate station grey-box** at Blight: two bays, a plain interior. Admin teleports scoped to the starter station; numpad 1 to the pirate station.
5. ✅ **Jump drive.** Pick a sector, spool up, turn to face it, lock rotation, collisions off, accelerate, cruise, slow down at the arrival point. Fuel cost; star and dust streaks. The host's speed check allows a jump it has been told about.
6. ✅ **System map UI.** The star, the planets and their stations, distance, time and fuel; a jump button.
7. ✅ **Disconnect and reconnect.** Ships owned by Steam id (connection ids change on every connect); ships stay where they are; respawn aboard on reconnect.
8. **Later.** Pirate-base missions spawning at either pirate planet, rooms and enemies inside, parties.

### How milestone 2 came out

- **Sector data:** one `.sector` asset per sector (`Assets/sectors/`, type `SectorDefinition`): name, id, order from the star, world position, radius, prefab, starter flag, map colour. There is no separate system or site file: the system is every `.sector` asset, ordered by `Order`, and a sector's sites are the `SiteSpawn`s inside its prefab.
- **Haven** is `Assets/sectors/haven.sector` (at the origin, radius 60,000, starter) with `prefabs/sectors/haven.prefab`: the asteroid field, the set dressing and the Haven Station spawner, moved out of `space.scene` unchanged. **To edit Haven's space, open that prefab**; the scene only shows it as a preview. `space.scene` keeps what isn't tied to a place: sun, camera, HUD, Game Manager, backdrop, stars and dust.
- **`SectorStreamer`** (on the Game Manager) builds a sector's prefab at its position with ids derived from the sector id. The host keeps a sector loaded while any player (ship or character) is within its radius; a client keeps the one its camera is in; both keep `Destination` (for the jump drive). A sector unloads 10 s after nobody wants it (1.25x radius, so it doesn't flicker at the edge). Joining clients adopt the host's snapshot copy.
- **Unloading:** networked objects in the sector are moved out first. On the host, ships and players are kept and NPCs and pickups are removed; on a client, everything networked is kept (the host decides) and `NetParent` re-attaches it when the sector comes back.
- **Asteroids:** mining messages name the field by its object id (the same everywhere). The host remembers changed rocks while a field's sector is unloaded (`AsteroidField.Memory`), including depleted rocks' respawn times. A client asks the host for its field's changed rocks from the field's first update (not `OnStart`: a joining client is still loading then).
- **Tests:** `Tools/tests/sector_streaming.cs` (offline: load, unload, reload, rocks kept); the multiplayer join was checked with `NetDiag` (sector and rock state now in the report).

### How milestones 3-4 came out

- **Layout** (sector centre, world units; the star sits at -450,000, -200,000, set on the streamer): Cinder (-692,487, -60,000), Haven (0, 0), Ridgeway (-90,000, -823,538), Blight (-623,648, 784,808). Haven to its neighbours is ~690,000-830,000; Haven to Blight ~1,000,000.
- **Planets:** all 14 pack planets imported (`models/planets`, `Tools/import_art.py`). They're UV-mapped onto the pack's land and cloud masks, not the ship atlas, so `import_art.py` bakes a colour texture per kind from those masks (`materials/planets/planet_{earth,mars,lava,toxic}.vmat`; lava glows). Picked from a rendered lineup: Haven = 05 (earth, 1.8x), Ridgeway = 02 (mars, 1.7x), Cinder = 03 (lava, 1.0x), Blight = 04 (toxic, 1.0x). Each sits ~46,000-48,000 below the flight plane, placed so it shows beside the sector's station.
- **Per-sector look:** each `.sector` has a nebula backdrop, its tint and a sun colour. The streamer turns the scene's sun so it comes from the star and swaps the backdrop when your camera's sector changes.
- **Per-sector traffic:** `NpcSpawner` moved from the Game Manager onto each sector prefab's root; it spawns round its own sector, picks that sector's police station and field, and removes its ships when the sector unloads. `ExploreJob` stays in its own sector. Haven: 2 police, 2 explorers, 3 miners. Ridgeway: 2 police, 1 explorer, 2 miners. Cinder and Blight: 1 explorer, 3 miners (no police).
- **Re-dress:** Haven keeps its asteroid field and capital ships and gets its planet; the decorative stations and the wreck field left it. The wreck field is split between Cinder and Blight. Ridgeway gets a few ships and a decor station. Cinder and Blight have dense fields (220 rocks on the flight plane, 520 below) tinted to their planet.
- **Ridgeway** has a second copy of the trade station (`SiteSpawn`, its own site id): 172 houses, its own police.
- **Pirate station** (`Tools/setup_pirate_station.py` -> `prefabs/stations/pirate_station.prefab`): Station_04 at 2.2x across and 1.2x tall, raised 4,500 so the flight plane runs through the ring band and the hub stays under the flying camera. Two bays in the modules at 15 and 195 degrees (5,400 wide, mouth at radius 10,600, 2 pads of 2,500 x 2,000 side by side), each with a dock zone, airlock and a doorway each side into one plain ring hall all the way round. No rooms, hub or spoke interiors. Hull collider: hub, ring segments with gaps at the bays, a wall behind each bay. Placed at Blight (local 15,000, 8,000) as "Blight Pirate Station".
- **System list:** the streamer's `System` property lists the four `.sector` assets, so they load with the scene (`ResourceLibrary.GetAll` only finds loaded ones). The editor previews only the starter sector unless `PreviewAllInEditor` is on.
- **Admin keys:** numpad 3/4/6/7/8/9 always use the starter station (loading it again if it unloaded). Numpad 1 goes to the first bay of the first lawless sector with a station (Blight).
- **Clients tell the host which sectors they have loaded** (`SectorStreamer.WantSectors`), and the host keeps those loaded too: a client's character standing in a sector the host hadn't loaded has no parent on the host, so the host can't tell where it is from its position. Verified: a client going to Ridgeway made the host load Ridgeway with the same ids.
- **Tests:** `Tools/tests/sectors_system.cs` (offline: the system, numpad 1 to the pirate bay with Blight's look, Haven unloading with its traffic, numpad 8 back, Ridgeway's station).

### How milestone 5 came out

- **The client-parenting "blocker" was our own anti-cheat, not the engine.** Traced with a parent-change hook on the client: the host's character motion check (`PlayerCharacter.CheckMotion`) saw the character change ship without going through a door and sent it back (`SendBack`). So no networked anchors are needed. Admin moves on a client now ask the host first (`PlayerCharacter.AllowAdminMove`: editor host only, loads the target sector there and lets the next moves through for 2 s). Verified: `NetDiag.ClientsToSector("Ridgeway")` keeps the client aboard Ridgeway's station. Engine rules learnt on the way: a client can't parent its own object under a networked object someone else owns (`GameObject.CanChangeParent`), but snapshot or locally built objects are fine.
- **Jump drive** (`Code/Ships/Ship.Jump.cs`, part of `Ship`): `StartJump(sector)` -> the host checks and takes the fuel (`RequestJump`) and remembers the jump -> spool 2.5 s (the ship stops) -> turn to face the arrival point (120 deg/s) -> travel: rotation locked, body kinematic, collider off, 2 s ramps, cruise at 50,000 u/s or faster for long trips (at most ~18 s of travel) -> arrive at half the sector's radius short of its centre, coasting. Fuel: `ceil(distance / 40,000 - 7.5)`, at least 3 (Haven to Ridgeway 12; across the system ~35). Cancel (K) while spooling or turning; the fuel is spent.
- **Host checks:** the ship's speed check and the fuel watcher stand aside while the ship is near the approved line, until the owner says it arrived (or a timeout). Characters aboard don't move relative to the ship, so nothing changes for them.
- **Streaming:** the destination loads when the jump is approved (owner: `Destination`; host: approved jumps), and a ship on its travel leg doesn't load the sectors it passes.
- **Controls:** K at the helm jumps (the destination comes from the system map, milestone 6); the flight HUD shows destination, distance, fuel and time, then the phase. Stars and dust stretch into streaks above 6,000 u/s of camera speed (`Starfield`).
- **Per-connection relevancy:** `SectorVisibility` on NPC ships, pickups and unclaimed ships: the host only sends them to clients that have their sector loaded (the engine's `INetworkVisible`; the component also turns off `AlwaysTransmit`). Verified: after a client left Ridgeway, Ridgeway's networked NPC ships were gone on that client while the host kept running them. NPCs on foot keep their own 16,000-unit range.
- **`NetParent`** now waits 0.5 s before re-attaching a proxy (the owner's parent change arrives before its synced id).
- **Tests:** `Tools/tests/jump_drive.cs` (offline: costs, phases, straight line, streaks, streaming, arrival, still aboard). Multiplayer checked by hand with `NetDiag.ClientsTakeShip` / `ClientsJump`: a client jumped Haven -> Ridgeway, the host followed it without a pull-back and charged 13 fuel.

### How milestone 6 came out

- **`SystemMap`** (`Code/UI/SystemMap.razor`, on the scene's HUD object): M opens and closes it anywhere, on foot or flying. Drawn like the game's top-down view (world +x up): the sun in the middle, a dotted orbit per sector at its real distance from the star (scaled so the outermost fits), each planet where its sector is, with its name. Your position is a small marker; the sector you're in says "you are here". No description text.
- **Picking a destination:** click a planet; it gets an orange frame and becomes `PlayerPilot.JumpSelection`. The footer shows distance, fuel and travel time, or why you can't jump. Jumping is still K, and only at the helm. J (the stand-in) is gone.
- While the map is open the mouse belongs to it: the ship doesn't turn to the cursor or fire, and on foot it counts as a menu (no aiming or using).
- **Icons:** `Tools/map_icons.py` bakes `Assets/ui/map/planet_{earth,mars,lava,toxic}.png` and `sun.png` from the planet textures (sphere-mapped, lit from the upper left, rim glow). Each `.sector` has `MapIcon` and `MapSize` (Map group).
- Checked in play mode by screenshot (map open, destination set). Clicking a planet wasn't tested by the cli (no mouse); try it in game.
- **Moved into the ship computer (2026-12-05).** M no longer opens a map, and the full-screen `SystemMap` is gone. The map is now the **starmap** program on each ship's computer (`Code/UI/Computer/StarmapApp.razor`), in a window that scales to fit. It shows the ship the computer is in. Station and ship computers share an abstract `Computer` base (`Code/Computer/Computer.cs`); each kind lists its programs (`Apps`), which also fill its `/apps` folder. `StationComputer` has terminal and chat; `ShipComputer` adds starmap. Ships use `prefabs/props/ship_computer.prefab`. The interceptor has no computer yet. Test: `Tools/tests/ship_computer.cs`.

### How milestone 7 came out

- **Leaving:** the host holds the leaver's player object (credits, inventory, quests, ship orders) instead of the engine deleting it, and parks their ships where they are: stopped, any jump cancelled, pilot cleared, still claimed. Their character goes. A claimed ship is always sent to its owner, whatever sector they're in.
- **Coming back:** `SpaceGameManager.Rejoin` matches the same Steam account (`PlayerKey`), moves ship claims and ship orders from the old connection id to the new one and gives the player object back (`AssignOwnership`). The pilot wakes up (`StartAsOwner`) aboard its home ship, or at the starter station if it has none. Taking the helm hands the ship's ownership over as usual. Kept until the server restarts.
- **Gotcha:** the orphan mode must go in the spawn (`NetworkSpawnOptions.OrphanedMode = Host`). `Network.SetOrphanedMode` after spawning a client-owned object is refused (only the owner may change it), so the engine deleted everything on leave.
- Tested with a local client (`PlayerKey` swapped so the new test account counts as the same player): took a ship, got credits, was killed, came back aboard the parked ship with the credits.

## Risks

- **Duplicate player characters on the host** (found in milestone 5's multiplayer runs, not caused by it): right after a client joins, the host has two copies of that client's character, and a ship swap adds a third; the stale ones sit at the spawn point and spam "Pulled back ... changed ship" warnings. The editor test flow (play first, then host) also leaves an ownerless host character. Needs its own look.
- **Editor test flow:** NPCs spawned before `network_start_hosting` aren't networked at all (each machine runs its own copy). Test relevancy with sectors loaded after hosting.
- **Helm in offline tests:** `TakeHelm` right after `SwapHomeShip` is refused ("You need to be aboard") even with the character aboard; `jump_drive.cs` doesn't need the helm.

- **Editor-hosted test clients and new assets:** a local client of the editor read a stale 450-byte copy of `pirate_station.prefab_c` (an asset created during that editor session; the copy on disk was complete), so the client couldn't build the pirate station. `SiteSpawn.Content` falls back to reading the prefab file when a prefab's content is empty, which didn't help in that case. Most likely fixed by restarting the editor; check again then.

- **Joining a game in progress:** the joining client gets the networked players and NPCs before its own copy of the station may exist, so their parent (the station) has to be found when the station is built. Solved in milestone 1 (see above); tested with a second local instance: `Tools/tests/net_sites.cs`.
- **Two copies of one station:** sections, houses and quests must stay per site (ids are per site, so they should).

## Done: station streaming (phases 0-2)

- `Tools/setup_station.py` writes 33 section prefabs (`prefabs/stations/trade_station/`). The station prefab keeps only gameplay objects and a `StationSection` marker per section, with baked walls, floors and bounds.
- `SectionStreamer` loads sections in this machine's camera view and tracks which ring halls have a player near them (host). `CivilianSpawner` fills a hall only while someone is near.
- Results: every spot at the 90 fps cap (was 16-22 ms CPU frames); wall checks 2 µs (was 90). Tests: `Tools/tests/perf_station.cs`, `Tools/tests/station_streaming.cs`.
