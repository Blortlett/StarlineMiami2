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

		if ( !IsProxy ) StartAsOwner();
	}

	/// <summary>Host: the player left (<see cref="SpaceGameManager"/>). The host holds this object - credits, inventory,
	/// quests - until they come back, and it does nothing meanwhile (no input, no character).</summary>
	[Sync( SyncFlags.FromHost )] public bool Away { get; set; }

	// ───────────────────────────── Home ─────────────────────────────

	/// <summary>The slum house the host gave this player when they first joined (<see cref="HouseLocks.Allocate"/>), or
	/// empty if none was free: they wake up in its back room until they have a ship. Kept across reconnects.</summary>
	[Sync( SyncFlags.FromHost )] public Guid HomeHouseId { get; set; }

	public StationHouse HomeHouse => HomeHouseId == Guid.Empty ? null : Scene.Directory.FindByGuid( HomeHouseId )?.GetComponent<StationHouse>();

	/// <summary>The storage crate in your house: a container on this player object (made by <see cref="SpaceGameManager"/>),
	/// opened from the crate prop in the house (<see cref="HouseCrate"/>).</summary>
	public ShipCargo HomeCrate => GameObject.Children.FirstOrDefault( c => c.Name == HomeCrateName )?.GetComponent<ShipCargo>();
	public const string HomeCrateName = "Home Crate";

	/// <summary>Wake up in your house's back room. False if you have no house (or its station isn't here).</summary>
	bool SpawnAtHouse()
	{
		var house = HomeHouse;
		var interior = house?.GetComponentInParent<ShipInterior>();
		if ( !house.IsValid() || !interior.IsValid() ) return false;
		var p = interior.ResolveCircle( house.RoomPoint( house.BackRoom ), 16f );
		Character = PlayerCharacter.Create( this, interior, new Vector3( p.x, p.y, interior.FloorHeight ) );
		return true;
	}

	bool _ownerStarted;

	/// <summary>Our player: spawn the character. Runs on start, or later when the host hands this object back to a
	/// player who reconnected (it was the host's, a proxy, when it arrived here).</summary>
	void StartAsOwner()
	{
		if ( _ownerStarted || Away ) return;
		// Online, every player is network-spawned by the host (SpaceGameManager). One that isn't came from the scene
		// snapshot (an offline player left over on the host): it isn't ours, and must not spawn a character.
		if ( Networking.IsActive && !GameObject.Network.Active ) { GameObject.Destroy(); return; }
		_ownerStarted = true;

		Local = this;
		Inventory?.BecomeLocal();
		Components.GetOrCreate<Wanted>();

		if ( Ship.IsValid() || ShipPrefabs.Count == 0 ) return;

		// Back after a disconnect: the host kept our ship (claimed for us). Wake up aboard it.
		if ( Networking.IsActive && Scene.GetAllComponents<Ship>().FirstOrDefault( s => s.IsClaimedBy( Connection.Local.Id ) && !s.IsDead ) is Ship kept
			&& kept.GetComponentInChildren<ShipInterior>() is ShipInterior keptInterior )
		{
			AdoptHomeShip( kept, announce: false );
			Character = PlayerCharacter.Create( this, keptInterior );
			Toast.Show( $"Welcome back - you're aboard your {kept.DisplayName}" );
			return;
		}

		// The host sets StartStation before spawning us, but it isn't networked: on a joining client find it here.
		if ( !StartStation.IsValid() ) StartStation = SpaceGameManager.StationStartFor( Scene );

		int index = Math.Clamp( StartingShip - 1, 0, ShipPrefabs.Count - 1 );
		if ( WalkableMode && SpawnAtHouse() ) Toast.Show( $"Home sweet home - {HomeHouse.DisplayName} is yours" );
		else if ( WalkableMode && StartStation.IsValid() ) SpawnAtStation();
		else if ( WalkableMode ) SpawnHomeShip( index );
		else SwapToShip( index );
	}

	/// <summary>Station start (set by <see cref="SpaceGameManager"/>): spawn here on foot with no ship, and respawn here
	/// while you have none.</summary>
	public Ship StartStation { get; set; }

	/// <summary>On foot at the starter station's spawn point (the middle of its plaza), no home ship.</summary>
	void SpawnAtStation()
	{
		var interior = StartStation.GetComponentInChildren<ShipInterior>();
		if ( !interior.IsValid() ) { Log.Warning( $"{StartStation.GameObject.Name} has no ShipInterior" ); return; }
		Character = PlayerCharacter.Create( this, interior );
	}

	/// <summary>Our side of a claim the host granted (<see cref="RequestHelm"/>): <paramref name="ship"/> is our home ship now.</summary>
	void AdoptHomeShip( Ship ship, bool announce )
	{
		if ( !ship.IsValid() || HomeShip == ship ) return;
		HomeShip = ship;
		ship.RespawnAfterDeath = false;
		ship.Destroyed += OnHomeShipDestroyed;
		CurrentShipIndex = -1;
		ship.GameObject.Name = $"{ship.DisplayName} (home, {Network.Owner?.DisplayName ?? "Local"})";
		if ( announce ) Toast.Show( $"The {ship.DisplayName} is yours now" );
	}

	protected override void OnDestroy()
	{
		if ( Local == this ) Local = null;
		base.OnDestroy();
	}

	protected override void OnUpdate()
	{
		if ( IsProxy || Away ) return;
		if ( !_ownerStarted ) { StartAsOwner(); return; }   // handed back to us after a reconnect

		// Back to the helm after a swap mid-flight, once the old character is gone and the host has the new one aboard.
		if ( _helmAfterSwap.IsValid() && _sinceSwap > 0.3f )
		{
			var helm = _helmAfterSwap;
			_helmAfterSwap = null;
			TakeHelm( helm );
		}

		if ( IsDead )
		{
			if ( _respawnAt <= 0f ) Respawn();
			return;
		}

		Mouse.Visibility = MouseVisibility.Visible;

		// Tab: inventory (on foot or piloting).
		bool typing = Character?.Typing == true;

		if ( Inventory is not null && !typing && InputActions.Pressed( "Inventory", "tab" ) )
			Inventory.IsOpen = !Inventory.IsOpen;

		// Admin, editor only: numpad 5 gives Metal, Fuel and Rock (top-row 5 is hotbar slot 5).
		if ( Game.IsEditor && !typing && Input.Keyboard.Pressed( AdminRockKey ) )
			GiveAdminKit();

		// Admin, editor only: numpad 0 toggles the debug camera (handled in ShipCamera).
		// Admin, editor only: numpad 3/4/6/7/8/9 teleport in the starter station (warzone SW road / slums road / warzone NE
		// road / housing road / hub plaza / a dock, cycling through the docks); numpad 1 to the pirate station's first bay.
		if ( Game.IsEditor && !typing )
		{
			if ( Input.Keyboard.Pressed( "KP_1" ) ) AdminTeleportPirates();
			if ( Input.Keyboard.Pressed( "KP_3" ) ) AdminTeleport( AdminSpot.WarzoneSW );
			if ( Input.Keyboard.Pressed( "KP_4" ) ) AdminTeleport( AdminSpot.Slums );
			if ( Input.Keyboard.Pressed( "KP_6" ) ) AdminTeleport( AdminSpot.WarzoneNE );
			if ( Input.Keyboard.Pressed( "KP_7" ) ) AdminTeleport( AdminSpot.Housing );
			if ( Input.Keyboard.Pressed( "KP_8" ) ) AdminTeleport( AdminSpot.Hub );
			if ( Input.Keyboard.Pressed( "KP_9" ) ) AdminTeleport( AdminSpot.Dock );
		}

		if ( !Ship.IsValid() ) { AimPoint = null; return; }

		// Player flight is always strafe (fighting) mode for now: C no longer toggles drive mode.
		if ( Ship.Mode != FlightMode.Strafe ) Ship.Mode = FlightMode.Strafe;
		if ( InputActions.Pressed( "FlightAssist", "space" ) ) Ship.ToggleFlightAssist();
		if ( !typing ) JumpKeys();

		if ( Character.IsValid() && InputActions.Pressed( "LeaveHelm", "f" ) )
		{
			LeaveHelm();
			return;
		}

		AimPoint = MouseOnPlane( Ship.WorldPosition.z );
	}

	public override ShipInput BuildInput( Ship ship )
	{
		if ( Away ) return ShipInput.None;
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

		// Debug camera (numpad 0): WASD pans the camera, so the ship holds still.
		if ( ShipCamera.DebugActive )
		{
			input.Throttle = 0f;
			input.Boost = false;
			input.Turn = 0f;
			input.Strafe = 0f;
		}

		return input;
	}

	// ───────────────────────────── Jump drive ─────────────────────────────

	/// <summary>The sector the jump drive is set to: picked in a ship computer's starmap (<see cref="StarmapApp"/>). K at the helm
	/// jumps there (or cancels while spooling).</summary>
	public SectorDefinition JumpSelection { get; set; }

	void JumpKeys()
	{
		if ( InputActions.Pressed( "JumpEngage", "k" ) )
		{
			if ( Ship.IsJumping ) { Ship.CancelJump(); return; }
			if ( JumpSelection is null ) { Toast.Warn( "Jump: pick a destination in the ship computer's starmap first" ); return; }
			var why = Ship.StartJump( JumpSelection );
			if ( why is not null ) Toast.Warn( $"Jump: {why}" );
		}
	}

	// ───────────────────────────── Admin ─────────────────────────────

	/// <summary>Keyboard key for <see cref="GiveAdminKit"/>: numpad 5.</summary>
	public const string AdminRockKey = "KP_5";

	/// <summary>Admin / playtest shortcut (numpad 5, editor only): a Pistol, a Rifle, a Shotgun, a Baseball Bat, 200 Small Rounds, 40 Shotgun Shells, 100 Metal, 50 Fuel
	/// and up to 500 Rock, each as much as the bag has room for (in that order, so a bag of Rock can't crowd out the rest),
	/// in one toast, plus <see cref="AdminCredits"/> credits.</summary>
	public void GiveAdminKit() => Inventory?.RequestAdminKit();

	/// <summary>Credits the admin kit (numpad 5) adds.</summary>
	public const int AdminCredits = 500_000;

	/// <summary>Host side of <see cref="GiveAdminKit"/>.</summary>
	internal void GiveAdminKitNow()
	{
		var given = new List<string>();
		foreach ( var (item, amount) in new[] { (Items.Pistol, 1), (Items.Rifle, 1), (Items.Shotgun, 1), (Items.BaseballBat, 1), (Items.SmallRounds, 200), (Items.Shells, 40), (Items.Metal, 100), (Items.Fuel, 50), (Items.Rock, 500) } )
			if ( GiveAdmin( item, amount ) is int n and > 0 ) given.Add( $"+{n} {item.DisplayName}" );

		if ( Inventory.IsValid() )
		{
			Inventory.AddCredits( AdminCredits );
			given.Add( $"+{AdminCredits:N0} credits" );
		}

		if ( given.Count == 0 ) Inventory?.Notify( "Admin: no room in your bag", true );
		else Inventory?.Notify( $"Admin: {string.Join( ", ", given )}" );
	}

	public enum AdminSpot { Housing, Hub, Dock, Slums, WarzoneNE, WarzoneSW }

	/// <summary>The housing hall numpad 7 takes you to (the one being dressed).</summary>
	[Property, Group( "Admin" )] public string AdminHousingHall { get; set; } = "Ring NW";

	/// <summary>The slums hall numpad 4 takes you to.</summary>
	[Property, Group( "Admin" )] public string AdminSlumHall { get; set; } = "Ring SE";

	/// <summary>The warzone halls numpad 6 and numpad 3 take you to.</summary>
	[Property, Group( "Admin" )] public string AdminWarzoneNEHall { get; set; } = "Ring NE";
	[Property, Group( "Admin" )] public string AdminWarzoneSWHall { get; set; } = "Ring SW";

	int _adminDock = -1;

	/// <summary>Admin / debug teleport (numpad 3/4/6/7/8/9, editor only), on foot in the station you're in (else the start
	/// station): the middle of a housing hall's road (warzones, slums, the upper-class hall), the hub plaza (the station's spawn point), or a dock's
	/// entry - the next dock each press. Not while at a helm.</summary>
	public bool AdminTeleport( AdminSpot spot )
	{
		if ( !Character.IsValid() || !Character.IsOnFoot ) { Toast.Warn( "Admin teleport: leave the helm first" ); return false; }
		if ( !StartStation.IsValid() ) StartStation = SpaceGameManager.StationStartFor( Scene );   // its sector had unloaded
		var station = StartStation;
		if ( !station.IsValid() ) { Toast.Warn( "Admin teleport: no station" ); return false; }
		Character.AllowAdminMove( SectorStreamer.Of( Scene )?.SectorOf( station.GameObject ) );

		switch ( spot )
		{
			case AdminSpot.Housing:
			case AdminSpot.Slums:
			case AdminSpot.WarzoneNE:
			case AdminSpot.WarzoneSW:
			{
				var hall = spot switch
				{
					AdminSpot.Slums => AdminSlumHall,
					AdminSpot.WarzoneNE => AdminWarzoneNEHall,
					AdminSpot.WarzoneSW => AdminWarzoneSWHall,
					_ => AdminHousingHall,
				};
				var street = CivStreet.FromHouses( hall, StationHouse.In( station ).Where( h => h.Hall == hall ) );
				if ( street is null ) { Toast.Warn( $"Admin teleport: no {hall} in {station.GameObject.Name}" ); return false; }
				Character.MoveAboard( station );
				var p = street.MidPoint;
				Character.LocalPosition = Character.LocalPosition.WithX( p.x ).WithY( p.y );
				Toast.Show( $"Admin: {hall} road" );
				return true;
			}
			case AdminSpot.Hub:
				Character.MoveAboard( station );
				Toast.Show( "Admin: hub" );
				return true;
			default:
			{
				var docks = station.GetComponentsInChildren<DockZone>().OrderBy( d => d.GameObject.Name ).ToList();
				if ( docks.Count == 0 ) { Toast.Warn( "Admin teleport: no docks" ); return false; }
				_adminDock = (_adminDock + 1) % docks.Count;
				var dock = docks[_adminDock];
				Character.MoveAboard( station, dock.Entry.IsValid() ? dock.Entry : dock.GameObject );
				Toast.Show( $"Admin: {dock.GameObject.Name}" );
				return true;
			}
		}
	}

	/// <summary>Admin / debug teleport (numpad 1, editor only): on foot in the first bay of the pirate station (the first
	/// sector with <see cref="SectorDefinition.Pirates"/> that has a station), loading that sector here first.</summary>
	public bool AdminTeleportPirates()
	{
		if ( !Character.IsValid() || !Character.IsOnFoot ) { Toast.Warn( "Admin teleport: leave the helm first" ); return false; }
		var sector = SectorStreamer.Sectors.FirstOrDefault( s => s.Pirates && s.HasStation );
		var root = SectorStreamer.Of( Scene )?.Ensure( sector );
		var station = root.IsValid() ? root.GetComponentsInChildren<Ship>().FirstOrDefault( s => s.IsStatic && s.GetComponentInChildren<ShipInterior>().IsValid() ) : null;
		if ( !station.IsValid() ) { Toast.Warn( "Admin teleport: no pirate station" ); return false; }
		var bay = station.GetComponentsInChildren<DockZone>().OrderBy( d => d.GameObject.Name ).FirstOrDefault();
		Character.AllowAdminMove( sector );
		Character.MoveAboard( station, bay?.Entry.IsValid() == true ? bay.Entry : null );
		Toast.Show( $"Admin: {station.GameObject.Name}, {bay?.GameObject.Name ?? "spawn"}" );
		return true;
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

	/// <summary>Ask the host for a home ship (prefab <paramref name="index"/>) to start in; see <see cref="RequestShip"/>.</summary>
	void SpawnHomeShip( int index ) => RequestShip( index, ShipRequest.Starter );

	/// <summary>
	/// Replace the home ship with prefab <paramref name="index"/> in the same spot, keeping momentum and
	/// flight settings, and move the character aboard: back to the helm if you were flying, otherwise
	/// to the new ship's spawn point. A stand-in for a shipyard / hangar later on. Testing only: the host allows it in the
	/// editor or the flight sandbox (<see cref="SpaceGameManager.ShipSwapsAllowed"/>).
	/// </summary>
	public void SwapHomeShip( int index )
	{
		if ( index < 0 || index >= ShipPrefabs.Count || index == CurrentShipIndex ) return;
		RequestShip( index, ShipRequest.SwapHome );
	}

	// ───────────────────────────── Ships from the host ─────────────────────────────

	public enum ShipRequest { Starter, SwapHome, Sandbox }

	/// <summary>
	/// Host: make ship prefab <paramref name="index"/> for the caller. Players never spawn ships themselves (a modified client
	/// could spawn anything): the host checks the request, clones the ship (where the caller's ship is, else at the pilot),
	/// gives the caller ownership, claims it for them and hands it over (<see cref="ShipGranted"/>).
	/// <list type="bullet">
	/// <item><b>Starter</b>: only without a station start (there you claim a dock ship) and while you have no ship.</item>
	/// <item><b>SwapHome</b> / <b>Sandbox</b>: test swaps, only where <see cref="SpaceGameManager.ShipSwapsAllowed"/>. The old
	/// ship is unclaimed here; its owner removes it.</item>
	/// </list>
	/// </summary>
	[Rpc.Host]
	void RequestShip( int index, ShipRequest kind )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var who = Net.CallerId;
		var prefab = ShipPrefabs.ElementAtOrDefault( index );
		if ( !prefab.IsValid() ) return;

		var old = Scene.GetAllComponents<Ship>().FirstOrDefault( s => s.IsClaimedBy( who ) && !s.IsDead );
		if ( kind == ShipRequest.Starter )
		{
			if ( SpaceGameManager.StationStartFor( Scene ).IsValid() ) { HelmRefused( "Claim a ship at the station's docks" ); return; }
			if ( old.IsValid() ) { HelmRefused( "You already have a ship" ); return; }
		}
		else if ( !SpaceGameManager.ShipSwapsAllowed( Scene ) ) { HelmRefused( "Ship swaps are for testing only" ); return; }

		var pos = old.IsValid() ? old.WorldPosition : WorldPosition.WithZ( 0 );
		var rot = old.IsValid() ? old.WorldRotation : Rotation.Identity;
		var go = prefab.Clone( pos, rot );
		go.Name = kind == ShipRequest.Sandbox ? $"{prefab.Name} ({Network.Owner?.DisplayName ?? "Local"})" : $"{prefab.Name} (home, {Network.Owner?.DisplayName ?? "Local"})";
		var ship = go.GetComponent<Ship>();
		bool walkable = go.GetComponentInChildren<ShipInterior>().IsValid();
		if ( !ship.IsValid() || (kind == ShipRequest.SwapHome && !walkable) )
		{
			Log.Warning( $"{prefab.Name} can't be used that way (needs a Ship{(kind == ShipRequest.SwapHome ? " and a ShipInterior" : "")})" );
			go.Destroy();
			return;
		}

		ship.RespawnAfterDeath = false;
		ship.IsClaimed = true;
		ship.ClaimedBy = who;
		if ( Networking.IsActive && Rpc.Caller is Connection caller )
		{
			// Kept, parked, if the player leaves; only the host hands ships out. Set in the spawn: afterwards only the owner may.
			go.NetworkSpawn( new NetworkSpawnOptions { Owner = caller, OrphanedMode = NetworkOrphaned.Host, OwnerTransfer = OwnerTransfer.Fixed, StartEnabled = true } );
		}
		if ( old.IsValid() ) { old.IsClaimed = false; old.ClaimedBy = default; }
		ShipGranted( go, index, kind );
	}

	/// <summary>Owner: the host made us a ship (<see cref="RequestShip"/>). Take it over the way the request meant.</summary>
	[Rpc.Owner]
	void ShipGranted( GameObject shipObject, int index, ShipRequest kind )
	{
		var ship = shipObject?.GetComponent<Ship>();
		if ( !ship.IsValid() ) return;
		var interior = ship.GetComponentInChildren<ShipInterior>();

		if ( kind == ShipRequest.Sandbox )
		{
			var oldFlown = Ship;
			CarryOver( oldFlown, ship );
			Possess( ship );
			CurrentShipIndex = index;
			oldFlown?.GameObject.Destroy();
			return;
		}

		var old = HomeShip;
		bool wasFlying = Ship.IsValid();
		CarryOver( old, ship );
		if ( wasFlying ) Release();
		var oldCharacter = Character;

		HomeShip = ship;
		ship.RespawnAfterDeath = false;
		ship.Destroyed += OnHomeShipDestroyed;
		CurrentShipIndex = index;
		if ( !interior.IsValid() )
		{
			Log.Warning( $"{ship.GameObject.Name} has no ShipInterior - flying it instead of walking." );
			Possess( ship );
		}
		else
		{
			Character = PlayerCharacter.Create( this, interior );
			if ( wasFlying ) { _helmAfterSwap = ship.GetComponentInChildren<Helm>(); _sinceSwap = 0f; }   // see OnUpdate
		}

		// The character we had (on the old ship, or at the station when we had no ship) is replaced by the new one.
		if ( oldCharacter.IsValid() && oldCharacter != Character ) oldCharacter.GameObject.Destroy();
		if ( old.IsValid() && old != ship ) old.GameObject.Destroy();
	}

	Helm _helmAfterSwap;
	TimeSince _sinceSwap;

	/// <summary>Owner: keep flight settings and momentum when swapping from <paramref name="from"/> to <paramref name="to"/>.</summary>
	static void CarryOver( Ship from, Ship to )
	{
		if ( !from.IsValid() ) return;
		to.Mode = from.Mode;
		to.FlightAssist = from.FlightAssist;
		to.SetMotion( from.Velocity, from.YawRate );
	}

	void OnHomeShipDestroyed( Ship ship )
	{
		if ( ship == HomeShip ) Die();
	}

	/// <summary>The character's health hit zero: knocked out if it happened aboard someone else's ship
	/// (<see cref="KnockOut"/>), otherwise a normal death.</summary>
	public void OnCharacterKilled()
	{
		// Same rule the host used to settle the cost (PlayerInventory.HostCharacterKilled); this just plays it out.
		if ( PlayerInventory.KnockOutShip( Character, HomeShip ) is Ship ship )
		{
			KnockOut( ship );
			return;
		}
		Die( shipLost: false );
	}

	/// <summary>
	/// Killed aboard an NPC ship: softer than death. What you carried goes into that ship's hold (what doesn't fit floats
	/// outside its hull); you wake up at your own ship's spawn point at full health. Your ship and its fitted modules are
	/// untouched. The captain heals and goes back to the helm (with your stuff aboard).
	/// </summary>
	void KnockOut( Ship ship )
	{
		var ch = Character;

		if ( Inventory is not null ) Inventory.IsOpen = false;
		GetComponent<Wanted>()?.Clear();   // knocked out counts as dying: the wanted level goes
		ch.MoveAboard( HomeShip );   // the host already moved our gear and healed us
		ship.GetComponent<Boardable>()?.CaptainStandDown();
		Toast.Warn( "Knocked out - your gear is in their hold" );
	}

	[Sync] public bool IsDead { get; private set; }
	[Property] public float RespawnDelay { get; set; } = 4f;
	public float RespawnIn => IsDead ? MathF.Max( 0f, _respawnAt ) : 0f;
	TimeUntil _respawnAt;

	/// <summary>Player death with the home ship destroyed: see <see cref="Die(bool)"/>.</summary>
	public virtual void Die() => Die( shipLost: true );

	/// <summary>
	/// Player death. Of everything you carried, 40% is destroyed and the rest scatters as pickups where you died
	/// (<see cref="CargoLoss"/>). You respawn with the starter kit after <see cref="RespawnDelay"/>: aboard your home ship
	/// if you still have one, otherwise at the starter station (or, without one, in a fresh starter ship).
	/// <paramref name="shipLost"/> (the home ship was destroyed): the ship is gone for good, its fitted modules scatter
	/// with your cargo. Any death clears <see cref="Wanted"/>. Killed on foot (aboard, at a station, on
	/// a spacewalk), the ship survives and waits for you.
	/// Later: ship insurance to buy the lost ship back.
	/// </summary>
	public void Die( bool shipLost )
	{
		if ( IsDead || IsProxy ) return;
		IsDead = true;
		_respawnAt = RespawnDelay;

		var ship = HomeShip;
		var ch = Character;
		// The host already emptied our pockets (and the lost ship's modules, fuel and hold) when it killed us:
		// PlayerInventory.HostCharacterKilled / HostShipLost. Here we only play the death out.

		GetComponent<Wanted>()?.Clear();   // any death wipes the wanted level
		if ( Ship.IsValid() ) Release();
		ch?.GameObject.Destroy();
		Character = null;
		if ( Inventory is not null ) { Inventory.IsOpen = false; Inventory.ActiveHotbar = -1; }   // wake up unarmed

		if ( shipLost )
		{
			if ( ship.IsValid() && !ship.IsDead ) Effects.Explosion( Scene, ship.WorldPosition, ship.Radius * 2.5f );
			ship?.GameObject.Destroy();
			HomeShip = null;
			Toast.Warn( "You died - your ship is lost and some of your cargo is scattered" );
		}
		else Toast.Warn( ship.IsValid() ? "You died - you'll wake up aboard your ship" : "You died - some of your cargo is scattered" );
	}

	void Respawn()
	{
		IsDead = false;   // the starter kit was given by the host with the death drop
		if ( HomeShip.IsValid() && !HomeShip.IsDead && HomeShip.GetComponentInChildren<ShipInterior>() is ShipInterior interior )
			Character = PlayerCharacter.Create( this, interior );
		else if ( SpawnAtHouse() ) { }
		else if ( (StartStation.IsValid() ? StartStation : StartStation = SpaceGameManager.StationStartFor( Scene )).IsValid() )
			SpawnAtStation();   // (its sector may have unloaded while you were away: StationStartFor loads it again)
		else
			SpawnHomeShip( Math.Clamp( StartingShip - 1, 0, ShipPrefabs.Count - 1 ) );
	}

	/// <summary>Character takes the helm. The host decides (<see cref="RequestHelm"/>): it claims an unclaimed ship for you
	/// (the first one you fly is yours) and hands you ownership, so your machine simulates it. Then, on your machine, the
	/// pilot possesses the ship and the character is put away (<see cref="HelmGranted"/>). Offline it all happens at once.</summary>
	public void TakeHelm( Helm helm )
	{
		if ( !helm.IsValid() || !Character.IsValid() ) return;
		RequestHelm( helm.GameObject );
	}

	/// <summary>Why connection <paramref name="who"/> can't take <paramref name="ship"/>'s helm, or null if they can.</summary>
	string HelmRefusal( Ship ship, Guid who )
	{
		if ( !ship.IsValid() || ship.IsDead || ship.IsStatic ) return "You can't fly that";
		var ch = Net.CharacterOf( Scene, who );
		if ( !ch.IsValid() || ch.IsEva || ch.Ship != ship ) return "You need to be aboard";
		if ( ship.GetComponent<ShipOrder>() is ShipOrder order && order.Pending ) return order.IsFor( who ) ? "Hold on - the shipyard's finishing the paperwork" : "Locked - this isn't your ship";
		if ( ship.IsClaimed ) return ship.ClaimedBy == who ? null : "Locked - this isn't your ship";
		if ( !UnclaimedShip.Is( ship ) ) return "Locked - this isn't your ship";
		if ( Scene.GetAllComponents<Ship>().Any( s => s != ship && s.IsClaimedBy( who ) && !s.IsDead ) ) return "You already have a ship";
		return null;
	}

	/// <summary>Host: check the helm request, claim the ship if it's unclaimed, and give the caller ownership of it.</summary>
	[Rpc.Host]
	void RequestHelm( GameObject helmObject )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var who = Net.CallerId;
		var ship = helmObject?.GetComponent<Helm>()?.Ship;
		if ( HelmRefusal( ship, who ) is string why ) { HelmRefused( why ); return; }

		bool claim = !ship.IsClaimed;
		if ( claim ) { ship.IsClaimed = true; ship.ClaimedBy = who; }
		if ( Networking.IsActive && ship.Network.OwnerId != who && Rpc.Caller is Connection caller )
		{
			ship.GameObject.Network.SetOwnerTransfer( OwnerTransfer.Fixed );   // only the host moves it from now on
			ship.GameObject.Network.AssignOwnership( caller );
		}
		HelmGranted( helmObject, claim );
	}

	[Rpc.Owner]
	void HelmGranted( GameObject helmObject, bool claimed )
	{
		var helm = helmObject?.GetComponent<Helm>();
		if ( !helm.IsValid() || !Character.IsValid() ) return;
		if ( claimed || !HomeShip.IsValid() ) AdoptHomeShip( helm.Ship, announce: claimed );
		Possess( helm.Ship );
		Character.SetOnFoot( false );
	}

	[Rpc.Owner]
	void HelmRefused( string why ) => Toast.Warn( why );

	// ───────────────────────────── Shipyard ─────────────────────────────

	/// <summary>
	/// Host: buy ship prefab <paramref name="index"/> at the <see cref="ShipyardTrader"/> <paramref name="shipyardObject"/>. The
	/// caller must be standing at it. Price = the ship's <see cref="Ship.Price"/> minus the trade-in for the ship they own now
	/// (<see cref="ShipyardTrader.TradeInFor"/>). The ship is parked, fuelled and fitted on a free pad of that station's docks
	/// with a <see cref="ShipOrder"/>, host-owned until they take its helm. One order at a time.
	/// </summary>
	[Rpc.Host]
	public void RequestBuyShip( GameObject shipyardObject, int index )
	{
		if ( !Net.CallerOwns( this ) ) return;
		var who = Net.CallerId;
		var yard = shipyardObject?.GetComponent<ShipyardTrader>();
		var prefab = ShipPrefabs.ElementAtOrDefault( index );
		var listing = prefab.IsValid() && prefab.GetComponent<Ship>() is Ship s && s.Price > 0 ? new ShipyardTrader.Listing( index, prefab, s ) : null;
		var ch = Net.CharacterOf( Scene, who );
		var inv = Inventory;
		if ( !yard.IsValid() || listing is null || inv is null ) return;
		if ( !ch.IsValid() || ch.IsEva || ch.Ship != yard.Station || Net.Distance2D( ch.WorldPosition, yard.WorldPosition ) > yard.Range * 2f ) { inv.Notify( "Walk up to the shipyard", true ); return; }
		if ( yard.WhyNot( this, listing ) is string why ) { inv.Notify( why, true ); return; }

		var station = yard.Station;
		var owned = ShipyardTrader.OwnedShip( this );
		int tradeIn = ShipyardTrader.TradeInFor( this );
		int cost = Math.Max( 0, listing.Price - tradeIn );
		if ( DockZone.FreePad( station, yard.WorldPosition ) is not (DockZone dock, Vector3 pad) ) { inv.Notify( "No free pads", true ); return; }

		var go = prefab.Clone( pad.WithZ( station.WorldPosition.z ), Rotation.FromYaw( dock.WorldRotation.Yaw() ) );
		go.Name = $"{prefab.Name} (bought, {Rpc.Caller?.DisplayName ?? "Local"})";
		var ship = go.GetComponent<Ship>();
		if ( !ship.IsValid() || !go.GetComponentInChildren<ShipInterior>().IsValid() ) { go.Destroy(); inv.Notify( "That ship can't be sold", true ); return; }
		ship.RespawnAfterDeath = false;
		UnclaimedShip.Fit( ship );
		var order = go.Components.Create<ShipOrder>();
		order.Buyer = who;
		order.TradeIn = tradeIn > 0 ? owned?.GameObject : null;
		order.Where = dock.DisplayName;
		order.StationName = station.DisplayName;
		if ( Networking.IsActive )
		{
			go.NetworkSpawn();
			go.Network.SetOwnerTransfer( OwnerTransfer.Fixed );   // only the host hands it out
			go.Network.SetOrphanedMode( NetworkOrphaned.Host );
		}

		inv.AddCredits( -cost );
		var paid = tradeIn > 0 ? $"{cost:N0} CR after trading in your {owned.DisplayName}" : $"{cost:N0} CR";
		inv.Notify( $"Bought a {ship.DisplayName} for {paid} - it's waiting at {dock.DisplayName}" );
	}

	/// <summary>Owner: the ship we bought is ours now (<see cref="ShipOrder"/>, on boarding it). It becomes the home ship; the
	/// one we traded in (if we own its object) is removed.</summary>
	[Rpc.Owner]
	public void ShipDelivered( GameObject shipObject, GameObject tradeInObject )
	{
		var ship = shipObject?.GetComponent<Ship>();
		if ( !ship.IsValid() ) return;
		var old = HomeShip;
		if ( old.IsValid() && old != ship )
		{
			old.Destroyed -= OnHomeShipDestroyed;
			HomeShip = null;
		}
		AdoptHomeShip( ship, announce: true );
		if ( tradeInObject.IsValid() && !tradeInObject.IsProxy ) tradeInObject.Destroy();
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
		RequestShip( index, ShipRequest.Sandbox );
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
