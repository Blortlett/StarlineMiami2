using System;

namespace SpaceBox;

/// <summary>
/// Draws a station's floor plan (every baked wall and floor rectangle of its <see cref="ShipInterior"/>) into a bitmap in
/// the blue hologram style, for <see cref="StationMap"/>. The map's orientation matches the on-foot camera: ship-local +X
/// is up the screen and +Y is left.
/// </summary>
public static class StationMapArt
{
	enum Kind { Floor, Prop, Wall }

	readonly record struct Shape( Vector2 A, Vector2 B, Vector2 C, Vector2 D, Vector2 Min, Vector2 Max, Kind Kind );

	static ShipInterior _of;
	static List<Shape> _shapes;

	static readonly Color FloorColor = new( 0.035f, 0.11f, 0.22f, 0.92f );
	static readonly Color PropColor = new( 0.31f, 0.76f, 1f, 0.3f );
	static readonly Color GlowColor = new( 0.31f, 0.76f, 1f, 0.13f );
	static readonly Color WallFill = new( 0.31f, 0.76f, 1f, 0.62f );
	static readonly Color WallEdge = new( 0.66f, 0.9f, 1f, 0.95f );

	/// <summary>Walls smaller than this both ways are furniture and props (drawn faint).</summary>
	const float PropHalf = 60f;

	static List<Shape> ShapesOf( ShipInterior si )
	{
		if ( _of == si && _shapes is not null ) return _shapes;
		_of = si;
		_shapes = new List<Shape>( si.Floors.Count + si.Walls.Count );
		foreach ( var f in si.Floors ) _shapes.Add( Make( f, Kind.Floor ) );
		foreach ( var w in si.Walls ) _shapes.Add( Make( w, w.HalfX < PropHalf && w.HalfY < PropHalf ? Kind.Prop : Kind.Wall ) );
		return _shapes;
	}

	static Shape Make( in ShipInterior.WallRect r, Kind kind )
	{
		var x = r.AxisX * r.HalfX;
		var y = r.AxisY * r.HalfY;
		Vector2 a = r.Center - x - y, b = r.Center + x - y, c = r.Center + x + y, d = r.Center - x + y;
		return new Shape( a, b, c, d, Vector2.Min( Vector2.Min( a, b ), Vector2.Min( c, d ) ), Vector2.Max( Vector2.Max( a, b ), Vector2.Max( c, d ) ), kind );
	}

	/// <summary>Forget the cached shapes (the station was rebuilt).</summary>
	public static void Invalidate() => _shapes = null;

	/// <summary>Everything the plan covers (ship-local XY).</summary>
	public static (Vector2 Min, Vector2 Max) Bounds( ShipInterior si )
	{
		var shapes = ShapesOf( si );
		if ( shapes.Count == 0 ) return (Vector2.Zero, Vector2.Zero);
		var min = new Vector2( float.MaxValue );
		var max = new Vector2( float.MinValue );
		foreach ( var s in shapes ) { min = Vector2.Min( min, s.Min ); max = Vector2.Max( max, s.Max ); }
		return (min, max);
	}

	/// <summary>Ship-local point -> pixel in a <paramref name="size"/> bitmap centred on <paramref name="center"/>.</summary>
	public static Vector2 ToPixel( Vector2 local, Vector2 center, float zoom, Vector2 size ) =>
		size * 0.5f + new Vector2( -(local.y - center.y), -(local.x - center.x) ) * zoom;

	/// <summary>Draw the plan into <paramref name="bmp"/>, centred on <paramref name="center"/> (ship-local) at
	/// <paramref name="zoom"/> pixels per unit. Shapes outside the bitmap are skipped.</summary>
	public static void Draw( Bitmap bmp, ShipInterior si, Vector2 center, float zoom )
	{
		var size = bmp.Size;
		bmp.Clear( Color.Transparent );
		bmp.SetAntialias( true );
		if ( !si.IsValid() ) return;

		// The bitmap in ship-local space (x runs down the screen, y across it).
		var half = new Vector2( size.y, size.x ) * 0.5f / zoom;
		var viewMin = center - half - 200f;
		var viewMax = center + half + 200f;

		var shapes = ShapesOf( si );
		var pts = new Vector2[4];
		void Poly( in Shape s )
		{
			pts[0] = ToPixel( s.A, center, zoom, size );
			pts[1] = ToPixel( s.B, center, zoom, size );
			pts[2] = ToPixel( s.C, center, zoom, size );
			pts[3] = ToPixel( s.D, center, zoom, size );
			bmp.DrawPolygon( pts );
		}
		bool Visible( in Shape s ) => s.Max.x >= viewMin.x && s.Min.x <= viewMax.x && s.Max.y >= viewMin.y && s.Min.y <= viewMax.y;

		// Floors: one opaque-ish tone, so overlapping panels don't stack up.
		bmp.SetPen( Color.Transparent, 0f );
		bmp.SetFill( FloorColor );
		foreach ( var s in shapes ) if ( s.Kind == Kind.Floor && Visible( s ) ) Poly( s );

		// Furniture and props: faint.
		bmp.SetFill( PropColor );
		foreach ( var s in shapes ) if ( s.Kind == Kind.Prop && Visible( s ) ) Poly( s );

		// Walls: a soft wide stroke for the glow, then the slab with a bright edge.
		bmp.SetFill( Color.Transparent );
		bmp.SetPen( GlowColor, Math.Clamp( 40f * zoom, 4f, 14f ) );
		foreach ( var s in shapes ) if ( s.Kind == Kind.Wall && Visible( s ) ) Poly( s );

		bmp.SetFill( WallFill );
		bmp.SetPen( WallEdge, 1f );
		foreach ( var s in shapes ) if ( s.Kind == Kind.Wall && Visible( s ) ) Poly( s );
	}
}

/// <summary>The map viewport of <see cref="StationMap"/>: takes the wheel and mouse buttons over the plan (the wheel isn't
/// passed up to parent panels) and hands them to the map.</summary>
public class StationMapView : Sandbox.UI.Panel
{
	public Action<Vector2> Wheel;
	public Action<Sandbox.UI.MousePanelEvent> Down, Up;

	public override void OnMouseWheel( Vector2 value ) => Wheel?.Invoke( value );

	protected override void OnMouseDown( Sandbox.UI.MousePanelEvent e )
	{
		base.OnMouseDown( e );
		Down?.Invoke( e );
	}

	protected override void OnMouseUp( Sandbox.UI.MousePanelEvent e )
	{
		base.OnMouseUp( e );
		Up?.Invoke( e );
	}
}
