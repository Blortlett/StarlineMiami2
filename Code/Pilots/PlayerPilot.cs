using System;

namespace SpaceBox;

/// <summary>
/// Keyboard + mouse pilot. Lives on the player's own GameObject (not the ship), so the player can
/// swap ships with the number keys - each swap spawns the chosen ship prefab in place, hands over
/// momentum, and destroys the old one.
///
/// Strafe mode (default): mouse aims, W/S thrust, A/D (and Q/E) strafe.
/// Drive mode (C):        W/S thrust, A/D yaw, Q/E strafe.
/// Space: flight assist.  Shift: afterburner.  1-9: swap ship.
/// </summary>
[Title( "Player Pilot" ), Category( "SpaceBox" ), Icon( "sports_esports" )]
public class PlayerPilot : ShipPilot
{
	/// <summary>The pilot controlled by this machine.</summary>
	public static PlayerPilot Local { get; private set; }

	/// <summary>Ship prefabs, in number-key order (1 = first).</summary>
	[Property] public List<GameObject> ShipPrefabs { get; set; } = new();
	[Property] public int StartingShip { get; set; } = 1;

	/// <summary>Where the mouse is on the ship's flight plane.</summary>
	public Vector3? AimPoint { get; private set; }

	public int CurrentShipIndex { get; private set; } = -1;

	static readonly string[] SlotActions = { "Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8", "Slot9" };

	protected override void OnStart()
	{
		base.OnStart();

		if ( IsProxy ) return;

		Local = this;

		if ( !Ship.IsValid() && ShipPrefabs.Count > 0 )
			SwapToShip( Math.Clamp( StartingShip - 1, 0, ShipPrefabs.Count - 1 ) );
	}

	protected override void OnDestroy()
	{
		if ( Local == this ) Local = null;
		base.OnDestroy();
	}

	protected override void OnUpdate()
	{
		if ( IsProxy ) return;

		Mouse.Visibility = MouseVisibility.Visible;

		// Discrete actions are read per-frame (fixed update can miss or double a press).
		for ( int i = 0; i < SlotActions.Length && i < ShipPrefabs.Count; i++ )
		{
			if ( Input.Pressed( SlotActions[i] ) )
				SwapToShip( i );
		}

		if ( !Ship.IsValid() ) return;

		if ( Pressed( "FlightMode", "c" ) ) Ship.ToggleFlightMode();
		if ( Pressed( "FlightAssist", "space" ) ) Ship.ToggleFlightAssist();

		AimPoint = MouseOnPlane( Ship.WorldPosition.z );
	}

	public override ShipInput BuildInput( Ship ship )
	{
		static float Axis( string neg, string pos ) => (Input.Down( pos ) ? 1f : 0f) - (Input.Down( neg ) ? 1f : 0f);

		var input = new ShipInput
		{
			Throttle = Axis( "Backward", "Forward" ),
			Boost = Down( "Boost", "shift" ),
			AimPoint = AimPoint,
			FirePrimary = Input.Down( "Attack1" ),
			FireSecondary = Input.Down( "Attack2" ),
		};

		float qe = (Down( "StrafeRight", "e" ) ? 1f : 0f) - (Down( "StrafeLeft", "q" ) ? 1f : 0f);
		float ad = Axis( "Left", "Right" );

		if ( ship.Mode == FlightMode.Strafe )
		{
			input.Strafe = Math.Clamp( ad + qe, -1f, 1f );
		}
		else
		{
			input.Turn = ad;
			input.Strafe = qe;
		}

		return input;
	}

	/// <summary>Spawn ship prefab <paramref name="index"/> where the current ship is, keeping momentum and settings.</summary>
	public void SwapToShip( int index )
	{
		if ( index < 0 || index >= ShipPrefabs.Count ) return;
		if ( index == CurrentShipIndex && Ship.IsValid() ) return;

		var prefab = ShipPrefabs[index];
		if ( !prefab.IsValid() ) return;

		var old = Ship;
		var pos = old.IsValid() ? old.WorldPosition : WorldPosition.WithZ( 0 );
		var rot = old.IsValid() ? old.WorldRotation : Rotation.Identity;

		var go = prefab.Clone( pos, rot );
		go.Name = $"{prefab.Name} ({Network.Owner?.DisplayName ?? "Local"})";

		var ship = go.GetComponent<Ship>();
		if ( !ship.IsValid() )
		{
			Log.Warning( $"Prefab {prefab.Name} has no Ship component" );
			go.Destroy();
			return;
		}

		if ( old.IsValid() )
		{
			ship.Mode = old.Mode;
			ship.FlightAssist = old.FlightAssist;
			ship.SetMotion( old.Velocity, old.YawRate );
		}

		if ( Networking.IsActive )
			go.NetworkSpawn( Connection.Local );

		Possess( ship );
		CurrentShipIndex = index;

		old?.GameObject.Destroy();
	}

	// The editor only reads ProjectSettings/Input.config at startup, so newly added actions don't exist
	// until a restart. Fall back to the raw key so controls work either way. Rebinding still goes through the action.
	static bool HasAction( string action ) => Input.ActionNames.Contains( action );
	static bool Down( string action, string key ) => HasAction( action ) ? Input.Down( action ) : Input.Keyboard.Down( key );
	static bool Pressed( string action, string key ) => HasAction( action ) ? Input.Pressed( action ) : Input.Keyboard.Pressed( key );

	/// <summary>Project the mouse cursor onto the horizontal plane at height <paramref name="z"/>.</summary>
	public static Vector3? MouseOnPlane( float z )
	{
		var cam = Game.ActiveScene?.Camera;
		if ( !cam.IsValid() ) return null;

		var ray = cam.ScreenPixelToRay( Mouse.Position );
		if ( MathF.Abs( ray.Forward.z ) < 0.0001f ) return null;

		float t = (z - ray.Position.z) / ray.Forward.z;
		if ( t < 0f ) return null;

		return ray.Position + ray.Forward * t;
	}
}
