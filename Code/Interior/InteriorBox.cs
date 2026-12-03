namespace SpaceBox;

/// <summary>
/// A box that's part of a ship's walkable interior: a wall the character can't walk through, or a
/// floor panel. Deliberately NOT a collider - interiors live entirely in the ship's local space and
/// never touch the ship's physics (see <see cref="ShipInterior"/> for why).
/// Place it as a child of the ship's interior, size it, and rotate only around Z (yaw).
/// </summary>
[Title( "Interior Box" ), Category( "SpaceBox/Interior" ), Icon( "check_box_outline_blank" )]
public class InteriorBox : Component
{
	public enum BoxKind
	{
		/// <summary>Blocks the character.</summary>
		Wall,
		/// <summary>Walkable floor panel (only drawn; doesn't block).</summary>
		Floor,
	}

	[Property] public BoxKind Kind { get; set; } = BoxKind.Wall;

	/// <summary>Full size in local units (x = length, y = width, z = height).</summary>
	[Property] public Vector3 Size { get; set; } = new( 100f, 16f, 120f );

	/// <summary>Draw it as a grey-box when the interior has ShowGreybox on. Off for placed pieces (they have their own visuals).</summary>
	[Property] public bool DrawGreybox { get; set; } = true;

	/// <summary>Grey-box colour for this box. Fully transparent (the default) = the interior's wall/floor colour.
	/// Lets a big interior colour-code its zones (a station's rooms) before real art exists.</summary>
	[Property] public Color GreyboxColor { get; set; } = Color.Transparent;

	protected override void DrawGizmos()
	{
		Gizmo.Draw.Color = Kind == BoxKind.Wall ? Color.Orange : Color.Cyan.WithAlpha( 0.5f );
		Gizmo.Draw.LineBBox( new BBox( -Size * 0.5f, Size * 0.5f ) );
	}
}
