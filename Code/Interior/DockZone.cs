using System;

namespace SpaceBox;

/// <summary>
/// A ship dock inside a station: a rectangle (on the flight plane, in this object's own frame) that ships can fly into
/// and park in. Put it under the station's <see cref="ShipInterior"/>, with the dock's <see cref="Airlock"/> and an
/// <see cref="Entry"/> marker as children.
/// <list type="bullet">
/// <item>While your character is inside one (flying in, parked, or walking the dock), the station's hull is hidden for
/// your camera so you can see your ship and the dock (see <see cref="ShipInterior"/>).</item>
/// <item>Your ship's airlock, with its outer door inside a dock, walks you straight onto the dock at <see cref="Entry"/>
/// instead of a spacewalk; the dock's airlock walks you straight back aboard your home ship if it's parked here.</item>
/// </list>
/// </summary>
[Title( "Dock Zone" ), Category( "SpaceBox/Interior" ), Icon( "anchor" )]
public class DockZone : Component
{
	/// <summary>Full size on the flight plane (x = along this object's forward, y = across).</summary>
	[Property] public Vector2 Size { get; set; } = new( 2800f, 8400f );

	/// <summary>Where you stand after stepping off your ship (on the station's floor). Empty = the station's spawn point.</summary>
	[Property] public GameObject Entry { get; set; }

	/// <summary>Where a ship is parked for you (the middle pad): world position, on the flight plane. Empty = this zone's
	/// own position, a little out from the middle.</summary>
	[Property] public GameObject Parking { get; set; }

	public Vector3 ParkingPoint => Parking.IsValid() ? Parking.WorldPosition : WorldPosition;

	/// <summary>Distance between pad centres, across the dock (the station's pads are 2,500 wide with 300 gaps).</summary>
	[Property] public float PadSpacing { get; set; } = 2800f;

	/// <summary>How many pads side by side, centred on <see cref="Parking"/>.</summary>
	[Property] public int PadCount { get; set; } = 3;

	/// <summary>World centre of each pad (on the flight plane height of <see cref="ParkingPoint"/>), middle pad first.</summary>
	public IEnumerable<Vector3> PadPoints
	{
		get
		{
			var mid = WorldTransform.PointToLocal( ParkingPoint );
			int side = (PadCount - 1) / 2;
			yield return ParkingPoint;
			for ( int i = 1; i <= side; i++ )
			{
				yield return WorldTransform.PointToWorld( mid + new Vector3( 0, PadSpacing * i, 0 ) );
				yield return WorldTransform.PointToWorld( mid + new Vector3( 0, -PadSpacing * i, 0 ) );
			}
		}
	}

	/// <summary>Is a ship (any live, non-station ship) parked on or hovering over the pad at <paramref name="pad"/>?</summary>
	public bool PadTaken( Vector3 pad ) =>
		Scene.GetAllComponents<Ship>().Any( s => s.IsValid() && !s.IsStatic && !s.IsDead && Net.Distance2D( s.WorldPosition, pad ) < PadSpacing * 0.5f );

	/// <summary>A free pad on any dock of <paramref name="station"/>, nearest <paramref name="near"/> first; null if all are taken.</summary>
	public static (DockZone Dock, Vector3 Pad)? FreePad( Ship station, Vector3 near )
	{
		if ( !station.IsValid() ) return null;
		foreach ( var (dock, pad) in station.GetComponentsInChildren<DockZone>()
			.Where( d => d.Active )
			.SelectMany( d => d.PadPoints.Select( p => (d, p) ) )
			.OrderBy( x => Net.Distance2D( x.p, near ) ) )
			if ( !dock.PadTaken( pad ) ) return (dock, pad);
		return null;
	}

	/// <summary>"Dock 2" (the zone object's name without " Zone").</summary>
	public string DisplayName => GameObject.Name.EndsWith( " Zone" ) ? GameObject.Name[..^5] : GameObject.Name;

	/// <summary>The station this dock belongs to.</summary>
	public Ship Station => GetComponentInParent<Ship>();

	/// <summary>Is a world point (any height) over this dock?</summary>
	public bool Contains( Vector3 world )
	{
		var l = WorldTransform.PointToLocal( world );
		return MathF.Abs( l.x ) <= Size.x * 0.5f && MathF.Abs( l.y ) <= Size.y * 0.5f;
	}

	/// <summary>The dock (of any station) a world point is over, or null.</summary>
	public static DockZone Find( Scene scene, Vector3 world ) =>
		scene?.GetAllComponents<DockZone>().FirstOrDefault( d => d.Active && d.Contains( world ) );

	protected override void DrawGizmos()
	{
		Gizmo.Draw.Color = Color.Green.WithAlpha( 0.5f );
		Gizmo.Draw.LineBBox( new BBox( new Vector3( -Size.x * 0.5f, -Size.y * 0.5f, -50f ), new Vector3( Size.x * 0.5f, Size.y * 0.5f, 50f ) ) );
	}
}
