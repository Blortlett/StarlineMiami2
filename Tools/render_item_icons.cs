// Renders item icons (transparent 256x256 PNGs) into Assets/ui/items from in-game models, so tier materials match.
// Run in the open editor: sbox-cli --call run_csharp {"path":"<abs path to this file>"}. Add a row to jobs for new items,
// then set the item's Icon to ui/items/<name>.png. Pitch/yaw/roll aim the orthographic camera.
var outDir = System.IO.Path.Combine( Project.Current.GetAssetsPath(), "ui/items" );
System.IO.Directory.CreateDirectory( outDir );

// name, model, material override, pitch, yaw, roll
var jobs = new (string name, string model, string mat, float p, float y, float r)[]
{
	("pistol", "models/weapons/sm_wep_pistol_01.vmdl", null, 8, 70, 0),
	("rusty_pistol", "models/weapons/sm_wep_pistol_01.vmdl", "materials/weapons/weapon_rusty.vmat", 8, 70, 0),
	("exotic_pistol", "models/weapons/sm_wep_pistol_01.vmdl", "materials/weapons/weapon_exotic.vmat", 8, 70, 0),
	("rifle", "models/weapons/sm_wep_rifle_01.vmdl", null, 8, 70, 0),
	("rusty_rifle", "models/weapons/sm_wep_rifle_01.vmdl", "materials/weapons/weapon_rusty.vmat", 8, 70, 0),
	("exotic_rifle", "models/weapons/sm_wep_rifle_01.vmdl", "materials/weapons/weapon_exotic.vmat", 8, 70, 0),
	("shotgun", "models/weapons/sm_wep_shotgun_01.vmdl", null, 8, 70, 0),
	("rusty_shotgun", "models/weapons/sm_wep_shotgun_01.vmdl", "materials/weapons/weapon_rusty.vmat", 8, 70, 0),
	("exotic_shotgun", "models/weapons/sm_wep_shotgun_01.vmdl", "materials/weapons/weapon_exotic.vmat", 8, 70, 0),
	("baseball_bat", "weaponmodels/baseball_bat/mod_baseball_bat.vmdl", null, 8, 70, 45),
	("rock", "models/asteroids/sm_env_astroid_01.vmdl", null, 30, 45, 0),
	("heavy_missile", "models/furniture/sm_prop_missile_01.vmdl", null, 15, 60, -45),
	("fuel", "models/furniture/sm_prop_barrel_01.vmdl", null, 25, 45, 0),
	("gatling_rounds", "models/furniture/sm_prop_crate_ammo_01.vmdl", null, 30, 45, 0),
};

var results = new System.Collections.Generic.List<object>();
foreach ( var job in jobs )
{
	var scene = new Scene();
	using ( scene.Push() )
	{
		var go = new GameObject( true, "m" );
		var mr = go.Components.Create<ModelRenderer>();
		mr.Model = Model.Load( job.model );
		if ( mr.Model is null || mr.Model.IsError ) { results.Add( new { job.name, error = "model" } ); continue; }
		if ( job.mat is not null ) mr.MaterialOverride = Material.Load( job.mat );

		var rot = Rotation.From( job.p, job.y, job.r );
		var b = mr.Bounds;
		float minR = float.MaxValue, maxR = float.MinValue, minU = float.MaxValue, maxU = float.MinValue;
		foreach ( var c in b.Corners )
		{
			var rr = Vector3.Dot( c, rot.Right ); var uu = Vector3.Dot( c, rot.Up );
			minR = MathF.Min( minR, rr ); maxR = MathF.Max( maxR, rr );
			minU = MathF.Min( minU, uu ); maxU = MathF.Max( maxU, uu );
		}
		var size = MathF.Max( maxR - minR, maxU - minU );
		var center = b.Center + rot.Right * ((minR + maxR) / 2 - Vector3.Dot( b.Center, rot.Right ))
			+ rot.Up * ((minU + maxU) / 2 - Vector3.Dot( b.Center, rot.Up ));

		var camGo = new GameObject( true, "cam" );
		var cam = camGo.Components.Create<CameraComponent>();
		cam.BackgroundColor = Color.Transparent;
		cam.Orthographic = true;
		cam.OrthographicHeight = size * 1.08f;
		cam.ZFar = 100000;
		camGo.WorldRotation = rot;
		camGo.WorldPosition = center - rot.Forward * (b.Size.Length * 2 + 100);

		var sun = new GameObject( true, "sun" ).Components.Create<DirectionalLight>();
		sun.WorldRotation = Rotation.From( 50, job.y - 40, 0 );
		sun.LightColor = Color.White * 2.2f;
		sun.SkyColor = Color.White * 0.55f;
		sun.Shadows = false;

		var bmp = new Bitmap( 256, 256 );
		cam.RenderToBitmap( bmp );
		var path = System.IO.Path.Combine( outDir, job.name + ".png" );
		System.IO.File.WriteAllBytes( path, bmp.ToPng() );
		results.Add( new { job.name, size } );
	}
}
return results;
