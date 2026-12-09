using System;

namespace SpaceBox;

/// <summary>
/// Infinite parallax particles under the flight plane: distant stars, or near "space dust".
/// A fixed pool of points is scattered around the camera at random depths; any that drift out of view
/// wrap to the opposite side, so there are always points to see whizzing past wherever you fly.
/// Points closer to the flight plane move faster across the screen, which is what sells speed.
///
/// Purely cosmetic and local to each client - nothing is networked.
/// Use two of these: a dim, close "dust" layer and a far, bright "stars" layer.
/// </summary>
[Title( "Starfield" ), Category( "SpaceBox" ), Icon( "auto_awesome" )]
public class Starfield : Component
{
	[Property] public Model Model { get; set; }
	[Property] public Material Material { get; set; }

	[Property] public int Count { get; set; } = 500;

	/// <summary>World height range (the flight plane is z = 0, so use negatives).</summary>
	[Property] public RangedFloat Depth { get; set; } = new( -31500f, -7875f );

	/// <summary>World diameter of each point.</summary>
	[Property] public RangedFloat Size { get; set; } = new( 26f, 79f );

	/// <summary>Points get colours between these two.</summary>
	[Property] public Color ColorA { get; set; } = new Color( 0.7f, 0.8f, 1f );
	[Property] public Color ColorB { get; set; } = new Color( 1f, 0.85f, 0.7f );
	[Property] public float Brightness { get; set; } = 3f;

	/// <summary>Half-width of the wrap area as a fraction of each point's distance to the camera. Raise if points pop in at the screen edge.</summary>
	[Property] public float CoverageScale { get; set; } = 0.9f;

	[Property] public int Seed { get; set; } = 7;

	/// <summary>Draw each point as a 20-triangle icosphere made at runtime instead of <see cref="Model"/>. The points are a few
	/// pixels across, and the dev sphere is 8,064 triangles: two layers of it were two thirds of every frame's triangles.</summary>
	[Property] public bool LowPoly { get; set; } = true;

	struct Point
	{
		public GameObject Go;
		public Vector2 Offset; // position relative to the area it wraps in, -1..1
		public float Z;
		public float Scale;
	}

	/// <summary>Camera speed (units/s) above which points stretch into streaks (a jump; normal flight stays below it).</summary>
	[Property, Group( "Streaks" )] public float StreakSpeed { get; set; } = 6000f;

	/// <summary>Longest streak, as a multiple of a point's size.</summary>
	[Property, Group( "Streaks" )] public float MaxStreak { get; set; } = 40f;

	Vector2 _lastCam;
	bool _haveCam;
	float _streak = 1f;
	float _streakYaw;

	readonly List<Point> _points = new();
	bool _placed, _wasStreaking;
	Vector3 _placedAt;
	Vector2 _anchor;
	bool _anchored;

	protected override void OnStart()
	{
		if ( Model is null ) return;

		var rng = new Random( Seed );
		var model = LowPoly ? Icosphere( Material ) : Model;
		float modelSize = LowPoly ? 1f : MathF.Max( 1f, Model.Bounds.Size.x );

		for ( int i = 0; i < Count; i++ )
		{
			var go = new GameObject( GameObject, true, "point" );
			go.NetworkMode = NetworkMode.Never;
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;

			float size = rng.Float( Size.Min, Size.Max );
			go.WorldScale = size / modelSize;
			float scale = size / modelSize;

			var r = go.Components.Create<ModelRenderer>();
			r.Model = model;
			if ( Material is not null ) r.MaterialOverride = Material;
			r.RenderType = ModelRenderer.ShadowRenderType.Off;
			r.Tint = (Color.Lerp( ColorA, ColorB, rng.Float() ) * (Brightness * rng.Float( 0.4f, 1f ))).WithAlpha( 1f );

			_points.Add( new Point
			{
				Go = go,
				Offset = new Vector2( rng.Float( -1f, 1f ), rng.Float( -1f, 1f ) ),
				Z = rng.Float( Depth.Min, Depth.Max ),
				Scale = scale,
			} );
		}
	}

	protected override void OnDestroy()
	{
		foreach ( var p in _points )
			p.Go?.Destroy();
		_points.Clear();
	}

	protected override void OnPreRender()
	{
		var cam = Scene.Camera;
		if ( !cam.IsValid() || _points.Count == 0 ) return;

		var camPos = cam.WorldPosition;
		var camXY = new Vector2( camPos.x, camPos.y );

		// The anchor is a fixed world origin; points live at anchor + offset * extent, wrapped around the camera.
		if ( !_anchored ) { _anchor = camXY; _anchored = true; }

		// Streaks: stretch every point along the camera's motion when it moves at jump speeds.
		var vel = _haveCam && Time.Delta > 0f ? (camXY - _lastCam) / Time.Delta : Vector2.Zero;
		_lastCam = camXY; _haveCam = true;
		float speed = vel.Length;
		if ( speed > 300000f ) speed = 0f;   // a teleport, not a flight
		float want = speed > StreakSpeed ? MathF.Min( MaxStreak, speed / StreakSpeed ) : 1f;
		_streak += (want - _streak) * (1f - MathF.Exp( -5f * Time.Delta ));
		if ( speed > StreakSpeed ) _streakYaw = MathF.Atan2( vel.y, vel.x ).RadianToDegree();
		bool streaking = _streak > 1.01f;
		var streakRot = Rotation.FromYaw( _streakYaw );

		// Nothing moved since the last placement (standing about, a parked camera): the points are where they should be.
		if ( _placed && camPos == _placedAt && !streaking && !_wasStreaking ) return;
		_placed = true;
		_placedAt = camPos;
		_wasStreaking = streaking;

		for ( int i = 0; i < _points.Count; i++ )
		{
			var p = _points[i];
			if ( !p.Go.IsValid() ) continue;

			float extent = MathF.Max( 100f, (camPos.z - p.Z) * CoverageScale );
			var area = extent * 2f;

			// World XY of this point, then wrap it into [cam - extent, cam + extent).
			var world = _anchor + p.Offset * extent;
			world.x = Wrap( world.x - camXY.x + extent, area ) + camXY.x - extent;
			world.y = Wrap( world.y - camXY.y + extent, area ) + camXY.y - extent;

			p.Go.WorldPosition = new Vector3( world.x, world.y, p.Z );
			if ( p.Scale > 0f && (streaking || p.Go.WorldScale.x != p.Scale) )   // 0: made before a hot reload
			{
				p.Go.WorldRotation = streakRot;
				p.Go.WorldScale = new Vector3( p.Scale * _streak, p.Scale, p.Scale );
			}
		}
	}

	static readonly Dictionary<Material, Model> _icospheres = new();

	/// <summary>A unit-diameter icosahedron (12 vertices, 20 triangles, smooth normals) in <paramref name="material"/>, shared.</summary>
	static Model Icosphere( Material material )
	{
		var key = material ?? Material.Load( "materials/default.vmat" );
		if ( _icospheres.TryGetValue( key, out var cached ) && cached is not null ) return cached;

		float t = (1f + MathF.Sqrt( 5f )) / 2f;
		Vector3[] pts =
		{
			new( -1, t, 0 ), new( 1, t, 0 ), new( -1, -t, 0 ), new( 1, -t, 0 ),
			new( 0, -1, t ), new( 0, 1, t ), new( 0, -1, -t ), new( 0, 1, -t ),
			new( t, 0, -1 ), new( t, 0, 1 ), new( -t, 0, -1 ), new( -t, 0, 1 ),
		};
		int[] idx =
		{
			0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
			1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
			3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
			4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
		};
		var verts = new List<SimpleVertex>( pts.Length );
		foreach ( var p in pts )
		{
			var n = p.Normal;
			var tangent = Vector3.Cross( n, MathF.Abs( n.z ) < 0.9f ? Vector3.Up : Vector3.Forward ).Normal;
			verts.Add( new SimpleVertex( n * 0.5f, n, tangent, Vector2.Zero ) );
		}
		var mesh = new Mesh( key );
		mesh.CreateVertexBuffer( verts.Count, SimpleVertex.Layout, verts );
		mesh.CreateIndexBuffer( idx.Length, idx.ToList() );
		mesh.Bounds = BBox.FromPositionAndSize( Vector3.Zero, 1f );
		return _icospheres[key] = Model.Builder.AddMesh( mesh ).Create();
	}

	static float Wrap( float v, float size )
	{
		v %= size;
		return v < 0f ? v + size : v;
	}
}
