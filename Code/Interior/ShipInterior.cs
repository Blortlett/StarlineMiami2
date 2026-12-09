using System;

namespace SpaceBox;

/// <summary>
/// Makes a ship walkable. Put it on an "Interior" child of the ship (identity transform) and give it
/// <see cref="InteriorBox"/> children for walls and floor, a <see cref="Helm"/>, and a spawn point.
///
/// Why everything is in ship-local space and not physics: the ship moves on the physics tick and is
/// drawn interpolated between ticks. A physics trace tests where the ship *was* last tick, while the
/// character is drawn where the ship *appears* - at cruise speed those differ by ~50 units, enough to
/// walk through walls. Doing collision as 2D maths in the ship's own frame has no such gap, never
/// touches the ship's physics (mass, asteroid hits), and costs nothing.
/// </summary>
[Title( "Ship Interior" ), Category( "SpaceBox/Interior" ), Icon( "meeting_room" )]
public class ShipInterior : Component
{
	/// <summary>Where a character appears when spawning aboard. Forward = facing.</summary>
	[Property] public GameObject SpawnPoint { get; set; }

	/// <summary>Height (ship-local z) the character stands at.</summary>
	[Property] public float FloorHeight { get; set; } = -120f;

	/// <summary>
	/// Hidden for the local player while they're on foot aboard (top-down view into the ship).
	/// The whole hull until the model is split into body roof / rest; then just the roof.
	/// Empty = the ship's Visual.
	/// </summary>
	[Property] public List<GameObject> HideWhenInside { get; set; } = new();

	/// <summary>Draw the walls and floor as simple boxes (until real interior art exists).</summary>
	[Property] public bool ShowGreybox { get; set; } = true;
	[Property] public Color GreyboxWallColor { get; set; } = new Color( 0.35f, 0.4f, 0.48f );
	[Property] public Color GreyboxFloorColor { get; set; } = new Color( 0.16f, 0.18f, 0.22f );

	public Ship Ship => GetComponentInParent<Ship>();

	/// <summary>A wall as a 2D rectangle in ship-local space.</summary>
	public readonly struct WallRect
	{
		public readonly Vector2 Center, AxisX, AxisY;
		public readonly float HalfX, HalfY;
		public WallRect( Vector2 c, Vector2 ax, Vector2 ay, float hx, float hy ) { Center = c; AxisX = ax; AxisY = ay; HalfX = hx; HalfY = hy; }
	}

	public IReadOnlyList<WallRect> Walls => _walls;
	readonly List<WallRect> _walls = new();

	/// <summary>Walkable floor panels (same rectangle shape as walls; the boxes' own and every <see cref="StationSection"/>'s).</summary>
	public IReadOnlyList<WallRect> Floors => _floors;
	readonly List<WallRect> _floors = new();

	/// <summary>Streamed sections of this interior (stations), found on <see cref="Rebuild"/>.</summary>
	public IReadOnlyList<StationSection> Sections => _sections;
	readonly List<StationSection> _sections = new();

	// Walls bucketed on a grid, so walking and shots only test the walls near them (a station has thousands).
	const float CellSize = 400f;
	readonly Dictionary<long, List<int>> _grid = new();
	int[] _stamp = Array.Empty<int>();
	int _stampNo;
	readonly List<int> _near = new();

	/// <summary>Walls that move or come and go (elevator doors and gates), owned by children. Not rebuilt: each provider
	/// keeps its own list current, and walking and shots read it live.</summary>
	public interface IMovingWalls
	{
		IReadOnlyList<WallRect> MovingWalls { get; }
	}

	readonly List<IMovingWalls> _moving = new();

	/// <summary>The moving-wall providers of a kind (e.g. the <see cref="HorizontalElevator"/>s), without searching the tree.</summary>
	public IEnumerable<T> MovingWallsOf<T>() where T : class => _moving.OfType<T>();

	/// <summary>Tag on the hidden objects, unique per ship, so a camera can exclude exactly this ship's hull.</summary>
	public string HideTag => _hideTag ??= $"hidein{GameObject.Id.ToString( "N" )[..8]}";
	string _hideTag;
	bool _tagged;

	protected override void OnStart()
	{
		Rebuild();
		EnsureHideTags();
	}

	/// <summary>Tag the objects to hide. Safe to call any time (a character can arrive before our OnStart).</summary>
	void EnsureHideTags()
	{
		if ( _tagged ) return;
		var hide = HideWhenInside.Count > 0 ? HideWhenInside : new List<GameObject> { Ship?.Visual };
		foreach ( var go in hide )
			if ( go.IsValid() ) { go.Tags.Add( HideTag ); _tagged = true; }
	}

	bool _rebuild;

	/// <summary>Rebuild next frame (after placed/removed pieces have actually been created/destroyed).</summary>
	public void RequestRebuild() => _rebuild = true;

	protected override void OnUpdate()
	{
		if ( _rebuild ) { _rebuild = false; Rebuild(); }
		UpdateDockView();
	}

	List<DockZone> _docks;

	/// <summary>
	/// Interiors with <see cref="DockZone"/>s (stations): the hull is hidden for your camera while you're aboard on foot
	/// OR anywhere over one of the docks (flying in, sitting parked, on the dock floor), so you can see your ship under
	/// the station's roof. Interiors without docks keep the event-driven <see cref="SetLocalViewInside"/> calls.
	/// </summary>
	void UpdateDockView()
	{
		_docks ??= GetComponentsInChildren<DockZone>().ToList();
		if ( _docks.Count == 0 ) return;
		var ch = PlayerCharacter.Local;
		if ( !ch.IsValid() ) return;
		bool aboard = ch.Interior == this && ch.IsOnFoot && !ch.IsEva;
		bool overDock = false;
		var at = ch.WorldPosition;
		for ( int i = 0; i < _docks.Count && !overDock; i++ ) overDock = _docks[i].IsValid() && _docks[i].Contains( at );
		SetLocalViewInside( aboard || overDock );
	}

	/// <summary>Re-read wall boxes (call after moving or adding <see cref="InteriorBox"/>es at runtime).</summary>
	public void Rebuild()
	{
		_walls.Clear();
		_floors.Clear();
		_sections.Clear();
		_moving.Clear();
		var ship = Ship;
		if ( !ship.IsValid() ) { BuildGrid(); return; }
		_moving.AddRange( GetComponentsInChildren<IMovingWalls>() );
		Collect( GameObject );
		BuildGrid();
	}

	/// <summary>Walls and floors from the boxes under <paramref name="go"/>; a <see cref="StationSection"/> gives its baked
	/// rectangles instead, and its streamed content (if loaded) isn't searched.</summary>
	void Collect( GameObject go )
	{
		foreach ( var child in go.Children )
		{
			if ( !child.Active ) continue;
			if ( child.Components.Get<StationSection>() is StationSection section )
			{
				_sections.Add( section );
				_walls.AddRange( section.Walls );
				_floors.AddRange( section.Floors );
				continue;
			}
			if ( child.Components.Get<InteriorBox>() is InteriorBox box && box.Enabled )
			{
				var rel = ToShipLocal( box.GameObject );
				var size = box.Size * rel.Scale;
				var ax = new Vector2( rel.Rotation.Forward.x, rel.Rotation.Forward.y ).Normal;
				var rect = new WallRect( new Vector2( rel.Position.x, rel.Position.y ), ax, new Vector2( -ax.y, ax.x ), size.x * 0.5f, size.y * 0.5f );
				(box.Kind == InteriorBox.BoxKind.Wall ? _walls : _floors).Add( rect );
				AddGreybox( box );
			}
			Collect( child );
		}
	}

	/// <summary>Grey-box the boxes of newly streamed-in content (their walls are already known, baked into the section).</summary>
	public void AddGreyboxes( GameObject root )
	{
		foreach ( var box in root.GetComponentsInChildren<InteriorBox>() )
			AddGreybox( box );
	}

	void AddGreybox( InteriorBox box )
	{
		if ( ShowGreybox && box.DrawGreybox && !box.GameObject.Children.Any( c => c.Name == "Greybox" ) )
			CreateGreybox( box, box.GreyboxColor.a > 0f ? box.GreyboxColor
				: box.Kind == InteriorBox.BoxKind.Wall ? GreyboxWallColor : GreyboxFloorColor );
	}

	static long CellKey( int x, int y ) => ((long)x << 32) | (uint)y;
	static int Cell( float v ) => (int)MathF.Floor( v / CellSize );

	void BuildGrid()
	{
		_grid.Clear();
		if ( _stamp.Length < _walls.Count ) _stamp = new int[_walls.Count];
		for ( int i = 0; i < _walls.Count; i++ )
		{
			var w = _walls[i];
			// The rectangle's XY extent.
			float ex = MathF.Abs( w.AxisX.x ) * w.HalfX + MathF.Abs( w.AxisY.x ) * w.HalfY;
			float ey = MathF.Abs( w.AxisX.y ) * w.HalfX + MathF.Abs( w.AxisY.y ) * w.HalfY;
			for ( int cx = Cell( w.Center.x - ex ); cx <= Cell( w.Center.x + ex ); cx++ )
				for ( int cy = Cell( w.Center.y - ey ); cy <= Cell( w.Center.y + ey ); cy++ )
				{
					var key = CellKey( cx, cy );
					if ( !_grid.TryGetValue( key, out var list ) ) _grid[key] = list = new List<int>();
					list.Add( i );
				}
		}
	}

	/// <summary>Indices of the walls whose cells overlap a box (each once), into <see cref="_near"/>.</summary>
	void Query( Vector2 min, Vector2 max )
	{
		_near.Clear();
		if ( ++_stampNo == int.MaxValue ) { Array.Clear( _stamp ); _stampNo = 1; }
		int x0 = Cell( min.x ), x1 = Cell( max.x ), y0 = Cell( min.y ), y1 = Cell( max.y );
		if ( (long)(x1 - x0 + 1) * (y1 - y0 + 1) > _grid.Count )
		{
			// Bigger than the whole grid: just take everything.
			for ( int i = 0; i < _walls.Count; i++ ) _near.Add( i );
			return;
		}
		for ( int cx = x0; cx <= x1; cx++ )
			for ( int cy = y0; cy <= y1; cy++ )
				if ( _grid.TryGetValue( CellKey( cx, cy ), out var list ) )
					foreach ( var i in list )
						if ( _stamp[i] != _stampNo ) { _stamp[i] = _stampNo; _near.Add( i ); }
		_near.Sort();    // wall order, like testing every wall: a point wedged in a corner resolves the same way
	}

	/// <summary>Is the local camera looking in (this interior's hull hidden for it)?</summary>
	public bool LocalViewInside => Scene.Camera.IsValid() && _tagged && Scene.Camera.RenderExcludeTags.Has( HideTag );

	/// <summary>A child object's transform relative to the ship root (composed from local transforms, so it's exact).</summary>
	public Transform ToShipLocal( GameObject go )
	{
		var root = Ship?.GameObject;
		var t = go.LocalTransform;
		for ( var p = go.Parent; p.IsValid() && p != root; p = p.Parent )
			t = p.LocalTransform.ToWorld( t );
		return t;
	}

	/// <summary>
	/// Push a circle (ship-local XY) out of every wall it overlaps. Several passes so corners resolve.
	/// Returns the corrected position.
	/// </summary>
	public Vector2 ResolveCircle( Vector2 p, float radius )
	{
		// Each pass usually moves the point by under a radius, so one query covers all four; a point deep inside a big
		// wall can be thrown further, and then the walls round where it landed are fetched again.
		float r = radius * 6f + 50f;
		var queried = p;
		Query( p - new Vector2( r ), p + new Vector2( r ) );
		for ( int pass = 0; pass < 4; pass++ )
		{
			if ( (p - queried).Length > r - radius * 2f ) { queried = p; Query( p - new Vector2( r ), p + new Vector2( r ) ); }
			bool moved = false;
			foreach ( var i in _near ) { var w = _walls[i]; moved |= PushOut( ref p, w, radius ); }
			foreach ( var m in _moving )
				if ( m is Component c && c.IsValid() && c.Active )
					{ var mw = m.MovingWalls; for ( int k = 0; k < mw.Count; k++ ) moved |= PushOut( ref p, mw[k], radius ); }   // (indexed: no boxed enumerator)
			if ( !moved ) break;
		}
		return p;
	}

	/// <summary>
	/// <see cref="ResolveCircle(Vector2, float)"/> for a character: also keeps <paramref name="who"/> out of the doorways of
	/// locked houses it isn't let into (<see cref="HouseLocks"/>).
	/// </summary>
	public Vector2 ResolveCircle( Vector2 p, float radius, CharacterBase who )
	{
		p = ResolveCircle( p, radius );
		if ( who is null || HouseLocks.Of( Scene ) is not HouseLocks locks ) return p;
		if ( locks.PushOutOfGates( this, who, ref p, radius ) ) p = ResolveCircle( p, radius );
		return p;
	}

	internal static bool PushOut( ref Vector2 p, in WallRect w, float radius )
	{
		var d = p - w.Center;
		float lx = Vector2.Dot( d, w.AxisX ), ly = Vector2.Dot( d, w.AxisY );
		float cx = Math.Clamp( lx, -w.HalfX, w.HalfX ), cy = Math.Clamp( ly, -w.HalfY, w.HalfY );
		float ox = lx - cx, oy = ly - cy;
		float distSq = ox * ox + oy * oy;

		if ( distSq > 0.0001f )
		{
			if ( distSq >= radius * radius ) return false;
			float dist = MathF.Sqrt( distSq );
			float push = radius - dist;
			p += (w.AxisX * ox + w.AxisY * oy) / dist * push;
		}
		else
		{
			// Centre is inside the box: leave by the nearest face.
			float px = w.HalfX - MathF.Abs( lx ), py = w.HalfY - MathF.Abs( ly );
			if ( px < py ) p += w.AxisX * (MathF.Sign( lx == 0 ? 1 : lx ) * (px + radius));
			else p += w.AxisY * (MathF.Sign( ly == 0 ? 1 : ly ) * (py + radius));
		}
		return true;
	}

	/// <summary>Where a segment stops against the walls: <see cref="Hit"/>, the stopping point <see cref="End"/>
	/// (ship-local XY) and how far along it got (0..1).</summary>
	public readonly record struct SegmentClip( bool Hit, Vector2 End, float Fraction );

	/// <summary>
	/// Clip a segment (ship-local XY) against every wall rectangle: where does it first enter a wall?
	/// Used for hand-weapon line of sight inside the ship (walls aren't colliders, see the class summary).
	/// A start point already inside a wall is ignored for that wall (a shooter pressed against it can still fire away).
	/// </summary>
	public SegmentClip ClipSegment( Vector2 from, Vector2 to )
	{
		var d = to - from;
		float best = 1f;
		Query( Vector2.Min( from, to ), Vector2.Max( from, to ) );
		foreach ( var i in _near ) Clip( from, d, _walls[i], ref best );
		foreach ( var m in _moving )
			if ( m is Component c && c.IsValid() && c.Active )
				{ var mw = m.MovingWalls; for ( int k = 0; k < mw.Count; k++ ) Clip( from, d, mw[k], ref best ); }
		return new SegmentClip( best < 1f, from + d * best, best );
	}

	static void Clip( Vector2 from, Vector2 d, in WallRect w, ref float best ) => ClipRect( from, d, w, ref best );

	/// <summary>Segment from + d·t (t 0..1) against one box: lowers <paramref name="best"/> to where it enters; true if it did.
	/// A start point inside the box doesn't count.</summary>
	internal static bool ClipRect( Vector2 from, Vector2 d, in WallRect w, ref float best )
	{
		// Into the box's own frame, then a slab test on each axis.
		var o = from - w.Center;
		float ox = Vector2.Dot( o, w.AxisX ), oy = Vector2.Dot( o, w.AxisY );
		if ( MathF.Abs( ox ) <= w.HalfX && MathF.Abs( oy ) <= w.HalfY ) return false;
		float dx = Vector2.Dot( d, w.AxisX ), dy = Vector2.Dot( d, w.AxisY );
		float tMin = 0f, tMax = 1f;
		if ( !Slab( ox, dx, w.HalfX, ref tMin, ref tMax ) || !Slab( oy, dy, w.HalfY, ref tMin, ref tMax ) ) return false;
		if ( tMin >= best ) return false;
		best = tMin;
		return true;
	}

	/// <summary>
	/// <see cref="ClipSegment(Vector2, Vector2)"/> for shots and sight lines: walls, and also the closed doors of houses
	/// (<see cref="HouseLocks.ClipClosedDoors"/>). Walking uses the plain one: doors open for whoever walks up.
	/// </summary>
	public SegmentClip ClipShot( Vector2 from, Vector2 to )
	{
		var clip = ClipSegment( from, to );
		float best = clip.Fraction;
		if ( HouseLocks.Of( Scene ) is HouseLocks locks && locks.ClipClosedDoors( this, from, to, ref best ) )
			return new SegmentClip( true, from + (to - from) * best, best );
		return clip;
	}

	/// <summary>Ship-local 3D points (z ignored).</summary>
	public SegmentClip ClipSegment( Vector3 from, Vector3 to ) => ClipSegment( new Vector2( from.x, from.y ), new Vector2( to.x, to.y ) );

	static bool Slab( float o, float d, float half, ref float tMin, ref float tMax )
	{
		if ( MathF.Abs( d ) < 1e-6f ) return MathF.Abs( o ) <= half;
		float t1 = (-half - o) / d, t2 = (half - o) / d;
		if ( t1 > t2 ) (t1, t2) = (t2, t1);
		tMin = MathF.Max( tMin, t1 );
		tMax = MathF.Min( tMax, t2 );
		return tMin <= tMax;
	}

	/// <summary>Show/hide this ship's hull for the local camera (local only - other players still see it).</summary>
	public void SetLocalViewInside( bool inside )
	{
		var cam = Scene.Camera;
		if ( !cam.IsValid() ) return;
		EnsureHideTags();
		bool has = cam.RenderExcludeTags.Has( HideTag );
		if ( inside && !has ) cam.RenderExcludeTags.Add( HideTag );
		else if ( !inside && has ) cam.RenderExcludeTags.Remove( HideTag );
	}

	void CreateGreybox( InteriorBox box, Color color )
	{
		var go = new GameObject( box.GameObject, true, "Greybox" );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
		go.LocalScale = box.Size / 50f; // models/dev/box.vmdl is 50 units

		var r = go.Components.Create<ModelRenderer>();
		r.Model = Model.Load( "models/dev/box.vmdl" );
		r.Tint = color;
	}
}
