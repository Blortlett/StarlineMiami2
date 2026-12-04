using System;
using System.Globalization;

namespace SpaceBox;

/// <summary>
/// One streamed piece of a big interior (a station's hub, a spoke, a dock, a chunk of a ring hall), written by
/// Tools/setup_station.py. Its visuals - models, lights, labels, wall and floor boxes - live in a separate prefab
/// (<see cref="Content"/>) that <see cref="SectionStreamer"/> clones in only while it's on (or near) this machine's screen.
/// This marker itself is always loaded and carries the section's walls and floors, baked as rectangles in interior space,
/// so walking, NPCs and line of sight work the same whether the section is drawn or not.
/// The content is never networked: every machine builds it from the same prefab.
/// </summary>
[Title( "Station Section" ), Category( "SpaceBox/Interior" ), Icon( "grid_view" )]
public class StationSection : Component, Component.ExecuteInEditor
{
	/// <summary>The section's visuals, cloned in when needed.</summary>
	[Property] public PrefabFile Content { get; set; }

	/// <summary>The ring hall this is a chunk of (e.g. "Ring NE"), or empty for the hub, spokes and docks.</summary>
	[Property] public string Hall { get; set; }

	/// <summary>Everything in the section lies inside this box (interior space, XY).</summary>
	[Property] public Vector2 BoundsMin { get; set; }
	[Property] public Vector2 BoundsMax { get; set; }

	/// <summary>Baked wall rectangles: "cx,cy,axisx,axisy,halfx,halfy" joined with ';'.</summary>
	[Property, Hide] public string BakedWalls { get; set; }

	/// <summary>Baked floor rectangles, same format.</summary>
	[Property, Hide] public string BakedFloors { get; set; }

	/// <summary>Show the content in the editor (not saved: it's rebuilt from the prefab).</summary>
	[Property] public bool PreviewInEditor { get; set; } = true;

	public bool IsLoaded => _content.IsValid();

	/// <summary>Host: a player is near enough that NPCs here should exist (see <see cref="SectionStreamer"/>).</summary>
	public bool IsActive { get; internal set; }

	/// <summary>Host: time since this section was last active.</summary>
	public RealTimeSince SinceActive { get; internal set; }

	/// <summary>When this machine's camera last wanted the content (see <see cref="SectionStreamer"/>).</summary>
	internal RealTimeSince SinceWanted;

	GameObject _content;
	List<ShipInterior.WallRect> _walls, _floors;

	public IReadOnlyList<ShipInterior.WallRect> Walls => _walls ??= Parse( BakedWalls );
	public IReadOnlyList<ShipInterior.WallRect> Floors => _floors ??= Parse( BakedFloors );

	public Vector2 Center => (BoundsMin + BoundsMax) * 0.5f;

	/// <summary>Distance from an interior-space point to the bounds (0 inside).</summary>
	public float DistanceTo( Vector2 p )
	{
		float dx = MathF.Max( 0f, MathF.Max( BoundsMin.x - p.x, p.x - BoundsMax.x ) );
		float dy = MathF.Max( 0f, MathF.Max( BoundsMin.y - p.y, p.y - BoundsMax.y ) );
		return MathF.Sqrt( dx * dx + dy * dy );
	}

	public bool Overlaps( Vector2 min, Vector2 max ) =>
		BoundsMin.x <= max.x && BoundsMax.x >= min.x && BoundsMin.y <= max.y && BoundsMax.y >= min.y;

	/// <summary>Clone the content in (no-op if it's already here).</summary>
	public void Load()
	{
		if ( IsLoaded || Content is null ) return;
		_content = GameObject.Clone( Content, GameObject.WorldTransform, GameObject, true, $"{GameObject.Name} Content" );
		if ( !_content.IsValid() ) return;
		_content.NetworkMode = NetworkMode.Never;
		_content.Flags |= GameObjectFlags.NotSaved;
		if ( Scene.IsEditor ) _content.Flags |= GameObjectFlags.Hidden;
		_content.LocalPosition = Vector3.Zero;
		_content.LocalRotation = Rotation.Identity;
		_content.LocalScale = Vector3.One;
		GetComponentInParent<ShipInterior>()?.AddGreyboxes( _content );
	}

	public void Unload()
	{
		if ( _content.IsValid() ) _content.Destroy();
		_content = null;
	}

	protected override void OnEnabled()
	{
		if ( Scene.IsEditor && PreviewInEditor ) Load();
	}

	protected override void OnDisabled() => Unload();

	protected override void OnValidate()
	{
		_walls = _floors = null;
		if ( Scene.IsEditor ) { Unload(); if ( PreviewInEditor && Active ) Load(); }
	}

	static List<ShipInterior.WallRect> Parse( string text )
	{
		var list = new List<ShipInterior.WallRect>();
		if ( string.IsNullOrEmpty( text ) ) return list;
		foreach ( var rect in text.Split( ';', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var f = rect.Split( ',' );
			if ( f.Length != 6 ) continue;
			float F( int i ) => float.Parse( f[i], CultureInfo.InvariantCulture );
			var ax = new Vector2( F( 2 ), F( 3 ) );
			list.Add( new ShipInterior.WallRect( new Vector2( F( 0 ), F( 1 ) ), ax, new Vector2( -ax.y, ax.x ), F( 4 ), F( 5 ) ) );
		}
		return list;
	}
}
