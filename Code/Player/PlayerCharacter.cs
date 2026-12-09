using System;

namespace SpaceBox;

/// <summary>
/// The player's body. Two states:
///  - Inside a ship (on foot): Hotline Miami style - WASD relative to the screen, always facing the mouse,
///    no momentum. A child of the ship, moving in its local space (walls from <see cref="ShipInterior"/>).
///  - Spacewalk (EVA), out through an <see cref="Airlock"/>: free in world space with a little jetpack drift,
///    tethered to your ship, able to use the Hand Miner on asteroids, and able to be shot.
/// Created by <see cref="PlayerPilot"/>; hidden while its player is at the helm.
/// The body, interior walking, health and the hit test live in <see cref="CharacterBase"/>.
/// </summary>
[Title( "Player Character" ), Category( "SpaceBox" ), Icon( "directions_walk" )]
public class PlayerCharacter : CharacterBase
{
	/// <summary>The character controlled by this machine.</summary>
	public static PlayerCharacter Local { get; private set; }

	[Property, Group( "Spacewalk" )] public float EvaMaxSpeed { get; set; } = 420f;
	[Property, Group( "Spacewalk" )] public float EvaAcceleration { get; set; } = 900f;
	/// <summary>How quickly drift dies off when you let go (per second). Low = floaty.</summary>
	[Property, Group( "Spacewalk" )] public float EvaDrag { get; set; } = 1.6f;
	/// <summary>Max distance from the ship's airlock. Set so the ship stays on screen.</summary>
	[Property, Group( "Spacewalk" )] public float TetherLength { get; set; } = 1500f;

	[Property, Group( "Hand Miner" )] public float MinerRange { get; set; } = 650f;
	/// <summary>Rock per second.</summary>
	[Property, Group( "Hand Miner" )] public float MinerRate { get; set; } = 0.85f;

	public PlayerPilot Player { get; private set; }

	[Sync] public bool IsOnFoot { get; private set; } = true;

	/// <summary>The interactable the HUD should prompt for (nearest usable one in range).</summary>
	public Interactable Focus { get; private set; }
	/// <summary>How far through holding E on a hold-to-use <see cref="Focus"/> (0..1, see <see cref="Interactable.HoldTime"/>).</summary>
	public float HoldProgress { get; private set; }
	Interactable _holding;

	/// <summary>Trader whose window is open.</summary>
	public Trader OpenTrader { get; set; }

	/// <summary>Mission broker whose quest board is open.</summary>
	public QuestBoard OpenQuestBoard { get; set; }

	/// <summary>The shipyard window (PlayerHud draws it), if open.</summary>
	public ShipyardTrader OpenShipyard { get; set; }

	/// <summary>The blackjack table (PlayerHud draws it), if you're sitting at one.</summary>
	public BlackjackDealer OpenBlackjack { get; set; }

	/// <summary>The black market dealer whose shop is open (PlayerHud draws it), if any.</summary>
	public BlackMarketDealer OpenDealer { get; set; }

	/// <summary>The computer (station or ship) whose screen is up (PlayerHud draws it), if any. Keys go to the computer while it is.</summary>
	public Computer OpenComputer { get; set; }

	/// <summary>The local station map (M) is up (PlayerHud draws <see cref="StationMap"/>). WASD pans it instead of walking.</summary>
	public bool MapOpen { get; set; }

	/// <summary>On foot inside a station (an interior made of <see cref="StationSection"/>s): the only place the map works.</summary>
	public bool OnStation => IsOnFoot && !IsEva && Interior.IsValid() && Interior.Sections.Count > 0 && Ship.IsValid() && !Ship.IsDead && Health > 0f;

	/// <summary>The face-to-face conversation you're in (DialoguePanel draws it), if any. You're held in place facing the NPC
	/// and the number keys pick answers.</summary>
	public DialogueSession Talk { get; private set; }
	public bool InConversation => Talk is not null;

	/// <summary>A full-screen menu (quest board, shipyard, computer, map) is open: no aiming or using the held item.</summary>
	public bool MenuOpen => InConversation || OpenQuestBoard is not null || OpenShipyard is not null || OpenBlackjack is not null || OpenDealer is not null || OpenComputer is not null || MapOpen;

	/// <summary>The computer screen or the map has the keyboard: no walking, hotbar or Use key.</summary>
	public bool Typing => OpenComputer is not null || MapOpen || InConversation;

	/// <summary>Close every window and menu except <paramref name="except"/>.</summary>
	public void CloseMenus( object except = null )
	{
		if ( OpenTrader != except ) OpenTrader = null;
		if ( OpenBench != except ) OpenBench = null;
		if ( OpenQuestBoard != except ) OpenQuestBoard = null;
		if ( OpenShipyard != except ) OpenShipyard = null;
		if ( OpenBlackjack != except ) OpenBlackjack = null;
		if ( OpenDealer != except ) OpenDealer = null;
		if ( OpenComputer != except ) OpenComputer = null;
		if ( Talk is not null && Talk != except ) EndConversation();
	}

	// ───────────────────────────── Conversations ─────────────────────────────

	/// <summary>Start talking to <paramref name="npc"/> (its Talk prompt): close everything else, ask the host to hold the
	/// NPC, and put up the conversation. Does nothing if it has nothing to say.</summary>
	public void StartConversation( NpcCharacter npc )
	{
		if ( InConversation || !npc.IsValid() ) return;
		var session = DialogueSession.Begin( this, npc );
		if ( session is null ) { Toast.Show( $"{Dialogue.NameOf( npc )} has nothing to say" ); return; }
		CloseMenus();
		MapOpen = false;
		OpenCargo = null;
		if ( Player?.Inventory is PlayerInventory inv ) inv.IsOpen = false;
		Talk = session;
		Player?.Inventory?.RequestTalk( npc.GameObject, true );
	}

	/// <summary>Leave the conversation (the host lets the NPC go).</summary>
	public void EndConversation()
	{
		if ( Talk is null ) return;
		var npc = Talk.Npc;
		Talk.End();
		Talk = null;
		if ( npc.IsValid() ) Player?.Inventory?.RequestTalk( npc.GameObject, false );
	}

	/// <summary>Each frame in a conversation: end it if it's over or broken off (NPC hurt, dead, gone; you hurt, dead, moved
	/// elsewhere), else face the NPC.</summary>
	void UpdateConversation()
	{
		if ( Talk is null ) return;
		var npc = Talk.Npc;
		bool broken = Talk.Ended || !npc.IsValid() || npc.IsDead || npc.Ship != Ship || IsEva || Health <= 0f || !IsOnFoot
			|| (Talk.Age > 1.5f && !npc.CanTalk && Talk.Node?.Choices.Count > 0)   // on a last line (e.g. "Right, that's it!") you still read it
			|| (new Vector2( npc.LocalPosition.x - LocalPosition.x, npc.LocalPosition.y - LocalPosition.y )).Length > 400f;
		if ( broken ) { EndConversation(); return; }
		Talk.Tick();

		// Keys (ignoring the E that opened it): Escape leaves, Space / E / Enter go on, 1-9 answer. Clicks are DialoguePanel's.
		if ( Talk.Age > 0.25f )
		{
			if ( Input.EscapePressed ) { Input.EscapePressed = false; EndConversation(); return; }
			if ( Input.Keyboard.Pressed( "space" ) || Input.Keyboard.Pressed( "enter" ) || InputActions.Pressed( "Use", "e" ) )
			{
				if ( Talk.Options.Count == 1 && !Talk.Typing ) Talk.Choose( 0 );   // a lone "[Leave]" / answer: just go on
				else Talk.Advance();
			}
			for ( int i = 0; i < 9; i++ )
				if ( Input.Keyboard.Pressed( (i + 1).ToString() ) ) { Talk.Choose( i ); break; }
		}
		var to = new Vector2( npc.LocalPosition.x - LocalPosition.x, npc.LocalPosition.y - LocalPosition.y );
		if ( to.LengthSquared > 1f )
			LocalRotation = Rotation.Slerp( LocalRotation, Rotation.FromYaw( MathF.Atan2( to.y, to.x ).RadianToDegree() ), MathF.Min( 1f, Time.Delta * 10f ) );
	}

	/// <summary>Smeltery / Crafting Station whose window is open.</summary>
	public CraftingBench OpenBench { get; set; }

	/// <summary>Cargo hold whose Cargo window is open (the hold's grid next to your inventory).</summary>
	public CargoHold OpenCargo { get; private set; }

	public BuildMode Build => GetComponent<BuildMode>();

	/// <summary>Asteroid the hand miner is pointing at (for the HUD).</summary>
	public Mineable AimedMineable { get; private set; }

	/// <summary>0..1, how hard the tether is pulling (for the HUD).</summary>
	public float TetherStrain { get; private set; }

	/// <summary>For automated tests: when set, replaces WASD (x = right, y = up, screen-relative, -1..1).</summary>
	public Vector2? ScriptedMove { get; set; }
	/// <summary>For automated tests: when set, replaces the mouse aim point and left button (hand miner).</summary>
	public Vector3? ScriptedAim { get; set; }
	public bool ScriptedUse { get; set; }
	/// <summary>For automated tests: when set, replaces the sprint key (Shift).</summary>
	public bool? ScriptedSprint { get; set; }

	/// <summary>World velocity (spacewalk).</summary>
	public Vector3 EvaVelocity { get; private set; }

	public override Vector3 WorldVelocity => IsEva ? EvaVelocity : base.WorldVelocity;

	static readonly string[] HotbarActions = { "Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6" };

	GameObject _tether, _beam;
	/// <summary>Your own ship's airlock: the tether is always anchored here.</summary>
	Airlock _airlock;

	/// <param name="at">Ship-local spot to start at (else the interior's spawn point). Set before the network spawn, so the
	/// host's motion check never sees a jump from the spawn point.</param>
	public static PlayerCharacter Create( PlayerPilot player, ShipInterior interior, Vector3? at = null )
	{
		var ship = interior.Ship;
		var go = new GameObject( interior.GameObject, true, "Character" );   // under the interior, like EnterShip (see there)
		go.Flags |= GameObjectFlags.NoInterpolation; // moved every frame; never smoothed

		var c = go.Components.Create<PlayerCharacter>();
		c.Player = player;
		c.Ship = ship;
		c.Interior = interior;

		c.CreateBody();
		c.Wear( AvatarOutfit, 0 );   // the player's own s&box avatar (owned items only; nothing is downloaded)

		go.Components.Create<BuildMode>();
		go.Components.Create<NetParent>();   // its parent (a station) may not be built yet on a joining client

		if ( at is Vector3 spot ) go.LocalPosition = spot;

		if ( Networking.IsActive ) go.NetworkSpawn( Connection.Local );

		if ( at is not null ) { }
		else if ( interior.SpawnPoint.IsValid() ) c.PlaceAt( interior.SpawnPoint );
		else go.LocalPosition = new Vector3( 0, 0, interior.FloorHeight );

		c.Health = c.MaxHealth;
		c.SetOnFoot( true );
		return c;
	}

	protected override void OnStart()
	{
		if ( !IsProxy ) Local = this;
	}

	protected override void OnDestroy()
	{
		_tether?.Destroy();
		_beam?.Destroy();
		if ( Local == this )
		{
			if ( Interior.IsValid() ) Interior.SetLocalViewInside( false );
			Local = null;
		}
	}

	/// <summary>On foot = visible and walking; off = at the helm (hidden, frozen).</summary>
	public void SetOnFoot( bool onFoot )
	{
		IsOnFoot = onFoot;
		if ( !onFoot ) { OpenBench = null; OpenCargo = null; if ( Build?.IsActive == true ) Build.Toggle(); }
		LocalVelocity = Vector2.Zero;
		Focus = null;
		if ( Body.IsValid() ) Body.Enabled = onFoot;
		if ( !IsProxy ) Interior?.SetLocalViewInside( onFoot && !IsEva );
	}

	// ───────────────────────────── Spacewalk ─────────────────────────────

	/// <summary>Out through an airlock (your ship's or a station's): un-parent and float just outside the hull.
	/// You stay tethered to your own ship.</summary>
	public void StartSpacewalk( Airlock airlock )
	{
		if ( IsEva || !airlock.IsValid() ) return;

		// Parked in a station dock: step straight off onto the dock floor, no spacewalk.
		if ( airlock.DockedStation is DockZone dock )
		{
			MoveAboard( dock.Station, dock.Entry );
			return;
		}

		// A dock's airlock with your home ship (or, with none, an unclaimed one) parked in that dock: walk straight aboard it.
		if ( airlock.ShipInMyDock( this ) is Ship parked )
		{
			MoveAboard( parked, parked.GetComponentInChildren<Airlock>()?.GameObject );
			return;
		}
		var outside = airlock.OutsidePoint;
		var leaving = airlock.Ship;
		Interior.SetLocalViewInside( false );
		OpenTrader = null; OpenBench = null; OpenCargo = null; OpenQuestBoard = null; OpenShipyard = null; OpenBlackjack = null; OpenDealer = null; OpenComputer = null;

		// Outside, you belong to (and are tethered to) your own ship.
		var home = Player?.HomeShip;
		if ( home.IsValid() && home.GetComponentInChildren<ShipInterior>() is ShipInterior homeInterior )
		{
			Ship = home; Interior = homeInterior;
			_airlock = home.GetComponentInChildren<Airlock>() ?? airlock;
		}
		else _airlock = airlock;

		GameObject.SetParent( null, true );
		WorldPosition = outside;
		WorldRotation = Rotation.LookAt( (outside - leaving.WorldPosition).WithZ( 0 ) );
		EvaVelocity = Vector3.Zero;
		IsEva = true;
	}

	/// <summary>In through an airlock (your ship or a station), standing at it inside.</summary>
	public void EnterShip( Airlock airlock )
	{
		if ( !IsEva || !airlock.IsValid() ) return;
		var interior = airlock.Ship?.GetComponentInChildren<ShipInterior>();
		if ( !interior.IsValid() ) return;
		IsEva = false;
		Ship = airlock.Ship; Interior = interior;
		// Parent to the interior (a child of the ship at its origin, so local = ship-local), not the ship root: a client may
		// only parent its networked character under a networked object it controls, and someone else's ship root is one.
		GameObject.SetParent( Interior.GameObject, false );
		PlaceAt( airlock.GameObject );
		_tether?.Destroy(); _tether = null;
		_beam?.Destroy(); _beam = null;
	}

	/// <summary>Put the character aboard <paramref name="ship"/> on foot, standing at <paramref name="marker"/> (default: the
	/// interior's spawn point), from wherever they are (another ship, a spacewalk). Used when you're knocked out aboard an
	/// NPC ship and wake up in your own.</summary>
	public void MoveAboard( Ship ship, GameObject marker = null )
	{
		var interior = ship.IsValid() ? ship.GetComponentInChildren<ShipInterior>() : null;
		if ( !interior.IsValid() ) return;
		if ( Interior.IsValid() && !IsProxy ) Interior.SetLocalViewInside( false );
		OpenTrader = null; OpenBench = null; OpenCargo = null; OpenQuestBoard = null; OpenShipyard = null; OpenBlackjack = null; OpenDealer = null; OpenComputer = null;
		IsEva = false;
		EvaVelocity = Vector3.Zero;
		Ship = ship; Interior = interior;
		GameObject.SetParent( interior.GameObject, false );   // see EnterShip
		_tether?.Destroy(); _tether = null;
		_beam?.Destroy(); _beam = null;
		_airlock = null;
		var at = marker.IsValid() ? marker : interior.SpawnPoint;
		if ( at.IsValid() ) PlaceAt( at );
		else LocalPosition = new Vector3( 0, 0, interior.FloorHeight );
		SetOnFoot( true );
	}

	/// <summary>Test hook: be aboard <paramref name="ship"/> as if you'd come in through its airlock.</summary>
	public void TeleportAboard( Ship ship ) => MoveAboard( ship, ship?.GetComponentInChildren<Airlock>()?.GameObject );

	// ───────────────────────────── Cargo window ─────────────────────────────

	/// <summary>Open the Cargo window on a hold (and the inventory beside it). <see cref="CargoHold.Interact"/> checks it may.</summary>
	public void OpenCargoHold( CargoHold hold )
	{
		OpenCargo = hold;
		OpenBench = null; OpenTrader = null; OpenQuestBoard = null; OpenShipyard = null; OpenBlackjack = null; OpenDealer = null; OpenComputer = null;
		if ( Player?.Inventory is PlayerInventory inv ) inv.IsOpen = true;
	}

	public void CloseCargo()
	{
		if ( OpenCargo is null ) return;
		OpenCargo = null;
		if ( Player?.Inventory is PlayerInventory inv ) inv.IsOpen = false;
	}

	// ───────────────────────────── Health ─────────────────────────────

	// The damage rule is CharacterBase's: on a spacewalk anything hurts you; inside, only hand weapons fired aboard the same ship.

	/// <summary>At the helm you're hidden and seated: shots pass you by.</summary>
	public override bool CanBeShot => IsOnFoot && Health > 0f;

	protected override void OnDamaged( float amount, GameObject attacker, ItemDefinition weapon )
	{
		if ( InConversation ) EndConversation();   // a hit breaks off any conversation

		// Screen shake: the weapon's own HitShake (split over a shotgun's pellets), else a guess from the damage.
		float trauma = weapon is not null
			? weapon.HitShake / Math.Max( 1, weapon.Pellets )
			: Math.Clamp( 0.15f + amount * 0.015f, 0f, 0.8f );
		CameraShake.AddTrauma( trauma );
		// ...and a shove away from whoever did it.
		if ( attacker.IsValid() ) CameraShake.Kick( WorldPosition - attacker.WorldPosition, trauma );
	}

	protected override void OnKilled( GameObject attacker ) => Player?.OnCharacterKilled();

	/// <summary>The host settles the cost of dying (the drop, or a knock-out) before our machine plays it out.</summary>
	protected override void OnHostKilled( GameObject attacker ) => Net.InventoryOf( Scene, Network.OwnerId )?.HostCharacterKilled( this );

	// ───────────────────────────── Armor ─────────────────────────────

	PlayerInventory _ownerInventory;

	/// <summary>Our player's inventory: its armor slots are what we wear. Every machine has the mirror (or the host's copy).</summary>
	PlayerInventory OwnerInventory
	{
		get
		{
			if ( Player?.Inventory is PlayerInventory own && own.IsValid() ) return own;
			if ( !_ownerInventory.IsValid() ) _ownerInventory = Net.InventoryOf( Scene, Network.OwnerId );
			return _ownerInventory;
		}
	}

	public override IEnumerable<ItemDefinition> WornArmor => OwnerInventory?.WornArmor ?? Enumerable.Empty<ItemDefinition>();

	public override float ArmorProtection => OwnerInventory?.ArmorProtection ?? 0f;

	// ───────────────────────────── Host: speed and boarding checks ─────────────────────────────

	MotionCheck _motion;
	Ship _expectAboard;

	/// <summary>Host: we're about to move this character aboard <paramref name="ship"/> ourselves (a knock-out wakes you
	/// in your home ship), so don't treat that as a cheat.</summary>
	internal void ExpectAboard( Ship ship ) => _expectAboard = ship;

	RealTimeUntil _adminGrace;

	/// <summary>Owner, before an admin move (editor numpad keys, tests) that puts the character anywhere: on a client, ask
	/// the host to let the next moves through (its checks would send us back) and to load <paramref name="sector"/>, so it
	/// can place us there.</summary>
	public void AllowAdminMove( SectorDefinition sector )
	{
		if ( Networking.IsActive && !Networking.IsHost ) HostAllowAdminMove( sector?.ResourcePath );
	}

	[Rpc.Host]
	void HostAllowAdminMove( string sectorPath )
	{
		if ( !Game.IsEditor || Rpc.Caller?.Id != Network.OwnerId ) return;   // admin keys are for the editor's host only
		var sector = SectorStreamer.Sectors.FirstOrDefault( s => s.ResourcePath == sectorPath );
		if ( sector is not null ) SectorStreamer.Of( Scene )?.Ensure( sector );
		_adminGrace = 2f;
	}

	/// <summary>Host, for another player's character: did it move faster than a person can, or change ship without going
	/// through a door (see <see cref="MotionCheck"/>, <see cref="BoardingAllowed"/>)?
	/// Aboard: walking or sprinting, or the elevator's top speed along an elevator track. On a spacewalk: jetpack plus being
	/// dragged by the tether, and never further from your ship than the tether reaches.</summary>
	void CheckMotion()
	{
		_motion ??= new MotionCheck();
		if ( _adminGrace > 0f ) { _motion.Reset(); return; }
		var home = Scene.GetAllComponents<Ship>().FirstOrDefault( s => s.IsClaimedBy( Network.OwnerId ) && !s.IsDead );
		MotionCheck.Verdict verdict;
		if ( IsEva )
		{
			if ( MotionCheck.Enabled && home.IsValid() && Net.Distance2D( WorldPosition, home.WorldPosition ) > TetherLength + home.Radius + 600f )
			{
				_motion.Reset();
				var airlock = home.GetComponentInChildren<Airlock>();
				PullBack( airlock.IsValid() ? airlock.OutsidePoint : home.WorldPosition, null );
				MotionCheck.Warn( GameObject, "spacewalker", "beyond the tether" );
				return;
			}
			float drag = home.IsValid() ? home.Speed : 0f;
			verdict = _motion.Check( GameObject, true, ( a, b ) => EvaMaxSpeed + drag, 120f, BoardingAllowed );
		}
		else
		{
			var lifts = Interior.IsValid() ? Interior.MovingWallsOf<HorizontalElevator>().ToList() : null;
			verdict = _motion.Check( GameObject, false, ( a, b ) =>
			{
				var lift = lifts?.FirstOrDefault( e => e.OnTrack( new Vector2( a.x, a.y ) ) && e.OnTrack( new Vector2( b.x, b.y ) ) );
				return lift.IsValid() ? MathF.Max( SprintSpeed, lift.TopSpeed ) : SprintSpeed;
			}, 60f, BoardingAllowed );
		}

		if ( verdict == MotionCheck.Verdict.TooFast )
		{
			PullBack( _motion.Good, _motion.Frame is Scene ? null : _motion.Frame );   // the world goes as null
			MotionCheck.Warn( GameObject, "character" );
		}
		else if ( verdict == MotionCheck.Verdict.BadFrameChange )
		{
			// Back aboard the ship it came from, where it was. From a spacewalk, back aboard your own ship.
			var from = ShipOfFrame( _motion.Frame );
			if ( from.IsValid() ) SendBack( from.GameObject, _motion.Good, true );
			else if ( home.IsValid() ) SendBack( home.GameObject, default, false );
			MotionCheck.Warn( GameObject, "character", "changed ship without going through a door" );
		}

		CheckHouses();
	}

	StationHouse _inHouse;
	float _housesQuiet;

	/// <summary>Host: never into a locked house from outside. On the player's own machine the doorway is a wall
	/// (<see cref="HouseLocks"/>); this catches a client that walks through anyway and puts them back out on the street.
	/// Someone already inside when a house locks may stay (and leave).</summary>
	void CheckHouses()
	{
		if ( IsEva || !Interior.IsValid() || HouseLocks.Of( Scene ) is not HouseLocks locks ) return;
		if ( _housesQuiet > 0f ) { _housesQuiet -= Time.Delta; return; }
		var house = locks.HouseAt( Interior, new Vector2( LocalPosition.x, LocalPosition.y ) );
		if ( house.IsValid() && house != _inHouse && !locks.Allows( house, this ) )
		{
			var outside = house.OutsidePoint();
			SendBack( Ship.GameObject, new Vector3( outside.x, outside.y, Interior.FloorHeight ), true );
			MotionCheck.Warn( GameObject, "character", $"walked into {house.DisplayName}, which is locked to them" );
			_motion?.Reset();
			_housesQuiet = 1f;      // give the move time to arrive
			house = null;
		}
		_inHouse = house;
	}

	static Ship ShipOfFrame( GameObject frame ) => frame is null || frame is Scene ? null : frame.GetComponentInParent<Ship>();

	/// <summary>
	/// Host: was moving from (<paramref name="oldFrame"/>, <paramref name="oldLocal"/>) to (<paramref name="newFrame"/>,
	/// <paramref name="newLocal"/>) a real way between ships? Every one goes through a door:
	/// <list type="bullet">
	/// <item>out of an airlock onto a spacewalk: from the airlock, to its outer door;</item>
	/// <item>in from a spacewalk: from an outer door, to its airlock;</item>
	/// <item>across a dock: from one ship's airlock to the other's airlock or the dock's entry, with the two ships together;</item>
	/// <item>from a dock floor: from a parked ship's outer door, to its airlock.</item>
	/// </list>
	/// Plus a move the host made itself (<see cref="ExpectAboard"/>).
	/// </summary>
	bool BoardingAllowed( GameObject oldFrame, Vector3 oldLocal, GameObject newFrame, Vector3 newLocal )
	{
		var ship0 = ShipOfFrame( oldFrame );
		var ship1 = ShipOfFrame( newFrame );
		if ( _expectAboard.IsValid() && ship1 == _expectAboard ) { _expectAboard = null; return true; }

		var w0 = MotionCheck.ToWorld( oldFrame, oldLocal );
		var w1 = MotionCheck.ToWorld( newFrame, newLocal );
		const float reach = 400f;   // door ranges, plus walking while the change settles
		bool Near( Vector3 a, Vector3 b ) => Net.Distance2D( a, b ) <= reach;
		IEnumerable<Airlock> Locks( Ship s ) => s.IsValid() ? s.GetComponentsInChildren<Airlock>() : Enumerable.Empty<Airlock>();

		if ( ship0.IsValid() && ship0 == ship1 ) return Near( w0, w1 );   // re-parented within one ship: fine if it didn't move
		if ( !ship1.IsValid() ) return Locks( ship0 ).Any( a => Near( w0, a.WorldPosition ) && Near( w1, a.OutsidePoint ) );
		if ( !ship0.IsValid() ) return Locks( ship1 ).Any( a => Near( w0, a.OutsidePoint ) && Near( w1, a.WorldPosition ) );

		// From a station's dock floor in through a parked ship's rear door (Airlock.FromDockFloor).
		if ( ship0.IsStatic && Locks( ship1 ).Any( a => Near( w0, a.OutsidePoint ) && Near( w1, a.WorldPosition ) && a.DockedStation?.Station == ship0 ) )
			return true;

		bool left = Locks( ship0 ).Any( a => Near( w0, a.WorldPosition ) );
		bool arrived = Locks( ship1 ).Any( a => Near( w1, a.WorldPosition ) )
			|| ship1.GetComponentsInChildren<DockZone>().Any( d => d.Entry.IsValid() && Near( w1, d.Entry.WorldPosition ) );
		bool together = Net.Distance2D( ship0.WorldPosition, ship1.WorldPosition ) <= ship0.Radius + ship1.Radius + 1000f;
		return left && arrived && together;
	}

	/// <summary>Owner: the host refused a move; go back to <paramref name="local"/>, in <paramref name="frame"/>'s space
	/// (null = world). Ignored if we've changed frame since (it was measured somewhere we no longer are).</summary>
	[Rpc.Owner]
	void PullBack( Vector3 local, GameObject frame )
	{
		if ( GameObject.Parent != frame && !(frame is null && GameObject.Parent == Scene) ) return;
		LocalPosition = local;
		LocalVelocity = Vector2.Zero;
		EvaVelocity = Vector3.Zero;
	}

	/// <summary>Owner: the host refused a change of ship; back aboard <paramref name="shipObject"/>, at
	/// <paramref name="local"/> if <paramref name="atLocal"/>, else at its spawn point.</summary>
	[Rpc.Owner]
	void SendBack( GameObject shipObject, Vector3 local, bool atLocal )
	{
		var ship = shipObject?.GetComponent<Ship>();
		if ( !ship.IsValid() ) return;
		MoveAboard( ship );
		if ( atLocal ) { LocalPosition = local; LocalVelocity = Vector2.Zero; }
	}

	// ───────────────────────────── Update ─────────────────────────────

	protected override void OnUpdate()
	{
		if ( Net.IsAuthority ) RegenHealth();   // the host heals every player's character
		if ( Net.IsAuthority && IsProxy ) CheckMotion();
		if ( IsProxy ) { ProxyUpdate(); return; }
		UpdateMap();
		if ( !Ship.IsValid() || !Interior.IsValid() ) return;

		if ( Body.IsValid() ) Body.Enabled = IsOnFoot && (IsEva || !Ship.IsDead);

		// Top-down view into the ship while walking inside (idempotent).
		Interior.SetLocalViewInside( IsOnFoot && !IsEva && !Ship.IsDead );


		if ( !IsOnFoot || (!IsEva && Ship.IsDead) ) { if ( InConversation ) EndConversation(); return; }

		float dt = Time.Delta;

		// Hotbar: number keys pick the held item (on foot only - they're not ship controls). Pressing the active slot's
		// key again puts it away (unarmed).
		var inv = Player?.Inventory;
		if ( inv is not null && !Typing )
			for ( int i = 0; i < HotbarActions.Length; i++ )
				if ( Input.Pressed( HotbarActions[i] ) ) inv.ActiveHotbar = inv.ActiveHotbar == i ? -1 : i;

		if ( IsEva ) { EvaMove( dt ); UpdateTether(); }
		else Move( dt );

		// Don't spin around following the mouse while it's busy in the inventory.
		UpdateConversation();
		if ( inv?.IsOpen != true && !MenuOpen ) Aim();
		FindFocus();

		if ( Focus.IsValid() && Focus.HoldTime > 0f )
		{
			// Hold-to-use: fills while E is held on the same thing; letting go or looking away starts over.
			if ( Focus != _holding ) HoldProgress = 0f;
			_holding = Focus;
			if ( !Typing && Focus.CanInteract( this ) && InputActions.Down( "Use", "e" ) )
			{
				HoldProgress += dt / Focus.HoldTime;
				if ( HoldProgress >= 1f ) { HoldProgress = 0f; Focus.Interact( this ); }
			}
			else HoldProgress = 0f;
		}
		else
		{
			_holding = null;
			HoldProgress = 0f;
			if ( Focus.IsValid() && !Typing && InputActions.Pressed( "Use", "e" ) )
			{
				if ( Focus.CanInteract( this ) ) Focus.Interact( this );
				else if ( Focus.Refusal( this ) is string why ) Toast.Warn( why );
			}
		}

		// Bench / trader windows close when you walk away (or go outside, or take the helm).
		bool TooFar( Interactable it ) => IsEva || !it.IsValid() || it.Ship != Ship
			|| (new Vector2( Interior.ToShipLocal( it.GameObject ).Position.x, Interior.ToShipLocal( it.GameObject ).Position.y ) - new Vector2( LocalPosition.x, LocalPosition.y )).Length > it.Range * 1.6f;
		if ( OpenBench is not null && TooFar( OpenBench ) ) OpenBench = null;
		if ( OpenTrader is not null && TooFar( OpenTrader ) ) OpenTrader = null;
		if ( OpenQuestBoard is not null && (TooFar( OpenQuestBoard ) || inv?.IsOpen == true) ) OpenQuestBoard = null;
		if ( OpenQuestBoard is not null && Input.EscapePressed ) { Input.EscapePressed = false; OpenQuestBoard = null; }
		if ( OpenShipyard is not null && (TooFar( OpenShipyard ) || inv?.IsOpen == true) ) OpenShipyard = null;
		if ( OpenShipyard is not null && Input.EscapePressed ) { Input.EscapePressed = false; OpenShipyard = null; }
		if ( OpenBlackjack is not null && (TooFar( OpenBlackjack ) || inv?.IsOpen == true) ) OpenBlackjack = null;
		if ( OpenBlackjack is not null && Input.EscapePressed ) { Input.EscapePressed = false; OpenBlackjack = null; }
		if ( OpenDealer is not null && (TooFar( OpenDealer ) || inv?.IsOpen == true || !OpenDealer.Open) ) OpenDealer = null;
		if ( OpenDealer is not null && Input.EscapePressed ) { Input.EscapePressed = false; OpenDealer = null; }
		if ( OpenComputer is not null && (TooFar( OpenComputer ) || inv?.IsOpen == true) ) OpenComputer = null;
		if ( OpenComputer is not null && Input.EscapePressed ) { Input.EscapePressed = false; OpenComputer = null; }
		// The Cargo window also goes with the inventory (Tab).
		if ( OpenCargo is not null && (TooFar( OpenCargo ) || inv?.IsOpen != true || !OpenCargo.CanOpen( this )) ) OpenCargo = null;

		if ( Build?.IsActive != true && !MenuOpen ) UseHeldItem( dt );
		else UseProgress = 0f;
		Animate();
	}

	/// <summary>M toggles the station map (on foot aboard a station only; elsewhere M does nothing). It closes on Escape,
	/// when you leave the station or die, or when another window opens.</summary>
	void UpdateMap()
	{
		var inv = Player?.Inventory;
		bool otherWindow = OpenComputer is not null || OpenQuestBoard is not null || OpenShipyard is not null || OpenBlackjack is not null || OpenDealer is not null || inv?.IsOpen == true;
		if ( MapOpen && (!OnStation || otherWindow) ) { MapOpen = false; return; }
		if ( MapOpen && Input.EscapePressed ) { Input.EscapePressed = false; MapOpen = false; return; }
		if ( OpenComputer is not null || InConversation || !InputActions.Pressed( "Map", "m" ) ) return;
		if ( MapOpen ) MapOpen = false;
		else if ( OnStation )
		{
			CloseMenus();
			OpenCargo = null;
			if ( inv is not null ) inv.IsOpen = false;
			MapOpen = true;
		}
	}

	Vector2 MoveInput => ScriptedMove ?? (Typing || ShipCamera.DebugActive ? Vector2.Zero : new Vector2( InputActions.Axis( "Left", "Right" ), InputActions.Axis( "Backward", "Forward" ) ));

	Vector3 WishWorld()
	{
		// WASD relative to the screen (use the camera's real orientation so it's right mid-transition).
		var cam = Scene.Camera;
		var up = cam.IsValid() ? cam.WorldRotation.Up.WithZ( 0 ).Normal : Ship.Forward;
		var right = cam.IsValid() ? cam.WorldRotation.Right.WithZ( 0 ).Normal : Ship.Right;
		var move = MoveInput;
		var wish = up * move.y + right * move.x;
		return wish.Length > 1f ? wish.Normal : wish;
	}

	void Move( float dt )
	{
		var wishLocal3 = Ship.WorldRotation.Inverse * WishWorld();
		bool sprint = ScriptedSprint ?? (!Typing && !ShipCamera.DebugActive && InputActions.Down( "Run", "shift" ));
		WalkLocal( new Vector2( wishLocal3.x, wishLocal3.y ), dt, sprint );
	}

	void EvaMove( float dt )
	{
		// Jetpack: accelerate toward the wish velocity, drift when letting go.
		var wish = WishWorld() * EvaMaxSpeed;
		var vel = EvaVelocity;
		if ( wish.LengthSquared > 1f )
		{
			var delta = wish - vel;
			float step = EvaAcceleration * dt;
			vel = delta.Length <= step ? wish : vel + delta.Normal * step;
		}
		else vel *= MathF.Exp( -EvaDrag * dt );

		// Tether: a pull that grows past 75% of its length, plus a hard limit.
		var anchor = _airlock.IsValid() ? _airlock.OutsidePoint : Ship.WorldPosition;
		var fromAnchor = (WorldPosition - anchor).WithZ( 0 );
		float d = fromAnchor.Length;
		float slack = TetherLength * 0.75f;
		TetherStrain = Math.Clamp( (d - slack) / (TetherLength - slack), 0f, 1f );
		if ( d > slack )
		{
			var inward = -fromAnchor.Normal;
			float pull = TetherStrain * TetherStrain * 2400f;
			vel += inward * pull * dt;
			float outward = Vector3.Dot( vel, -inward );
			if ( outward > 0f ) vel += inward * outward * TetherStrain * 0.5f;
		}

		// Bump into asteroids and hulls (they're solid colliders; we're a small sphere).
		var from = WorldPosition;
		var to = from + vel * dt;
		var tr = Scene.Trace.Ray( from, to ).Radius( Radius ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( tr.Hit && !tr.StartedSolid )
		{
			to = tr.EndPosition;
			vel -= tr.Normal.WithZ( 0 ) * Vector3.Dot( vel, tr.Normal.WithZ( 0 ) );
		}

		// Hard limit.
		var off = (to - anchor).WithZ( 0 );
		if ( off.Length > TetherLength ) to = anchor + off.Normal * TetherLength;

		EvaVelocity = vel;
		WorldPosition = to.WithZ( Ship.WorldPosition.z );
	}

	void UpdateTether()
	{
		if ( !_airlock.IsValid() ) return;
		var a = _airlock.OutsidePoint; var b = WorldPosition;
		var mid = (a + b) * 0.5f; float len = a.Distance( b );
		if ( !_tether.IsValid() ) _tether = MakeLine( "Tether", new Color( 0.7f, 0.8f, 1f ) * 0.5f );
		_tether.WorldPosition = mid;
		_tether.WorldRotation = Rotation.LookAt( (b - a).Normal );
		var col = Color.Lerp( new Color( 0.7f, 0.8f, 1f ) * 0.5f, new Color( 1f, 0.4f, 0.2f ) * 1.5f, TetherStrain );
		SetLine( _tether, len, 3f, col );
	}

	GameObject MakeLine( string name, Color color )
	{
		var go = new GameObject( true, name );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NoInterpolation;
		Effects.CreateGlow( go, color, Vector3.One * 64f );
		return go;
	}

	static void SetLine( GameObject go, float length, float width, Color color )
	{
		var glow = go.Children.FirstOrDefault();
		if ( glow is null ) return;
		glow.LocalScale = new Vector3( MathF.Max( length, 1f ), width, width ) / 64f;
		if ( glow.GetComponent<ModelRenderer>() is ModelRenderer r ) r.Tint = color.WithAlpha( 1f );
	}

	Vector3? AimPoint() => ScriptedAim ?? PlayerPilot.MouseOnPlane( WorldPosition.z );

	void Aim()
	{
		if ( AimPoint() is not Vector3 m ) return;
		var dirWorld = (m - WorldPosition).WithZ( 0 );
		if ( dirWorld.LengthSquared < 1f ) return;

		if ( IsEva ) { WorldRotation = Rotation.LookAt( dirWorld ); return; }
		var dirLocal = Ship.WorldRotation.Inverse * dirWorld;
		LocalRotation = Rotation.FromYaw( MathF.Atan2( dirLocal.y, dirLocal.x ).RadianToDegree() );
	}

	void FindFocus()
	{
		Focus = null;

		if ( IsEva )
		{
			// Outside: any airlock door you're floating next to (your ship, a station).
			foreach ( var a in Scene.GetAllComponents<Airlock>() )
				if ( a.CanInteract( this ) && WorldPosition.WithZ( 0 ).Distance( a.OutsidePoint.WithZ( 0 ) ) < 160f ) { Focus = a; break; }
			return;
		}

		float best = float.MaxValue;
		var me = new Vector2( LocalPosition.x, LocalPosition.y );
		foreach ( var it in Interactable.All )
		{
			if ( !it.IsValid() || it.Ship != Ship ) continue;
			var p = Interior.ToShipLocal( it.GameObject ).Position;
			float d = (new Vector2( p.x, p.y ) - me).Length;
			if ( d > it.Range || d >= best || (!it.CanInteract( this ) && it.Refusal( this ) is null) ) continue;
			best = d;
			Focus = it;
		}

		// Walking a station's dock: the rear door of a ship parked in it (see Airlock.FromDockFloor).
		if ( !Ship.IsValid() || !Ship.IsStatic ) return;
		foreach ( var it in Interactable.All )
		{
			if ( it is not Airlock a || !a.IsValid() || !a.Ship.IsValid() || a.Ship.IsStatic || a.Ship.IsDead ) continue;
			float d = WorldPosition.WithZ( 0 ).Distance( a.OutsidePoint.WithZ( 0 ) );
			if ( d > 160f || d >= best || !a.FromDockFloor( this ) || (!a.CanInteract( this ) && a.Refusal( this ) is null) ) continue;
			best = d;
			Focus = a;
		}
	}

	// ───────────────────────────── Hand weapons ─────────────────────────────

	/// <summary>The selected hotbar item, if it's a weapon (gun or melee).</summary>
	public override ItemDefinition HeldWeapon => Player?.Inventory?.ActiveItem?.Item is ItemDefinition i && i.IsWeapon ? i : null;

	/// <summary>A predicted round: the host takes the real one when the shot's broadcast reaches it (<see cref="CharacterBase.ShotEffects"/>).</summary>
	protected override bool TakeRound( ItemDefinition ammo ) => Player?.Inventory?.ConsumePredicted( ammo, 1 ) == true;

	public override int RoundsLeft( ItemDefinition ammo ) => Player?.Inventory?.Count( ammo ) ?? 0;

	// A magazine gun's rounds live on its inventory stack (ItemStack.Loaded), so they go wherever the gun goes.
	protected override int MagazineSlot => Player?.Inventory?.ActiveHotbar ?? -1;

	protected override int StoredMagazine( ItemDefinition gun ) =>
		Player?.Inventory?.ActiveItem is ItemStack s && s.Item == gun ? s.Loaded : -1;

	protected override void StoreMagazine( ItemDefinition gun, int rounds )
	{
		if ( Net.IsAuthority ) Player?.Inventory?.SetMagazine( MagazineSlot, gun, rounds );
	}

	protected override void HostMagazineChanged( int slot, ItemDefinition gun, int delta )
	{
		var inv = Net.InventoryOf( Scene, Network.OwnerId );
		if ( inv is null || slot < 0 || slot >= inv.Slots.Length || inv.Slots[slot] is not ItemStack s || s.Item != gun ) return;
		inv.SetMagazine( slot, gun, ItemStack.Magazine( gun, s.Loaded ) + delta );
	}

	TimeSince _sinceDryToast = 999f;

	protected override void OnDryFire( ItemDefinition gun )
	{
		CameraShake.AddTrauma( 0.12f );
		if ( _sinceDryToast > 1.5f ) { _sinceDryToast = 0f; Toast.Warn( $"*click* - no {gun.AmmoItem?.DisplayName ?? "ammo"}" ); }
	}

	/// <summary>The held hotbar item, if it's a consumable (bandage, burger).</summary>
	public ItemDefinition HeldConsumable => Player?.Inventory?.ActiveItem?.Item is ItemDefinition i && i.IsConsumable ? i : null;

	/// <summary>0..1 while left click is held on a hold-to-use consumable (the bandage); the HUD draws it.</summary>
	public float UseProgress { get; private set; }
	ItemDefinition _using;
	TimeSince _sinceConsumed = 999f;

	/// <summary>Left click on a held consumable: one click (burger), or held for its <see cref="ItemDefinition.UseTime"/>
	/// (bandage; letting go or switching item starts over). The host uses it up and heals (<see cref="PlayerInventory.RequestConsume"/>).</summary>
	void UseConsumable( float dt )
	{
		var inv = Player?.Inventory;
		var item = HeldConsumable;
		bool can = item is not null && inv?.IsOpen != true && !Typing && Health > 0f;
		if ( !can || item != _using ) UseProgress = 0f;
		_using = item;
		if ( !can ) return;

		if ( item.UseTime <= 0f )
		{
			if ( (ScriptedUse || Input.Pressed( "Attack1" )) && _sinceConsumed > 0.3f ) Consume( inv, item );
			return;
		}
		if ( ScriptedUse || Input.Down( "Attack1" ) )
		{
			if ( UseProgress == 0f && Health + PendingHeal >= MaxHealth - 0.5f )
			{
				if ( Input.Pressed( "Attack1" ) ) Toast.Warn( "Already at full health" );
				return;
			}
			UseProgress += dt / item.UseTime;
			if ( UseProgress >= 1f ) { UseProgress = 0f; Consume( inv, item ); }
		}
		else UseProgress = 0f;
	}

	void Consume( PlayerInventory inv, ItemDefinition item )
	{
		_sinceConsumed = 0f;
		inv.RequestConsume( item.ResourcePath );
	}

	/// <summary>The held hotbar item's left-click action: a gun fires (inside or on a spacewalk), the Hand Miner
	/// beams asteroids on a spacewalk.</summary>
	void UseHeldItem( float dt )
	{
		AimedMineable = null;
		var inv = Player?.Inventory;
		UseConsumable( dt );

		// Weapons: the pistol fires (and the bat swings) once per click, the rifle while held. Scripted use (tests) clicks as fast as the gun allows.
		if ( HeldWeapon is ItemDefinition gun && inv?.IsOpen != true && AimPoint() is Vector3 gunAim )
		{
			bool trigger = ScriptedUse || (gun.Automatic ? Input.Down( "Attack1" ) : Input.Pressed( "Attack1" ));
			if ( trigger && FireHandWeapon( gunAim ) == ShotResult.Fired && gun.FireShake > 0f )
			{
				// Our own shot: a jolt, and recoil that knocks the view back from where we aimed.
				CameraShake.AddTrauma( gun.FireShake );
				CameraShake.Kick( WorldPosition - gunAim, gun.FireShake );
			}
		}
		// Magazine guns (the shotgun): R loads them a round at a time (R also rotates in build mode, so not there).
		if ( HeldWeapon is ItemDefinition mag && mag.HasMagazine && inv?.IsOpen != true && !Typing && Build?.IsActive != true
			&& InputActions.Pressed( "Reload", "r" ) )
			StartReload();

		bool holdingMiner = inv?.ActiveItem?.Item == Items.HandMiner;
		bool firing = holdingMiner && IsEva && inv?.IsOpen != true && (ScriptedUse || Input.Down( "Attack1" ));

		if ( holdingMiner && IsEva && AimPoint() is Vector3 aim )
		{
			var dir = (aim - WorldPosition).WithZ( 0 ).Normal;
			var start = WorldPosition + dir * (Radius + 4f);
			var tr = Scene.Trace.Ray( start, start + dir * MinerRange ).IgnoreGameObjectHierarchy( GameObject ).Run();
			AimedMineable = tr.Hit ? tr.GameObject?.GetComponentInParent<Mineable>() : null;

			if ( firing )
			{
				var end = tr.Hit ? tr.HitPosition : start + dir * MinerRange;
				if ( !_beam.IsValid() ) _beam = MakeLine( "Miner Beam", new Color( 0.4f, 1f, 0.55f ) * 2f );
				_beam.Enabled = true;
				_beam.WorldPosition = (start + end) * 0.5f;
				_beam.WorldRotation = Rotation.LookAt( dir );
				SetLine( _beam, start.Distance( end ), 5f + MathF.Sin( Time.Now * 40f ), new Color( 0.4f, 1f, 0.55f ) * 2f );

				if ( AimedMineable.IsValid() ) AimedMineable.Mine( MinerRate * dt, inv );
				return;
			}
		}

		if ( _beam.IsValid() ) _beam.Enabled = false;
	}
}
