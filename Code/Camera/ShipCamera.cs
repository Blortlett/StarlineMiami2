using System;

namespace SpaceBox;

/// <summary>
/// Straight top-down camera with two modes:
///  - Flying: never rotates (screen-up = world +X), keeps the ship near the centre and leans toward the mouse.
///  - On foot (the local <see cref="PlayerCharacter"/> is walking): much closer, centred on the character,
///    and turns with the ship so the interior always looks upright.
/// Switching blends height, position and rotation. Mouse wheel zooms (separately per mode).
/// </summary>
[Title( "Ship Camera" ), Category( "SpaceBox" ), Icon( "videocam" )]
public class ShipCamera : Component
{
	/// <summary>Ship to follow. Empty = the local player's current ship.</summary>
	[Property] public Ship Target { get; set; }

	[Property, Group( "Flying" )] public float Height { get; set; } = 6825f;
	[Property, Group( "Flying" )] public float MinHeight { get; set; } = 3150f;
	[Property, Group( "Flying" )] public float MaxHeight { get; set; } = 15750f;
	/// <summary>Bigger ships get the camera further out.</summary>
	[Property, Group( "Flying" )] public bool ScaleWithShipSize { get; set; } = true;

	[Property, Group( "On Foot" )] public float FootHeight { get; set; } = 1400f;
	[Property, Group( "On Foot" )] public float FootMinHeight { get; set; } = 900f;
	[Property, Group( "On Foot" )] public float FootMaxHeight { get; set; } = 3200f;
	[Property, Group( "On Foot" ), Range( 0, 1 )] public float FootLookAhead { get; set; } = 0.12f;

	/// <summary>Spacewalk: world-aligned, high enough to keep the ship in view at full tether.</summary>
	[Property, Group( "Spacewalk" )] public float EvaHeight { get; set; } = 4600f;

	[Property, Group( "Feel" )] public float ZoomStep { get; set; } = 0.12f;
	/// <summary>Fraction of the camera height the view can shift toward the mouse at the screen edge.</summary>
	[Property, Group( "Feel" ), Range( 0, 1 )] public float MouseLookAhead { get; set; } = 0.2f;
	[Property, Group( "Feel" )] public float LookSmoothing { get; set; } = 5f;
	/// <summary>How quickly the camera blends between flying and on-foot framing.</summary>
	[Property, Group( "Feel" )] public float ModeBlendSpeed { get; set; } = 4f;

	float _flyZoom = 1f, _footZoom = 1f;
	float _sizeScale = 1f;
	float _height;
	float _yaw;
	Vector3 _offset;
	Vector3 _focusOffset;   // leftover from a mode switch; decays to zero so we track exactly otherwise
	Vector3 _lastFocus;
	int _mode;   // 0 flying, 1 inside on foot, 2 spacewalk
	bool _initialised;

	protected override void OnUpdate()
	{
		var pilot = PlayerPilot.Local;
		var character = PlayerCharacter.Local;
		bool onFoot = !Target.IsValid() && character.IsValid() && character.IsOnFoot && character.Ship.IsValid();
		bool eva = onFoot && character.IsEva;
		int mode = eva ? 2 : onFoot ? 1 : 0;

		var ship = Target.IsValid() ? Target : onFoot ? character.Ship : pilot?.CurrentShip;
		if ( !ship.IsValid() ) return;

		float dt = Time.Delta;
		float blend = 1f - MathF.Exp( -ModeBlendSpeed * dt );

		if ( Input.MouseWheel.y != 0f )
		{
			float k = 1f - Input.MouseWheel.y * ZoomStep;
			if ( onFoot ) _footZoom = (_footZoom * k).Clamp( FootMinHeight / FootHeight, FootMaxHeight / FootHeight );
			else _flyZoom = (_flyZoom * k).Clamp( MinHeight / Height, MaxHeight / Height );
		}

		if ( ScaleWithShipSize )
		{
			var box = ship.GetComponent<BoxCollider>();
			float size = box.IsValid() ? box.Scale.x : 525f;
			float wanted = MathF.Pow( (size / 525f).Clamp( 0.8f, 2.5f ), 0.5f );
			_sizeScale = _sizeScale.LerpTo( wanted, 1f - MathF.Exp( -3f * dt ) );
		}

		// Framing for the current mode.
		float wantedHeight = eva ? EvaHeight * _footZoom : onFoot ? FootHeight * _footZoom : Height * _flyZoom * _sizeScale;
		float wantedYaw = onFoot && !eva ? ship.WorldRotation.Yaw() : 0f;
		var focus = onFoot ? character.WorldPosition : ship.WorldPosition;
		float look = onFoot ? FootLookAhead : MouseLookAhead;

		if ( !_initialised ) { _height = wantedHeight; _yaw = wantedYaw; _lastFocus = focus; _mode = mode; _initialised = true; }

		// On a mode switch the focus jumps (ship centre <-> character); start from where we were and ease in.
		if ( mode != _mode ) { _focusOffset += _lastFocus - focus; _mode = mode; }
		_focusOffset *= MathF.Exp( -ModeBlendSpeed * dt );
		var smoothedFocus = focus + _focusOffset;
		_lastFocus = smoothedFocus;

		_height = _height.LerpTo( wantedHeight, blend );
		// On foot the yaw follows the ship rigidly once blended in; LerpDegrees handles wrap-around.
		_yaw = MathX.LerpDegrees( _yaw, wantedYaw, onFoot && !eva ? MathF.Max( blend, 0.5f ) : blend );

		var rot = Rotation.From( 90f, _yaw, 0f );

		// Mouse position relative to screen centre, -1..1 on the short axis (so it's not stretched on wide screens).
		var centre = Screen.Size * 0.5f;
		var m = (Mouse.Position - centre) / MathF.Max( 1f, MathF.Min( centre.x, centre.y ) );
		m = new Vector2( m.x.Clamp( -1.6f, 1.6f ), m.y.Clamp( -1f, 1f ) );

		// Screen-up is the camera's Up, screen-right its Right (both flat, since it looks straight down).
		var wantedOffset = (rot.Up * -m.y + rot.Right * m.x).WithZ( 0 ) * (_height * look);
		if ( PlayerInventory.Local?.IsOpen == true ) wantedOffset = Vector3.Zero; // centre on the player while using the inventory
		_offset = Vector3.Lerp( _offset, wantedOffset, 1f - MathF.Exp( -LookSmoothing * dt ) );

		WorldPosition = smoothedFocus.WithZ( smoothedFocus.z + _height ) + _offset;
		WorldRotation = rot;
	}
}
