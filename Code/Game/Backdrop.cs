namespace SpaceBox;

/// <summary>
/// A big textured plane far below the flight plane - our "skybox", since the camera only ever looks down.
/// It follows the camera, lagging slightly behind by <see cref="Parallax"/> so it reads as very, very far away.
/// </summary>
[Title( "Backdrop" ), Category( "SpaceBox" ), Icon( "wallpaper" )]
public class Backdrop : Component
{
	/// <summary>World height of the plane.</summary>
	[Property] public float Depth { get; set; } = -52500f;

	/// <summary>1 = locked to the camera (infinitely far). Lower = moves more as you fly.</summary>
	[Property, Range( 0.8f, 1f )] public float Parallax { get; set; } = 0.97f;

	/// <summary>How far (world units) the backdrop may slide before it stops, so you never see its edge.</summary>
	[Property] public float MaxSlide { get; set; } = 15750f;

	Vector3 _origin;
	bool _hasOrigin;

	protected override void OnPreRender()
	{
		var cam = Scene.Camera;
		if ( !cam.IsValid() ) return;

		var camXY = cam.WorldPosition.WithZ( 0 );
		if ( !_hasOrigin ) { _origin = camXY; _hasOrigin = true; }

		// Moves at Parallax * camera speed, so it slides back (1 - Parallax) of the distance flown.
		var slide = (camXY - _origin) * (1f - Parallax);
		if ( slide.Length > MaxSlide ) slide = slide.Normal * MaxSlide;

		WorldPosition = (camXY - slide).WithZ( Depth );
	}
}
