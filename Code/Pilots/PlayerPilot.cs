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
	public Ship CurrentShip => Ship.IsValid() ? Ship : HomeShip.IsValid() ? HomeShip : null;

	public bool IsOnFoot => Character.IsValid() && Character.IsOnFoot;

	/// <summary>Inside your ship (walking) or flying it - where ship equipment can be changed.</summary>
	public bool IsAboardShip => Ship.IsValid() || (IsOnFoot && !Character.IsEva && Character.Ship == HomeShip);

	public PlayerInventory Inventory => GetComponent<PlayerInventory>();


	protected override void OnStart()
	{
		base.OnStart();

		if ( IsProxy ) return;

		Local = this;
		Components.GetOrCreate<Wanted>();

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

		if ( IsDead )
		{
			if ( _respawnAt <= 0f ) Respawn();
			return;
		}

		Mouse.Visibility = MouseVisibility.Visible;

		// Tab: inventory (on foot or piloting).
		if ( Inventory is not null && InputActions.Pressed( "Inventory", "tab" ) )
			Inventory.IsOpen = !Inventory.IsOpen;

		// Admin, editor only: numpad 5 gives Metal, Fuel and Rock (top-row 5 is hotbar slot 5).
		if ( Game.IsEditor && Input.Keyboard.Pressed( AdminRockKey ) )
			GiveAdminKit();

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

	// ───────────────────────────── Admin ─────────────────────────────

	/// <summary>Keyboard key for <see cref="GiveAdminKit"/>: numpad 5.</summary>
	public const string AdminRockKey = "KP_5";

	/// <summary>Admin / playtest shortcut (numpad 5, editor only): 100 Metal, 50 Fuel and up to 500 Rock, each as much as
	/// the bag has room for (Metal and Fuel first, so a bag of Rock can't crowd them out), in one toast.</summary>
	public void GiveAdminKit()
	{
		var given = new List<string>();
		foreach ( var (item, amount) in new[] { (Items.Metal, 100), (Items.Fuel, 50), (Items.Rock, 500) } )
			if ( GiveAdmin( item, amount ) is int n and > 0 ) given.Add( $"+{n} {item.DisplayName}" );

		if ( given.Count == 0 ) Toast.Warn( "Admin: no room in your bag" );
		else Toast.Show( $"Admin: {string.Join( ", ", given )}" );
	}

	/// <summary>Add up to <paramref name="amount"/> Rock, as much as fits, and toast it. Returns how many were added.</summary>
	public int GiveAdminRock( int amount = 500 )
	{
		int n = GiveAdmin( Items.Rock, amount );
		if ( n <= 0 ) Toast.Warn( "Admin: no room for Rock" );
		else Toast.Show( $"Admin: +{n} Rock" );
		return n;
	}

	/// <summary>Add up to <paramref name="amount"/> of <paramref name="item"/>, as much as the bag has room for. Returns how many.</summary>
	int GiveAdmin( ItemDefinition item, int amount )
	{
		var inv = Inventory;
		if ( inv is null || item is null ) return 0;
		int n = Math.Min( amount, inv.SpaceFor( item ) );
		if ( n > 0 ) inv.Add( item, n );
		return Math.Max( n, 0 );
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
		HomeShip.RespawnAfterDeath = false;
		HomeShip.Destroyed += OnHomeShipDestroyed;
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
		ship.RespawnAfterDeath = false;
		ship.Destroyed += OnHomeShipDestroyed;
		CurrentShipIndex = index;
		Character = PlayerCharacter.Create( this, interior );
		if ( wasFlying ) TakeHelm( go.GetComponentInChildren<Helm>() );

		oldCharacter?.GameObject.Destroy();
		old?.GameObject.Destroy();
	}

	void OnHomeShipDestroyed( Ship ship )
	{
		if ( ship == HomeShip ) Die();
	}

	/// <summary>The character's health hit zero: knocked out if it happened aboard someone else's ship
	/// (<see cref="KnockOut"/>), otherwise a normal death.</summary>
	public void OnCharacterKilled()
	{
		var ch = Character;
		var ship = ch.IsValid() && !ch.IsEva ? ch.Ship : null;
		if ( ship.IsValid() && ship != HomeShip && !ship.IsStatic && ship.GetComponent<ShipCargo>() is ShipCargo cargo
			&& HomeShip.IsValid() && !HomeShip.IsDead )
		{
			KnockOut( ship, cargo );
			return;
		}
		Die();
	}

	/// <summary>
	/// Killed aboard an NPC ship: softer than death. What you carried goes into that ship's hold (what doesn't fit floats
	/// outside its hull); you wake up at your own ship's spawn point at full health. Your ship and its fitted modules are
	/// untouched. The captain heals and goes back to the helm (with your stuff aboard).
	/// </summary>
	void KnockOut( Ship ship, ShipCargo cargo )
	{
		var ch = Character;
		var items = Inventory?.Clear() ?? new List<ItemStack>();
		var overflow = new List<ItemStack>();
		foreach ( var st in items )
		{
			int left = cargo.Add( st.Item, st.Count );
			if ( left > 0 ) overflow.Add( new ItemStack( st.Item, left ) );
		}
		if ( overflow.Count > 0 )
		{
			var outside = ship.GetComponentInChildren<Airlock>()?.OutsidePoint ?? ship.WorldPosition;
			CargoLoss.Scatter( Scene, outside, overflow );
		}

		if ( Inventory is not null ) Inventory.IsOpen = false;
		ch.MoveAboard( HomeShip );
		ch.Health = ch.MaxHealth;
		ship.GetComponent<Boardable>()?.CaptainStandDown();
		Toast.Warn( "Knocked out - your gear is in their hold" );
	}

	[Sync] public bool IsDead { get; private set; }
	[Property] public float RespawnDelay { get; set; } = 4f;
	public float RespawnIn => IsDead ? MathF.Max( 0f, _respawnAt ) : 0f;
	TimeUntil _respawnAt;

	/// <summary>
	/// Player death (ship destroyed, or killed on a spacewalk - which also loses the ship). Clears <see cref="Wanted"/>.
	/// The ship is lost for good; of everything you
	/// carried - and everything fitted to the ship - 40% is destroyed and the rest scatters as pickups
	/// where you died (<see cref="CargoLoss"/>). You respawn in a
	/// fresh starter ship with the starter kit after <see cref="RespawnDelay"/>.
	/// Later: ship insurance to buy the lost ship back.
	/// </summary>
	public virtual void Die()
	{
		if ( IsDead || IsProxy ) return;
		IsDead = true;
		_respawnAt = RespawnDelay;

		// Losing the home ship (and the loot) is what wipes the slate: you start over clean. A knock-out doesn't.
		GetComponent<Wanted>()?.Clear();

		var ship = HomeShip;
		var ch = Character;
		var at = ch.IsValid() && ch.IsEva ? ch.WorldPosition : ship.IsValid() ? ship.WorldPosition : WorldPosition;

		var items = Inventory?.Clear() ?? new List<ItemStack>();
		if ( ship.IsValid() && ship.GetComponent<ShipLoadout>() is ShipLoadout loadout ) items.AddRange( loadout.AllItems() );
		CargoLoss.Scatter( Scene, at, CargoLoss.Apply( items ) );

		if ( Ship.IsValid() ) Release();
		if ( ship.IsValid() && !ship.IsDead ) Effects.Explosion( Scene, ship.WorldPosition, ship.Radius * 2.5f );

		ch?.GameObject.Destroy();
		Character = null;
		ship?.GameObject.Destroy();
		HomeShip = null;
		if ( Inventory is not null ) Inventory.IsOpen = false;
		Toast.Warn( "You died - your ship is lost and some of your cargo is scattered" );
	}

	void Respawn()
	{
		IsDead = false;
		Inventory?.GiveStarterKit();
		SpawnHomeShip( Math.Clamp( StartingShip - 1, 0, ShipPrefabs.Count - 1 ) );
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
