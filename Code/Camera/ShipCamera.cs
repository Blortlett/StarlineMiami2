using System;

namespace SpaceBox;

/// <summary>
/// Straight top-down camera that never rotates. Keeps the local player's ship near the centre and
/// leans toward the mouse so you can see further in the direction you're looking.
/// Screen-up is world +X. Mouse wheel zooms.
/// </summary>
[Title( "Ship Camera" ), Category( "SpaceBox" ), Icon( "videocam" )]
public class ShipCamera : Component
{
	/// <summary>Ship to follow. Empty = the local player's ship.</summary>
	[Property] public Ship Target { get; set; }

	[Property, Group( "Height" )] public float Height { get; set; } = 2600f;
	[Property, Group( "Height" )] public float MinHeight { get; set; } = 1200f;
	[Property, Group( "Height" )] public float MaxHeight { get; set; } = 6000f;
	[Property, Group( "Height" )] public float ZoomStep { get; set; } = 0.12f;

	/// <summary>Fraction of the camera height the view can shift toward the mouse at the screen edge.</summary>
	[Property, Group( "Look Ahead" ), Range( 0, 1 )] public float MouseLookAhead { get; set; } = 0.2f;
	[Property, Group( "Look Ahead" )] public float LookSmoothing { get; set; } = 5f;

	/// <summary>Taller ships want the camera further out - multiplies height by the ship's size.</summary>
	[Property, Group( "Height" )] public bool ScaleWithShipSize { get; set; } = true;

	float _zoom = 1f;
	float _sizeScale = 1f;
	Vector3 _offset;

	protected override void OnUpdate()
	{
		var target = Target.IsValid() ? Target : PlayerPilot.Local?.Ship;
		if ( !target.IsValid() ) return;

		float dt = Time.Delta;

		if ( Input.MouseWheel.y != 0f )
			_zoom = (_zoom * (1f - Input.MouseWheel.y * ZoomStep)).Clamp( MinHeight / Height, MaxHeight / Height );

		// Bigger ships get a bit more room. Based on the collider length, ~200 units for a fighter.
		if ( ScaleWithShipSize )
		{
			var box = target.GetComponent<BoxCollider>();
			float size = box.IsValid() ? box.Scale.x : 200f;
			float wanted = (size / 200f).Clamp( 0.8f, 2.5f );
			wanted = MathF.Pow( wanted, 0.5f );
			_sizeScale = _sizeScale.LerpTo( wanted, 1f - MathF.Exp( -3f * dt ) );
		}

		float height = Height * _zoom * _sizeScale;

		// Mouse position relative to screen centre, -1..1 on the short axis (so it's not stretched on wide screens).
		var centre = Screen.Size * 0.5f;
		var m = (Mouse.Position - centre) / MathF.Max( 1f, MathF.Min( centre.x, centre.y ) );
		m = new Vector2( m.x.Clamp( -1.6f, 1.6f ), m.y.Clamp( -1f, 1f ) );

		// Screen right = world -Y, screen down = world -X (camera looks down with +X as screen-up).
		var wantedOffset = new Vector3( -m.y, -m.x, 0 ) * (height * MouseLookAhead);
		_offset = Vector3.Lerp( _offset, wantedOffset, 1f - MathF.Exp( -LookSmoothing * dt ) );

		WorldPosition = target.WorldPosition.WithZ( target.WorldPosition.z + height ) + _offset;
		WorldRotation = Rotation.From( 90f, 0f, 0f );
	}
}
