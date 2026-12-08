"""
Imports models and textures from the Synty POLYGON Sci-Fi Space pack into Assets/.

  - copies the FBX / PNG files we use
  - writes .vmdl wrappers (all using the shared atlas material) and our .vmat materials

It deliberately does NOT touch prefabs or scenes - those are owned by the s&box editor now
(edit them there, or through sbox-cli). Re-running is safe: it only rewrites the files listed here.

Add a model:   put its FBX name in one of the lists below, run, then place it in the editor.
Usage:         python Tools/import_art.py [path-to-art-pack]
"""
import os, shutil, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ART = sys.argv[1] if len(sys.argv) > 1 else r"C:\Users\John\Documents\GameDev\space"
ASSETS = os.path.join(ROOT, "Assets")

# FBX source is centimetres; s&box units are inches. 0.3937 = real size, which matches the
# s&box citizen (72 units = 1.83 m). ModelDoc imports these nose-forward (+X), so no rotation needed.
REAL_SCALE = 0.3937

# Size class per model, relative to real (see docs/plan-walkable-ships.md). Unlisted = 1x real.
# Walkable ships are scaled up so people fit inside; capital ships/stations will be "really large".
CLASS_SCALE = {
    # Player ships are all walkable mobile bases at 2x (people fit inside the body).
    "SM_Ship_Stealth_05": 2.0,          # Interceptor
    "SM_Ship_Fighter_01": 2.0,          # Fighter
    "SM_Ship_Stealth_03": 2.0,          # Striker
    "SM_Ship_Fighter_Heavy_02": 2.0,    # Heavy Fighter
    "SM_Ship_Bomber_01": 2.0,           # Bomber
    "SM_Ship_Bomber_04": 2.0,           # Prospector
    # NPC fighters (Fighter_02, Fighter_04, Fighter_Heavy_04) stay 1x: small craft around your bigger ship.
}

SHIPS = ["SM_Ship_Stealth_05", "SM_Ship_Fighter_01", "SM_Ship_Stealth_03", "SM_Ship_Fighter_Heavy_02",
         "SM_Ship_Bomber_01", "SM_Ship_Bomber_04", "SM_Ship_Fighter_02", "SM_Ship_Fighter_04", "SM_Ship_Fighter_Heavy_04"]
ASTEROIDS = [f"SM_Env_Astroid_0{i}" for i in range(1, 6)] + ["SM_Env_Astroid_Large_01", "SM_Env_Astroid_Large_02"]
# Set dressing: big things that sit far below the flight plane.
PROPS = ["SM_Ship_Station_01", "SM_Ship_Station_02", "SM_Ship_Station_03", "SM_Ship_Station_04", "SM_Ship_Station_05", "SM_Ship_Station_06", "SM_Ship_Colossal_01", "SM_Ship_Galactic_Carrier_01",
         "SM_Ship_Massive_Transport_01", "SM_Ship_Cruiser_01", "SM_Ship_Cruiser_02", "SM_Ship_Cruiser_03",
         "SM_Env_Debris_Structure_01", "SM_Env_Debris_Structure_02", "SM_Env_Debris_Structure_03",
         "SM_Env_Debris_Shell_01", "SM_Env_Debris_Shell_02", "SM_Env_Debris_Shell_03", "SM_Env_Debris_Pipe_01"]
NEBULAS = ["01", "02", "03", "04"]
# Hand weapons held by characters (attached to the citizen's hold_R hand attachment in CharacterBase).
WEAPONS = ["SM_Wep_Pistol_01", "SM_Wep_Rifle_01", "SM_Wep_Shotgun_01"]
# Interior furniture / set dressing (the station plaza's mall-style props; placed by Tools/setup_station.py).
FURNITURE = ["SM_Prop_CornerSeat_01", "SM_Prop_Pillar_Detail_01", "SM_Prop_Barrel_01", "SM_Prop_Plant_Vase_01",
             "SM_Prop_Plant_Vase_02", "SM_Prop_Detail_SynCola_01", "SM_Prop_Detail_SynCola_02",
             # housing (homes): bedroom, bathroom, kitchen, living room
             "SM_Prop_Bed_01", "SM_Prop_Bed_02", "SM_Prop_Bed_03", "SM_Prop_Toilet_01", "SM_Prop_Sink_01",
             "SM_Prop_Decontamination_Shower_01", "SM_Prop_Table_01", "SM_Prop_SquareTable_01", "SM_Prop_CornerTable_01",
             "SM_Prop_Stool_01", "SM_Prop_Stool_02", "SM_Prop_Screen_01", "SM_Prop_Desk_Small_01", "SM_Prop_Desk_End_01",
             "SM_Prop_FoodTray_01", "SM_Prop_Plant_Container_01", "SM_Prop_Detail_Box_01", "SM_Prop_Detail_Box_02",
             # housing (warehouses): crates, carts, workstations, tools
             "SM_Prop_Crate_01", "SM_Prop_Crate_02", "SM_Prop_Crate_Wide_01", "SM_Prop_Crate_Ammo_01",
             "SM_Prop_Crate_Shield_01", "SM_Prop_Crate_health_01", "SM_Prop_Cart_01", "SM_Prop_Cart_Filled_01",
             "SM_Prop_Battery_01", "SM_Prop_Oxygen_Tank", "SM_Prop_Oxygen_Tank_Large", "SM_Prop_ControlPanel_01",
             "SM_Prop_Engine_Construction_01", "SM_Prop_Detail_Tank_01", "SM_Prop_Hose_01", "SM_Prop_MapTable_01",
             "SM_Prop_Detail_Machine_01", "SM_Prop_Missile_01",
             # streets
             "SM_Prop_AirVent_Large_01", "SM_Prop_Detail_Wirebox_01", "SM_Prop_Screen_02",
             # slums: rubble, litter, broken fittings
             "SM_Env_Rubble_Pile_01", "SM_Env_Rubble_Pile_02", "SM_Env_Rubble_Pebbles_01", "SM_Env_Rubble_Pebbles_02",
             "SM_Prop_FoodPacket_01", "SM_Prop_FoodPacket_02", "SM_Prop_FoodPacket_03", "SM_Prop_FoodPacket_04",
             "SM_Prop_Detail_Pipe_Broken_01", "SM_Prop_Detail_Panel_Broken_01", "SM_Prop_Wires_01", "SM_Prop_Wires_03",
             "SM_Prop_Detail_Box_03", "SM_Prop_Detail_Box_04", "SM_Prop_Battery_02", "SM_Prop_Crate_Ammo_02",
             # pirate station lab: research benches, specimens, medical and cryo kit
             "SM_Prop_TestTubes_01", "SM_Prop_Test_Tube_01", "SM_Prop_Test_Tube_02", "SM_Prop_Medical_Isolator_01",
             "SM_Prop_Medical_Machine_01", "SM_Prop_Medical_Scanner_01", "SM_Prop_Medical_Tube_01",
             "SM_Prop_Medical_Cart_01", "SM_Prop_Medical_Cart_02", "SM_Prop_MedicalArms_01", "SM_Prop_Bed_Medical_01",
             "SM_Prop_CryoBed_01", "SM_Prop_Chr_Male_Cryo_01", "SM_Prop_Chr_Female_Cryo_01", "SM_Prop_CenterTube_01",
             "SM_Prop_CenterTube_02", "SM_Prop_ControlPanel_02", "SM_Prop_ControlPanel_03", "SM_Prop_ControlPanel_04",
             "SM_Prop_Screen_03", "SM_Prop_Screen_Small_01", "SM_Prop_DeadZub_01", "SM_Prop_Radar_Panel_01",
             "SM_Prop_Detail_Tank_02", "SM_Prop_Oxygen_Tank_Small"]
# Planets: backdrops far below a sector's flight plane (see Code/World/SectorDefinition.cs). Tinted per sector.
PLANETS = [f"SM_Env_Planet_{i:02d}" for i in range(1, 15)]
# Effect meshes (from FBX/FX_Meshes). Weapons scale these to size in code.
FX = ["SM_MissleBody"]


def write(path, text):
    full = os.path.join(ASSETS, path)
    os.makedirs(os.path.dirname(full), exist_ok=True)
    with open(full, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


def copy(src_rel, dst_rel):
    dst = os.path.join(ASSETS, dst_rel)
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    shutil.copy2(os.path.join(ART, src_rel), dst)


# ───────────────────────────── Materials ─────────────────────────────

ATLAS = "materials/scifi_space/polygon_scifi_space.vmat"
copy("Textures/PolygonSciFiSpace_Texture_01_A.png", "materials/scifi_space/polygon_scifi_space_color.png")
copy("Textures/PolygonSciFiSpace_Emissive_01.png", "materials/scifi_space/polygon_scifi_space_emissive.png")

write(ATLAS, """// SpaceBox - Synty POLYGON Sci-Fi Space atlas (generated by Tools/import_art.py)
Layer0
{
	shader "shaders/complex.shader"
	F_SELF_ILLUM 1

	g_flModelTintAmount "1.000"
	g_vColorTint "[1.000000 1.000000 1.000000 0.000000]"
	TextureColor "materials/scifi_space/polygon_scifi_space_color.png"
	g_bFogEnabled "1"
	g_flMetalness "0.300"
	TextureNormal "materials/default/default_normal.tga"
	TextureRoughness "materials/default/default_rough.tga"

	g_flSelfIllumAlbedoFactor "1.000"
	g_flSelfIllumBrightness "4.000"
	g_flSelfIllumScale "1.000"
	g_vSelfIllumTint "[1.000000 1.000000 1.000000 0.000000]"
	TextureSelfIllumMask "materials/scifi_space/polygon_scifi_space_emissive.png"
}
""")

# Glowing point for stars / dust. White, so ModelRenderer.Tint sets its colour and brightness.
write("materials/scifi_space/star.vmat", """// SpaceBox - glowing point (generated by Tools/import_art.py)
Layer0
{
	shader "shaders/complex.shader"
	F_SELF_ILLUM 1

	g_flModelTintAmount "1.000"
	TextureColor "[1.000000 1.000000 1.000000 0.000000]"
	g_bFogEnabled "0"
	g_flMetalness "0.000"
	TextureRoughness "[1.000000 1.000000 1.000000 0.000000]"

	g_flSelfIllumAlbedoFactor "1.000"
	g_flSelfIllumBrightness "2.000"
	g_flSelfIllumScale "1.000"
	g_vSelfIllumTint "[1.000000 1.000000 1.000000 0.000000]"
	TextureSelfIllumMask "[1.000000 1.000000 1.000000 0.000000]"
}
""")

# Nebula backdrops from the pack's skybox "Down" faces - the camera only ever looks down.
for n in NEBULAS:
    tex = f"materials/scifi_space/nebula_{n}.png"
    copy(f"Textures/FX_Textures/PolygonSciFiSpace_Skybox_{n}_Down.png", tex)
    write(f"materials/scifi_space/nebula_{n}.vmat", f"""// SpaceBox - nebula backdrop {n} (generated by Tools/import_art.py)
Layer0
{{
	shader "shaders/complex.shader"
	F_SELF_ILLUM 1

	g_flModelTintAmount "1.000"
	TextureColor "{tex}"
	g_bFogEnabled "0"
	g_flMetalness "0.000"
	TextureRoughness "[1.000000 1.000000 1.000000 0.000000]"

	g_flSelfIllumAlbedoFactor "1.000"
	g_flSelfIllumBrightness "1.000"
	g_flSelfIllumScale "1.000"
	g_vSelfIllumTint "[1.000000 1.000000 1.000000 0.000000]"
	TextureSelfIllumMask "{tex}"
}}
""")

# ───────────────────────────── Models ─────────────────────────────

VMDL = """<!-- kv3 encoding:text:version{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d} format:modeldoc29:version{3cec427c-1b0e-4d48-a90a-0436f33a6041} -->
{
	rootNode =
	{
		_class = "RootNode"
		children =
		[
			{
				_class = "MaterialGroupList"
				children =
				[
					{
						_class = "DefaultMaterialGroup"
						remaps = [  ]
						use_global_default = true
						global_default_material = "%MAT%"
					},
				]
			},
			{
				_class = "RenderMeshList"
				children =
				[
					{
						_class = "RenderMeshFile"
						name = "%NAME%"
						filename = "%FBX%"
						import_translation = [ 0.0, 0.0, 0.0 ]
						import_rotation = [ 0.0, 0.0, 0.0 ]
						import_scale = 1.0
						align_origin_x_type = "None"
						align_origin_y_type = "None"
						align_origin_z_type = "None"
						parent_bone = ""
						import_filter =
						{
							exclude_by_default = false
							exception_list = [  ]
						}
					},
				]
			},
			{
				_class = "ModelModifierList"
				children =
				[
					{
						_class = "ModelModifier_ScaleAndMirror"
						scale = %SCALE%
						mirror_x = false
						mirror_y = false
						mirror_z = false
						flip_bone_forward = false
						swap_left_and_right_bones = false
					},
				]
			},
		]
		model_archetype = ""
		primary_associated_entity = ""
		anim_graph_name = ""
		base_model_name = ""
	}
}
"""


def import_model(src_name, folder, src_dir="FBX"):
    lower = src_name.lower()
    fbx = f"models/{folder}/{lower}.fbx"
    copy(f"{src_dir}/{src_name}.fbx", fbx)
    write(f"models/{folder}/{lower}.vmdl",
          VMDL.replace("%MAT%", ATLAS).replace("%NAME%", lower).replace("%FBX%", fbx).replace("%SCALE%", f"{REAL_SCALE * CLASS_SCALE.get(src_name, 1.0):.5f}"))


for m in SHIPS: import_model(m, "ships")
for m in ASTEROIDS: import_model(m, "asteroids")
for m in PROPS: import_model(m, "props")
for m in FX: import_model(m, "fx", "FBX/FX_Meshes")
for m in WEAPONS: import_model(m, "weapons")
for m in FURNITURE: import_model(m, "furniture")
for m in PLANETS: import_model(m, "planets")


# Doors: the doorframe FBX holds two meshes, the frame and its door panel (child node SM_Bld_Wall_Door_01). Each becomes
# its own model from the same FBX (via the import filter) so the panel can slide open on its own (Code/Interior/Door.cs).
DOORS = {"SM_Bld_Wall_Doorframe_02": "SM_Bld_Wall_Door_01"}


def import_split(src_name, part, folder):
    lower, fbx = src_name.lower(), f"models/{folder}/{src_name.lower()}.fbx"
    copy(f"FBX/{src_name}.fbx", fbx)
    base = VMDL.replace("%MAT%", ATLAS).replace("%FBX%", fbx).replace("%SCALE%", f"{REAL_SCALE:.5f}")
    filt = "exception_list = [  ]"
    assert filt in base
    keep = base.replace("exclude_by_default = false", "exclude_by_default = true").replace(filt, f'exception_list = [ "{part}" ]')
    drop = base.replace(filt, f'exception_list = [ "{part}" ]')
    write(f"models/{folder}/{lower}.vmdl", drop.replace("%NAME%", lower))
    write(f"models/{folder}/{part.lower()}.vmdl", keep.replace("%NAME%", part.lower()))


for m, part in DOORS.items(): import_split(m, part, "doors")


# ───────────────────────────── Planet materials ─────────────────────────────
# The pack's planets are UV-mapped onto its land and cloud masks (they need its own planet shader). We bake a colour
# texture per planet kind instead: low ground (black in the mask: sea, lava, sludge) to high ground, then clouds.
# A sector picks a kind with ModelRenderer.MaterialOverride. Needs Pillow (pip install pillow).
PLANET_KINDS = {
    #          low (mask 0)      high (mask 1)     clouds            cloud amount  low glows
    "earth":  ((18, 52, 128),   (62, 118, 54),    (235, 240, 245),  0.85,         False),
    "mars":   ((112, 46, 26),   (196, 104, 58),   (226, 176, 138),  0.30,         False),
    "lava":   ((255, 96, 16),   (44, 32, 30),     (70, 60, 58),     0.45,         True),
    "toxic":  ((128, 166, 30),  (66, 76, 40),     (206, 222, 96),   0.60,         False),
}


def planet_materials():
    from PIL import Image
    land = Image.open(os.path.join(ART, "Textures/Planet_Land_Mask_01.png")).convert("L").resize((1024, 1024))
    cloud = Image.open(os.path.join(ART, "Textures/Planet_Cloud_Mask_01.png")).convert("L").resize((1024, 1024))
    for kind, (low, high, cl, amount, glow) in PLANET_KINDS.items():
        base = Image.composite(Image.new("RGB", land.size, high), Image.new("RGB", land.size, low), land)
        cmask = cloud.point(lambda v: int(v * amount))
        color = Image.composite(Image.new("RGB", land.size, cl), base, cmask)
        tex = f"materials/planets/planet_{kind}.png"
        os.makedirs(os.path.join(ASSETS, "materials/planets"), exist_ok=True)
        color.save(os.path.join(ASSETS, tex))
        illum = ""
        if glow:
            mask = f"materials/planets/planet_{kind}_glow.png"
            Image.composite(Image.new("L", land.size, 0), land.point(lambda v: 255 - v), cmask).save(os.path.join(ASSETS, mask))
            illum = f"""	F_SELF_ILLUM 1
	g_flSelfIllumAlbedoFactor "1.000"
	g_flSelfIllumBrightness "3.000"
	g_flSelfIllumScale "1.000"
	g_vSelfIllumTint "[1.000000 1.000000 1.000000 0.000000]"
	TextureSelfIllumMask "{mask}"
"""
        write(f"materials/planets/planet_{kind}.vmat", f"""// SpaceBox - {kind} planet (generated by Tools/import_art.py)
Layer0
{{
	shader "shaders/complex.shader"
{illum}
	g_flModelTintAmount "1.000"
	TextureColor "{tex}"
	g_bFogEnabled "0"
	g_flMetalness "0.000"
	TextureRoughness "[0.900000 0.900000 0.900000 0.000000]"
}}
""")


planet_materials()

print(f"Imported {len(SHIPS)} ships, {len(ASTEROIDS)} asteroids, {len(PROPS)} props, {len(NEBULAS)} nebulas, {len(FX)} fx, {len(WEAPONS)} weapons")
