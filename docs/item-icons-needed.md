# Item icons still needed

Items with no model in the project, so no icon could be rendered. They show the coloured tile with a short name until
an icon is set.

## Format

- **256 x 256 PNG with a transparent background** (same as the drug icons in `Assets/ui/drugs`).
- Slots draw at 56 px (78 px for armor), so 256 is plenty and stays sharp. Don't go below 128.
- Keep the object centred with a few pixels of empty margin. The slot already pads it, so don't add a frame or background.
- Fill the square: put long objects on a diagonal.
- Drop files into `Assets/ui/items/<item file name>.png` (e.g. `bandage.png`) and set the item's **Icon** field to
  `ui/items/<name>.png`. Or tell Claude and it will hook them up.

## Need sourcing (no model anywhere)

| Item file | Name | What it is |
|---|---|---|
| `metal.item` | Metal | refined metal (ingots or plates) |

## Ship modules (models probably exist, not yet rendered)

The Synty pack has turret models (`SM_Prop_Turret_*`) that aren't imported into the project. These could be rendered
instead of sourced, once someone picks which turret is which module (left as tiles for now, by choice):

| Item file | Name |
|---|---|
| `gatling_cannon.item` | Gatling Cannon |
| `pulse_laser.item` | Pulse Laser |
| `mining_laser.item` | Mining Laser |
| `heavy_missile_launcher.item` | Heavy Missile Launcher |

## Already done

- Rendered from in-game models (`Tools/render_item_icons.cs`): pistol, rifle, shotgun (standard, rusty and exotic),
  baseball bat, rock (asteroid), heavy missile, fuel (barrel), gatling rounds (ammo crate).
- Sourced art (2026-12-09): bandage, burger, cash (paper money), small rounds, shotgun shells, security bypass, hand miner (pickaxe).
- Drugs: hand-made icons in `Assets/ui/drugs`.
- Armor: uses its clothing's own icon automatically.
