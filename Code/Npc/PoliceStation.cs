namespace SpaceBox;

/// <summary>
/// Marks a station the police look after: the centre of their patrol and how far they can see crimes.
/// Put it on the station's root.
/// </summary>
[Title( "Police Station" ), Category( "SpaceBox/NPC" ), Icon( "local_police" )]
public class PoliceStation : Component
{
	/// <summary>Police circle the station at about this distance.</summary>
	[Property] public float PatrolRadius { get; set; } = 6000f;

	/// <summary>Crimes within this distance of the station are seen by the police (Wanted, later).</summary>
	[Property] public float PoliceRange { get; set; } = 15000f;

	/// <summary>The nearest police station to a point, or null.</summary>
	public static PoliceStation Nearest( Scene scene, Vector3 point ) =>
		scene.GetAllComponents<PoliceStation>()
			.OrderBy( s => s.WorldPosition.WithZ( 0 ).Distance( point.WithZ( 0 ) ) )
			.FirstOrDefault();

	public bool InRange( Vector3 point ) => WorldPosition.WithZ( 0 ).Distance( point.WithZ( 0 ) ) <= PoliceRange;

	protected override void DrawGizmos()
	{
		Gizmo.Draw.Color = Color.Cyan.WithAlpha( 0.4f );
		Gizmo.Draw.LineCircle( Vector3.Zero, Vector3.Up, PatrolRadius );
		Gizmo.Draw.Color = Color.Red.WithAlpha( 0.25f );
		Gizmo.Draw.LineCircle( Vector3.Zero, Vector3.Up, PoliceRange );
	}
}
