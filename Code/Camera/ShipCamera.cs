using System;

namespace SpaceBox;

/// <summary>
/// Straight top-down camera with two modes:
///  - Flying: never rotates (screen-up = world +X), keeps the ship near the centre and leans toward the mouse.
///  - On foot (the local <see cref="PlayerCharacter"/> is walking): much closer, centred on the character,
///    and turns with the ship so the interior always looks upright.
/// Switching blends height, position and rotation. Mouse wheel zooms (separately per mode).
/// Admin, editor only: numpad 0 toggles a free debug camera (WASD pans, wheel zooms much further out); toggling back
/// returns to the normal framing exactly as it was.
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
	/// <summary>Camera height while in a face-to-face conversation, as a fraction of the normal on-foot height.</summary>
	[Property, Group( "On Foot" )] public float TalkZoom { get; set; } = 0.6f;
	[Property, Group( "On Foot" ), Range( 0, 1 )] public float FootLookAhead { get; set; } = 0.12f;
	/// <summary>Out on a housing hall's street (see <see cref="AmbienceSystem.Zone.Street"/>) the whole on-foot zoom range
	/// (default, min and max) is this much bigger, so stepping out of a house eases the camera out a little at the same
	/// zoom setting, and back in when you go inside.</summary>
	[Property, Group( "On Foot" )] public float StreetZoomScale { get; set; } = 1.3f;
	/// <summary>How quickly the street/indoor zoom change eases in (slower than a mode switch, so it reads as a drift).</summary>
	[Property, Group( "On Foot" )] public float StreetZoomSpeed { get; set; } = 1.5f;

	/// <summary>Spacewalk: world-aligned, high enough to keep the ship in view at full tether.</summary>
	[Property, Group( "Spacewalk" )] public float EvaHeight { get; set; } = 4600f;

	[Property, Group( "Feel" )] public float ZoomStep { get; set; } = 0.12f;
	/// <summary>Fraction of the camera height the view can shift toward the mouse at the screen edge.</summary>
	[Property, Group( "Feel" ), Range( 0, 1 )] public float MouseLookAhead { get; set; } = 0.2f;
	[Property, Group( "Feel" )] public float LookSmoothing { get; set; } = 5f;
	/// <summary>How quickly the camera blends between flying and on-foot framing.</summary>
	[Property, Group( "Feel" )] public float ModeBlendSpeed { get; set; } = 4f;

	// See CameraShake. Distances are fractions of the camera height, so a shake looks the same at any zoom.
	/// <summary>How far a full shake (trauma 1) moves the view, as a fraction of the camera height.</summary>
	[Property, Group( "Shake" )] public float ShakeOffset { get; set; } = 0.022f;
	/// <summary>How far a full shake twists the view, in degrees.</summary>
	[Property, Group( "Shake" )] public float ShakeRoll { get; set; } = 3f;
	/// <summary>How fast the shake wobbles.</summary>
	[Property, Group( "Shake" )] public float ShakeSpeed { get; set; } = 38f;
	/// <summary>Trauma drained per second (1.2 = a full shake is gone in under a second).</summary>
	[Property, Group( "Shake" )] public float ShakeDecay { get; set; } = 1.2f;
	/// <summary>How far one unit of hit kick pushes the view away from the shooter, as a fraction of the camera height.</summary>
	[Property, Group( "Shake" )] public float KickDistance { get; set; } = 0.012f;
	/// <summary>How quickly the kick eases back, in seconds.</summary>
	[Property, Group( "Shake" )] public float KickReturn { get; set; } = 0.08f;

	float _flyZoom = 1f, _footZoom = 1f;
	float _sizeScale = 1f;
	float _areaScale = 1f;   // eases toward StreetZoomScale on a housing street, 1 elsewhere
	float _height;
	float _yaw;
	Vector3 _offset;
	Vector3 _focusOffset;   // leftover from a mode switch; decays to zero so we track exactly otherwise
	Vector3 _lastFocus;
	int _mode;   // 0 flying, 1 inside on foot, 2 spacewalk
	bool _initialised;

	// ───────────────────────────── Debug camera (admin) ─────────────────────────────

	/// <summary>Keyboard key that toggles the debug camera: numpad 0.</summary>
	public const string DebugKey = "KP_0";

	/// <summary>True while the local debug camera is on; player and ship movement input is ignored meanwhile.</summary>
	public static bool DebugActive { get; private set; }

	[Property, Group( "Debug" )] public float DebugMinHeight { get; set; } = 1000f;
	[Property, Group( "Debug" )] public float DebugMaxHeight { get; set; } = 250000f;
	/// <summary>Pan speed as a fraction of the camera height per second (so it feels the same at any zoom).</summary>
	[Property, Group( "Debug" )] public float DebugPanSpeed { get; set; } = 1.2f;
	[Property, Group( "Debug" )] public float DebugZoomStep { get; set; } = 0.2f;

	Vector3 _debugPos;
	float _debugHeight;
	float _savedZFar;

	protected override void OnDisabled()
	{
		if ( DebugActive ) SetDebug( false );
	}

	void SetDebug( bool on )
	{
		var cam = GetComponent<CameraComponent>();
		if ( on )
		{
			// Start right where the camera is now, looking straight down, world-aligned.
			_debugPos = WorldPosition;
			_debugHeight = MathF.Max( DebugMinHeight, _height );
			if ( cam.IsValid() ) _savedZFar = cam.ZFar;
			DebugActive = true;
			CameraShake.Reset();
			Toast.Show( "Debug camera: WASD pan, wheel zoom, numpad 0 to return" );
		}
		else
		{
			if ( cam.IsValid() && _savedZFar > 0f ) cam.ZFar = _savedZFar;
			DebugActive = false;
		}
	}

	void UpdateDebug()
	{
		float dt = Time.Delta;
		var rot = Rotation.From( 90f, 0f, 0f );   // world-aligned top-down, like the flying camera

		// Zoom about the point under the camera: only the height changes.
		if ( Input.MouseWheel.y != 0f )
		{
			float ground = _debugPos.z - _debugHeight;
			_debugHeight = (_debugHeight * (1f - Input.MouseWheel.y * DebugZoomStep)).Clamp( DebugMinHeight, DebugMaxHeight );
			_debugPos = _debugPos.WithZ( ground + _debugHeight );
		}

		bool typing = PlayerCharacter.Local?.Typing == true;
		var move = typing ? Vector2.Zero : new Vector2( InputActions.Axis( "Left", "Right" ), InputActions.Axis( "Backward", "Forward" ) );
		float speed = _debugHeight * DebugPanSpeed * (!typing && InputActions.Down( "Run", "shift" ) ? 3f : 1f);
		var pan = rot.Up.WithZ( 0 ).Normal * move.y + rot.Right.WithZ( 0 ).Normal * move.x;
		_debugPos += pan * speed * dt;

		WorldPosition = _debugPos;
		WorldRotation = rot;

		var cam = GetComponent<CameraComponent>();
		if ( cam.IsValid() ) cam.ZFar = MathF.Max( _savedZFar, _debugHeight + _savedZFar );
	}

	protected override void OnUpdate()
	{
		bool typingNow = PlayerCharacter.Local?.Typing == true;
		if ( Game.IsEditor && !typingNow && Input.Keyboard.Pressed( DebugKey ) ) SetDebug( !DebugActive );
		if ( DebugActive ) { UpdateDebug(); return; }

		var pilot = PlayerPilot.Local;
		var character = PlayerCharacter.Local;
		bool onFoot = !Target.IsValid() && character.IsValid() && character.IsOnFoot && character.Ship.IsValid();
		bool eva = onFoot && character.IsEva;
		int mode = eva ? 2 : onFoot ? 1 : 0;

		var ship = Target.IsValid() ? Target : onFoot ? character.Ship : pilot?.CurrentShip;
		if ( !ship.IsValid() ) return;

		float dt = Time.Delta;
		float blend = 1f - MathF.Exp( -ModeBlendSpeed * dt );

		if ( Input.MouseWheel.y != 0f && character?.MapOpen != true )   // the station map uses the wheel for its own zoom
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

		// Housing street vs indoors: the zoom setting (_footZoom) is kept, only the range it sits in grows/shrinks.
		float wantedArea = onFoot && !eva && AmbienceSystem.Current == AmbienceSystem.Zone.Street ? StreetZoomScale : 1f;
		_areaScale = _areaScale.LerpTo( wantedArea, 1f - MathF.Exp( -StreetZoomSpeed * dt ) );

		// Framing for the current mode.
		float wantedHeight = eva ? EvaHeight * _footZoom : onFoot ? FootHeight * _footZoom * _areaScale : Height * _flyZoom * _sizeScale;
		// In a conversation: ease in closer (see TalkZoom).
		var talkingTo = onFoot && !eva ? character.Talk?.Npc : null;
		if ( talkingTo.IsValid() ) wantedHeight *= TalkZoom;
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
		// Centre on the player while using the inventory, a computer or the station map.
		if ( PlayerInventory.Local?.IsOpen == true || character?.Typing == true ) wantedOffset = Vector3.Zero;
		// In a conversation: frame the pair, a little above the dialogue box at the bottom of the screen.
		if ( talkingTo.IsValid() ) wantedOffset = (talkingTo.WorldPosition - character.WorldPosition).WithZ( 0 ) * 0.5f + rot.Up.WithZ( 0 ) * -(_height * 0.05f);
		_offset = Vector3.Lerp( _offset, wantedOffset, 1f - MathF.Exp( -LookSmoothing * dt ) );

		CameraShake.Update( dt, ShakeDecay, KickReturn );
		var shake = CameraShake.Offset( _height * ShakeOffset, _height * KickDistance, ShakeSpeed );
		var shakeRot = Rotation.From( 90f, _yaw + CameraShake.Roll( ShakeRoll, ShakeSpeed * 0.6f ), 0f );

		WorldPosition = smoothedFocus.WithZ( smoothedFocus.z + _height ) + _offset + shake;
		WorldRotation = shakeRot;
	}
}
