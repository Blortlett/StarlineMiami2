# Workflow

## Working with the editor through `sbox-cli`

s&box ships `sbox-cli`, a bridge to a running editor (it can also run as an MCP server). It connects to the editor that has this project open, over a local pipe, with no network involved. Run it from the project folder.

```powershell
& "C:\Program Files (x86)\Steam\steamapps\common\sbox\bin\managed\sbox-cli.exe" --call editor_status
```

- **Instructions:** run `sbox-cli --skill sbox-cli` for the full guide.
- **Tool list:** `--call list_toolsets` shows the toolsets; `--call describe_toolset '{"name":"scene"}'` gives one toolset's tools and arguments.
- **Register it as an MCP server** (so Claude gets the tools directly):

  ```powershell
  claude mcp add sbox -- "C:\Program Files (x86)\Steam\steamapps\common\sbox\bin\managed\sbox-cli.exe" --connect
  ```

Tools used so far:

| Tool | Used for |
|---|---|
| `editor_status`, `compile_status` | Checking that the code compiled after an edit (`IsCompiling`, `LastCompileSucceeded`) |
| `asset_search` (`compileFailedOnly`) | Checking that imported models and materials compiled |
| `get_component_type` | Confirming a new component hot-reloaded and seeing its properties |
| `create_game_object`, `add_component`, `set_component`, `spawn_models` | Building the scene (undoable in the editor) |
| `play_start` / `play_stop`, `camera_screenshot` | Looking at the game without touching the screen |
| `run_csharp` | Measuring behaviour in the running game (for example AI closest approach) and probing engine values |
| `asset_read` / `asset_write` | Editing prefabs, which can't be opened as scenes. `Tools/mount_loadouts.py` and `Tools/greybox_heavy_interior.py` work this way |
| `save_scene` | Saving changes to disk |

Rules of thumb:
- Change scenes and prefabs through the editor tools, not by rewriting their files by hand.
- Changes made during play mode disappear when it stops.
- `run_csharp` has no undo.
- **Testing in play mode:** `run_csharp` can drive the game (call `Weapon.UpdateTrigger`, set positions, read values) and return a `Bitmap` from `Scene.Camera.RenderToBitmap`. That's the way to capture short-lived effects; `camera_screenshot` arrives too late for 0.5 s bolts. If the user is playing at the same time, use read-only checks only, because these scripts take over the ship.
- **`save_scene` during play mode** targets the running game, not the edited scene. Stop play first.

### Automated tests

`Tools/tests/` holds `run_csharp` scripts that drive the running game with exact inputs (`ScriptedPilot`, `PlayerCharacter.ScriptedMove`) and report numbers:
- `flight_metrics.cs` (FlightSandbox mode): ship feel in ship-lengths and screen-heights.
- `walkable_ship.cs` (WalkableShip mode): walls, drift, helm and cruise control.

They take over your ship while they run, so don't run them while someone is playing. From the project folder:

```powershell
& "C:\Program Files (x86)\Steam\steamapps\common\sbox\bin\managed\sbox-cli.exe" --call run_csharp '{\"path\":\"C:/Users/John/source/repos/SpaceBox/spacebox/Tools/tests/walkable_ship.cs\"}'
```

### Multiplayer testing

`network_start_hosting` puts the editor into play mode as the host. `network_spawn_instance` launches a client, but that client can't be scripted. For one you can drive, launch it yourself with `-mcp` (the same arguments `network_spawn_instance` uses, read from its process):

```powershell
& "C:\Program Files (x86)\Steam\steamapps\common\sbox\sbox.exe" -joinlocal +net_local_port 55333 +instanceid 1 -sw -w 1280 -h 720 -mcp
```

The host pulls back client characters and ships that teleport or change ship without a door (`MotionCheck`): a script that teleports a client on purpose should run `SpaceBox.MotionCheck.Enabled = false;` on the host first. Once `network_status` on the host shows it connected, `sbox-cli --connect <client pid> --call run_csharp ...` runs scripts inside the client. `PlayerCharacter.Local` is the client's own character there, and the host's character is a proxy. Run a host script and a client script at the same time (one in the background) to check what replicates. The client logs to `<engine>/logs/sbox.log`.

Both instances share one PC, and the unfocused one is capped by `fps_max_inactive`. Judge frame rate on two PCs.

### Editing code
1. Save the `.cs` / `.razor` file. The editor compiles and hot-reloads it.
2. Wait until `editor_status` shows `IsCompiling: false`, then check `LastCompileSucceeded`.
3. `dotnet build Code/spacebox.csproj` also works for a quick compile check outside the editor.

Check engine APIs in `<engine>/bin/managed/Sandbox.Engine.xml`. s&box is not Unity, so APIs remembered from Unity often won't compile.

## Git

`.gitignore` is set up for an s&box *game* project. Everything is tracked except:

| Ignored | Why |
|---|---|
| `.sbox/` | Local editor data: build records, cloud cache, thumbnails, viewport state |
| `*_c` | Compiled assets; the editor rebuilds them from source |
| `*.csproj`, `*.slnx`, `*.sln`, `**/Properties/launchSettings.json` | Generated by the editor; they contain paths to your Steam install |
| `obj/`, `bin/` | Build output |
| `.vs/`, `.vscode/`, `.idea/`, `*.user` | IDE settings |

Keep `.meta` files: they store each asset's ID.

`docs/`, `Tools/`, `ProjectSettings/` and `spacebox.sbproj` are all tracked.

The FBX and PNG files are about 8 MB now and will grow. Consider Git LFS for `*.fbx` / `*.png` before the first push to a remote. It isn't set up yet.

## Known issues and gotchas

- **New input actions:** the editor reads `ProjectSettings/Input.config` only at startup. `PlayerPilot` falls back to raw keys until you restart.
- **Nebula artefacts:** faint blurry squares remain where bloom picks up the tiny stars in the nebula texture. Dimming the backdrop tint reduced them.
- **Asteroid look:** asteroids are a flat grey from the atlas, which is fine for now.
- **Multiplayer:** two-player tests with a scripted client ([architecture.md](architecture.md#two-player-test-2026-12-04), [plan-multiplayer.md](plan-multiplayer.md)); the walkable and flight-sandbox starts haven't been run with a client.
- **Hot-reload and statics:** static fields keep their values across hot-reload. A cached asset in a static (like the glow material in `Effects`) keeps the old one unless the code checks for it.
- **Fixed-update interpolation:** objects spawned or moved inside `OnFixedUpdate` are smoothed over the next frame. Spawned effects set `GameObjectFlags.NoInterpolation` (see [weapons.md](weapons.md)).
- **`GetComponent<T>()` skips disabled components.** Pass `true` to include them.
- **Direct scene edits from `run_csharp` don't mark the scene dirty,** so `save_scene` silently saves nothing. Set `Editor.SceneEditorSession.Active.HasUnsavedChanges = true` first (`rescale_world.py` does).
- **`CitizenAnimationHelper` is obsolete** (it uses the older animation graph system) but still works; moving to the newer system is on the list.
- **Units:** the ship code assumes `Rigidbody.AngularVelocity` is in radians/s. Turning looks right in-game, which suggests that's correct.
