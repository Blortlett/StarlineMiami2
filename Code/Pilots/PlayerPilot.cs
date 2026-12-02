using System;

namespace SpaceBox;

/// <summary>
/// The local player's keyboard + mouse pilot. Lives on the player's own GameObject (not the ship).
///
/// Two modes (chosen by <see cref="SpaceGameManager"/>):
///  - Walkable (default): spawns the player's home ship plus a <see cref="PlayerCharacter"/> on foot inside it.
///    The character takes the <see cref="Helm"/> (E) to fly; F leaves the helm and the ship's cruise control stops it.
///  - Flight sandbox: you're always flying; number keys swap between all ship prefabs (keeping momentum).
///
/// Flying: Strafe mode (default) mouse aims, W/S thrust, A/D + Q/E strafe. Drive mode (C): A/D yaw.
/// Space: flight assist. Shift: afterburner. LMB/RMB: fire groups.
/// </summary>
[Title( "Player Pilot" ), Category( "SpaceBox" ), Icon( "sports_esports" )]
public class PlayerPilot : ShipPilot
{
	/// <summary>The pilot controlled by this machine.</summary>
	public static PlayerPilot Local { get; private set; }

	/// <summary>Ship prefabs, in number-key order (1 = first).</summary>
	[Property] public List<GameObject> ShipPrefabs { get; set; } = new();

	/// <summary>Which prefab (1-based) to start with. In walkable mode this is the home ship and must have a <see cref="ShipInterior"/>.</summary>
	[Property] public int StartingShip { get; set; } = 1;

	/// <summary>Spawn on foot in a walkable home ship (true) or straight into the flight sandbox (false).</summary>
	[Property] public bool WalkableMode { get; set; } = true;

	/// <summary>Where the mouse is on the ship's flight plane (only while flying).</summary>
	public Vector3? AimPoint { get; private set; }

	public int CurrentShipIndex { get; private set; } = -1;

	/// <summary>The player's own ship (walkable mode). Stays set while on foot.</summary>
	public Ship HomeShip { get; private set; }

	/// <summary>The player's on-foot body (walkable mode).</summary>
	public PlayerCharacter Character { get; private set; }

	/// <summary>The ship that matters to this player right now: the one they're flying, else their home ship.</summary>
	public Ship CurrentShip => Ship.IsValid() ? Ship : HomeShip;

	public bool IsOnFoot => Character.IsValid() && Character.IsOnFoot;

	/// <summary>Inside your ship (walking) or flying it - where ship equipment can be changed.</summary>
	public bool IsAboardShip => Ship.IsValid() || (IsOnFoot && !Character.IsEva);

	public PlayerInventory Inventory => GetComponent<PlayerInventory>();


	protected override void OnStart()
	{
		base.OnStart();

		if ( IsProxy ) return;

		Local = this;

		if ( Ship.IsValid() || ShipPrefabs.Count == 0 ) return;

		int index = Math.Clamp( StartingShip - 1, 0, ShipPrefabs.Count - 1 );
		if ( WalkableMode ) SpawnHomeShip( index );
		else SwapToShip( index );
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

		// Tab: inventory (on foot or piloting).
		if ( Inventory is not null && InputActions.Pressed( "Inventory", "tab" ) )
			Inventory.IsOpen = !Inventory.IsOpen;

		if ( !Ship.IsValid() ) { AimPoint = null; return; }

		if ( InputActions.Pressed( "FlightMode", "c" ) ) Ship.ToggleFlightMode();
		if ( InputActions.Pressed( "FlightAssist", "space" ) ) Ship.ToggleFlightAssist();

		if ( Character.IsValid() && InputActions.Pressed( "LeaveHelm", "f" ) )
		{
			LeaveHelm();
			return;
		}

		AimPoint = MouseOnPlane( Ship.WorldPosition.z );
	}

	public override ShipInput BuildInput( Ship ship )
	{
		var input = new ShipInput
		{
			Throttle = InputActions.Axis( "Backward", "Forward" ),
			Boost = InputActions.Down( "Boost", "shift" ),
			AimPoint = AimPoint,
			FirePrimary = Input.Down( "Attack1" ),
			FireSecondary = Input.Down( "Attack2" ),
		};

		float qe = (InputActions.Down( "StrafeRight", "e" ) ? 1f : 0f) - (InputActions.Down( "StrafeLeft", "q" ) ? 1f : 0f);
		float ad = InputActions.Axis( "Left", "Right" );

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

	// ───────────────────────────── Walkable mode ─────────────────────────────

	/// <summary>Spawn the home ship and put the character on foot at its interior spawn point.</summary>
	void SpawnHomeShip( int index )
	{
		var prefab = ShipPrefabs[index];
		if ( !prefab.IsValid() ) return;

		var go = prefab.Clone( WorldPosition.WithZ( 0 ), Rotation.Identity );
		go.Name = $"{prefab.Name} (home, {Network.Owner?.DisplayName ?? "Local"})";
		if ( Networking.IsActive ) go.NetworkSpawn( Connection.Local );

		HomeShip = go.GetComponent<Ship>();
		CurrentShipIndex = index;

		var interior = go.GetComponentInChildren<ShipInterior>();
		if ( !interior.IsValid() )
		{
			Log.Warning( $"{prefab.Name} has no ShipInterior - flying it instead of walking." );
			Possess( HomeShip );
			return;
		}

		Character = PlayerCharacter.Create( this, interior );
	}

	/// <summary>
	/// Replace the home ship with prefab <paramref name="index"/> in the same spot, keeping momentum and
	/// flight settings, and move the character aboard: back to the helm if you were flying, otherwise
	/// to the new ship's spawn point. A stand-in for a shipyard / hangar later on.
	/// </summary>
	public void SwapHomeShip( int index )
	{
		if ( index < 0 || index >= ShipPrefabs.Count || index == CurrentShipIndex ) return;
		var prefab = ShipPrefabs[index];
		if ( !prefab.IsValid() ) return;

		var old = HomeShip;
		bool wasFlying = Ship.IsValid();
		var pos = old.IsValid() ? old.WorldPosition : WorldPosition.WithZ( 0 );
		var rot = old.IsValid() ? old.WorldRotation : Rotation.Identity;

		var go = prefab.Clone( pos, rot );
		go.Name = $"{prefab.Name} (home, {Network.Owner?.DisplayName ?? "Local"})";
		var ship = go.GetComponent<Ship>();
		var interior = go.GetComponentInChildren<ShipInterior>();
		if ( !ship.IsValid() || !interior.IsValid() )
		{
			Log.Warning( $"{prefab.Name} isn't walkable (needs Ship + ShipInterior)" );
			go.Destroy();
			return;
		}

		if ( old.IsValid() )
		{
			ship.Mode = old.Mode;
			ship.FlightAssist = old.FlightAssist;
			ship.SetMotion( old.Velocity, old.YawRate );
		}
		if ( Networking.IsActive ) go.NetworkSpawn( Connection.Local );

		if ( wasFlying ) Release();
		var oldCharacter = Character;

		HomeShip = ship;
		CurrentShipIndex = index;
		Character = PlayerCharacter.Create( this, interior );
		if ( wasFlying ) TakeHelm( go.GetComponentInChildren<Helm>() );

		oldCharacter?.GameObject.Destroy();
		old?.GameObject.Destroy();
	}

	/// <summary>The character's health hit zero (on a spacewalk).</summary>
	public void OnCharacterKilled() => Die();

	/// <summary>Player death: see milestone 5 (ship lost, cargo scattered, fresh starter ship).</summary>
	public virtual void Die()
	{
		Toast.Warn( "You died" );
		if ( Character.IsValid() ) Character.Health = Character.MaxHealth;
	}

	/// <summary>Character takes the helm: the pilot possesses the ship and the character is put away.</summary>
	public void TakeHelm( Helm helm )
	{
		if ( !helm.IsValid() || !Character.IsValid() ) return;
		Possess( helm.Ship );
		Character.SetOnFoot( false );
	}

	/// <summary>Let go of the controls and stand up in front of the helm. Cruise control takes over.</summary>
	public void LeaveHelm()
	{
		var ship = Ship;
		var helm = ship.IsValid() ? ship.GetComponentInChildren<Helm>() : null;
		Release();
		Character.SetOnFoot( true );
		if ( helm.IsValid() && helm.StandPoint.IsValid() )
			Character.PlaceAt( helm.StandPoint );
	}

	// ───────────────────────────── Flight sandbox ─────────────────────────────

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
