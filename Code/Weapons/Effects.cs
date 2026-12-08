using System;

namespace SpaceBox;

/// <summary>
/// Cheap placeholder VFX built from glowing spheres and point lights: bolts, impact flashes, explosions.
/// Everything here is local-only (never networked, never saved). Swap for particle effects later.
/// </summary>
public static class Effects
{
	const string GlowMaterialPath = "materials/scifi_space/glow.vmat"; // unlit: colour = tint
	const string SphereModelPath = "models/dev/sphere.vmdl";

	static Material _glow;
	static Model _sphere;
	// Static caches survive hot-reload, so re-load if the path constant has changed since.
	static Material Glow => _glow is not null && _glow.ResourcePath == GlowMaterialPath ? _glow : (_glow = Material.Load( GlowMaterialPath ));
	static Model Sphere => _sphere ??= Model.Load( SphereModelPath );

	/// <summary>A glowing ellipsoid of world size <paramref name="size"/> on its own child object.</summary>
	public static GameObject CreateGlow( GameObject parent, Color tint, Vector3 size )
	{
		var go = new GameObject( parent, true, "Glow" );
		go.Flags |= GameObjectFlags.NoInterpolation; // don't blend in the initial stretch (see Projectile.CreateObject)
		float model = MathF.Max( 1f, Sphere.Bounds.Size.x );
		go.LocalScale = size / model;

		var r = go.Components.Create<ModelRenderer>();
		r.Model = Sphere;
		r.MaterialOverride = Glow;
		r.RenderType = ModelRenderer.ShadowRenderType.Off;
		r.Tint = tint.WithAlpha( 1f ); // alpha < 1 renders as dithered fade on opaque materials
		return go;
	}

	public static PointLight CreateLight( GameObject parent, Color color, float radius )
	{
		var light = parent.Components.Create<PointLight>();
		light.Radius = radius;
		light.Shadows = false;
		light.LightColor = (color * 2f).WithAlpha( 1f );
		return light;
	}

	/// <summary>Small flash where a bolt hits something.</summary>
	public static void Impact( Scene scene, Vector3 position, Color color, float size )
	{
		Flash( scene, position, color * 2f, size, 0.18f, size * 3f );
	}

	/// <summary>Big multi-part fireball. Also shakes the camera if it's near the local player.</summary>
	public static void Explosion( Scene scene, Vector3 position, float radius )
	{
		Flash( scene, position, new Color( 1f, 0.45f, 0.12f ) * 2.5f, radius * 1.2f, 0.55f, radius * 4f );
		Flash( scene, position, new Color( 1f, 0.8f, 0.45f ) * 3.5f, radius * 0.5f, 0.25f, 0f );

		var rng = Game.Random;
		for ( int i = 0; i < 4; i++ )
		{
			var offset = new Vector3( rng.Float( -1f, 1f ), rng.Float( -1f, 1f ), 0 ) * radius * 0.5f;
			Flash( scene, position + offset, new Color( 1f, 0.3f, 0.06f ) * 1.8f, radius * rng.Float( 0.4f, 0.8f ), rng.Float( 0.4f, 0.8f ), 0f );
		}

		ShakeIfNear( scene, position, radius * 6f, radius / 25f );
	}

	/// <summary>Shake the main camera, scaled by how close the local player's ship is.</summary>
	public static void ShakeIfNear( Scene scene, Vector3 position, float range, float amplitude )
	{
		var cam = scene.Camera;
		var me = PlayerPilot.Local?.CurrentShip;
		if ( !cam.IsValid() || !me.IsValid() ) return;

		float d = me.WorldPosition.WithZ( 0 ).Distance( position.WithZ( 0 ) );
		if ( d > range ) return;

		float k = 1f - d / range;
		CameraShake.AddTrauma( amplitude * k * 0.1f );   // amplitude ~10 = a full shake
	}

	/// <summary>A thin streak from <paramref name="from"/> to <paramref name="to"/> (world space) that fades in a
	/// blink: hand-weapon shots. With a <paramref name="parent"/> (the ship, for shots inside) it moves with it.</summary>
	public static void Tracer( Scene scene, Vector3 from, Vector3 to, Color color, float width = 3f, float duration = 0.09f, GameObject parent = null )
	{
		var dir = to - from;
		float len = dir.Length;
		if ( len < 1f ) return;

		var go = new GameObject( true, "Tracer" );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NoInterpolation;
		if ( parent.IsValid() ) go.SetParent( parent, false );
		go.WorldPosition = (from + to) * 0.5f;
		go.WorldRotation = Rotation.LookAt( dir / len );

		var glow = CreateGlow( go, color * 2f, new Vector3( len, width, width ) );
		var fx = go.Components.Create<FadeEffect>();
		fx.Glow = glow.GetComponent<ModelRenderer>();
		fx.Color = color * 2f;
		fx.Duration = duration;
	}

	public static void Flash( Scene scene, Vector3 position, Color color, float size, float duration, float lightRadius )
	{
		var go = new GameObject( true, "Flash" );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NoInterpolation;
		go.WorldPosition = position;

		var glow = CreateGlow( go, color, size );
		var fx = go.Components.Create<FlashEffect>();
		fx.Glow = glow.GetComponent<ModelRenderer>();
		fx.Color = color;
		fx.Duration = duration;

		if ( lightRadius > 0f )
			fx.Light = CreateLight( go, color.WithAlpha( 1f ) * 0.5f, lightRadius );
	}
}

/// <summary>Grows a glow and fades it (and its light) out, then deletes itself.</summary>
public class FlashEffect : Component
{
	public ModelRenderer Glow;
	public PointLight Light;
	public Color Color;
	public float Duration = 0.2f;

	TimeSince _age;
	Vector3 _baseScale;
	Color _lightColor;

	protected override void OnStart()
	{
		_age = 0f;
		_baseScale = Glow.IsValid() ? Glow.GameObject.LocalScale : Vector3.One;
		if ( Light.IsValid() ) _lightColor = Light.LightColor;
	}

	protected override void OnUpdate()
	{
		float t = _age / MathF.Max( 0.01f, Duration );
		if ( t >= 1f ) { GameObject.Destroy(); return; }

		float fade = (1f - t) * (1f - t);
		if ( Glow.IsValid() )
		{
			Glow.GameObject.LocalScale = _baseScale * (0.5f + t * 0.7f);
			Glow.Tint = (Color * fade).WithAlpha( 1f );
		}
		if ( Light.IsValid() ) Light.LightColor = (_lightColor * fade).WithAlpha( 1f );
	}
}

/// <summary>Fades a glow out without growing it, then deletes itself (tracers).</summary>
public class FadeEffect : Component
{
	public ModelRenderer Glow;
	public Color Color;
	public float Duration = 0.1f;

	TimeSince _age;

	protected override void OnStart() => _age = 0f;

	protected override void OnUpdate()
	{
		float t = _age / MathF.Max( 0.01f, Duration );
		if ( t >= 1f ) { GameObject.Destroy(); return; }
		if ( Glow.IsValid() ) Glow.Tint = (Color * (1f - t)).WithAlpha( 1f );
	}
}
