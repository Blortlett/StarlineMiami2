using System;

namespace SpaceBox;

/// <summary>
/// Base class for every flyable ship. Turns a <see cref="ShipInput"/> from its <see cref="Pilot"/>
/// into rigidbody motion on the horizontal (XY) plane.
///
/// Different ship types are prefabs with different stats. For behaviour that stats can't express
/// (mining lasers, cloaking, special thrusters...) subclass this and override the virtual hooks:
/// <see cref="ApplyThrust"/>, <see cref="ApplyRotation"/>, <see cref="OnShipFixedUpdate"/>, <see cref="TakeDamage"/>.
///
/// Networking: the owner simulates; proxies just receive the synced transform and state.
/// </summary>
[Title( "Ship" ), Category( "SpaceBox" ), Icon( "rocket_launch" )]
public partial class Ship : Component
{
	// ───────────────────────────── Identity ─────────────────────────────

	[Property, Group( "Identity" )] public string DisplayName { get; set; } = "Ship";
	[Property, Group( "Identity" ), TextArea] public string Description { get; set; }

	/// <summary>What a shipyard sells it for, in credits (0 = not for sale). Trading it in gets half back.</summary>
	[Property, Group( "Identity" )] public int Price { get; set; }

	/// <summary>Credits a shipyard gives for this ship as a trade-in.</summary>
	public int TradeInValue => Price / 2;

	/// <summary>Child object holding the model. Banking/leaning is applied to it, never to the physics root.</summary>
	[Property, Group( "Identity" )] public GameObject Visual { get; set; }

	// ───────────────────────────── Durability ─────────────────────────────

	[Property, Group( "Durability" )] public float MaxHull { get; set; } = 100f;
	/// <summary>Flat damage reduction. Damage taken = dmg * 100 / (100 + Armor).</summary>
	[Property, Group( "Durability" )] public float Armor { get; set; } = 10f;
	[Property, Group( "Durability" )] public float MaxShield { get; set; } = 50f;
	[Property, Group( "Durability" )] public float ShieldRegen { get; set; } = 8f;
	[Property, Group( "Durability" )] public float ShieldRegenDelay { get; set; } = 3f;
	/// <summary>Never moves (stations): the physics body is static and there's no engine glow.</summary>
	[Property, Group( "Identity" )] public bool IsStatic { get; set; }

	/// <summary>
	/// Comes back in place after dying. Off by default: player ships are lost for good (the player respawns
	/// instead) and NPC ships are replaced by the <see cref="NpcSpawner"/>.
	/// </summary>
	public bool RespawnAfterDeath { get; set; } = false;

	/// <summary>Raised on the owner when the hull hits zero.</summary>
	public event Action<Ship> Destroyed;

	/// <summary>Seconds dead before respawning.</summary>
	[Property, Group( "Durability" )] public float RespawnDelay { get; set; } = 4f;

	// ───────────────────────────── Linear ─────────────────────────────

	/// <summary>Top cruising speed (units/s). Assist and the soft cap pull you back to this.</summary>
	[Property, Group( "Linear" )] public float MaxSpeed { get; set; } = 2625f;
	[Property, Group( "Linear" )] public float ForwardAcceleration { get; set; } = 2360f;
	[Property, Group( "Linear" )] public float ReverseAcceleration { get; set; } = 1310f;
	[Property, Group( "Linear" )] public float MaxReverseSpeed { get; set; } = 1180f;
	[Property, Group( "Linear" )] public float StrafeAcceleration { get; set; } = 1840f;
	[Property, Group( "Linear" )] public float MaxStrafeSpeed { get; set; } = 1445f;

	/// <summary>Space friction (per second, exponential). Keep tiny.</summary>
	[Property, Group( "Linear" )] public float Drag { get; set; } = 0.05f;

	/// <summary>How hard (units/s²) the soft cap pulls you back to MaxSpeed when going faster (collisions, boost ending).</summary>
	[Property, Group( "Linear" )] public float OverspeedDeceleration { get; set; } = 1575f;

	// ───────────────────────────── Boost ─────────────────────────────

	[Property, Group( "Boost" )] public float BoostSpeedMultiplier { get; set; } = 1.5f;
	[Property, Group( "Boost" )] public float BoostAccelerationMultiplier { get; set; } = 1.8f;

	// ───────────────────────────── Rotation ─────────────────────────────

	/// <summary>Max yaw rate (deg/s).</summary>
	[Property, Group( "Rotation" )] public float MaxTurnRate { get; set; } = 220f;
	/// <summary>Yaw acceleration (deg/s²). Low = heavy, swingy ship.</summary>
	[Property, Group( "Rotation" )] public float TurnAcceleration { get; set; } = 900f;

	// ───────────────────────────── Flight Assist ─────────────────────────────

	/// <summary>How fast (units/s²) assist kills sideways/backwards drift. Low = drifty.</summary>
	[Property, Group( "Flight Assist" )] public float AssistGrip { get; set; } = 2625f;

	/// <summary>
	/// Fraction of the drift that assist bleeds off which gets turned into forward speed instead.
	/// 0 = turning scrubs speed, 1 = you carve through corners like a rally car.
	/// </summary>
	[Property, Group( "Flight Assist" ), Range( 0, 1 )] public float AssistRedirect { get; set; } = 0.6f;

	// ───────────────────────────── Feel ─────────────────────────────

	[Property, Group( "Feel" )] public float BankPerTurnRate { get; set; } = 0.18f;
	[Property, Group( "Feel" )] public float BankPerStrafe { get; set; } = 18f;
	[Property, Group( "Feel" )] public float MaxBank { get; set; } = 40f;
	[Property, Group( "Feel" )] public float BankSmoothing { get; set; } = 6f;
	[Property, Group( "Feel" )] public Color EngineColor { get; set; } = new Color( 0.3f, 0.7f, 1f );

	/// <summary>Resize the BoxCollider to fit the visual model on start.</summary>
	[Property, Group( "Feel" )] public bool AutoFitCollider { get; set; } = true;

	/// <summary>Size on the flight plane (see <see cref="FootprintRadius"/>) when the root has no collider to read it from:
	/// stations built from many child colliders. 0 = read the root collider.</summary>
	[Property, Group( "Feel" )] public float FootprintOverride { get; set; }

	// ───────────────────────────── State ─────────────────────────────

	[Sync] public FlightMode Mode { get; set; } = FlightMode.Strafe;
	[Sync] public bool FlightAssist { get; set; } = true;
	// Health is the host's (Phase 4 of docs/plan-multiplayer.md): the owner flies the ship, but only the host damages,
	// heals, kills and revives it, so a modified client can't make its ship unkillable.
	[Sync( SyncFlags.FromHost )] public float Hull { get; set; }
	[Sync( SyncFlags.FromHost )] public float Shield { get; set; }
	/// <summary>0..~2 engine glow intensity, synced so proxies light up too.</summary>
	[Sync( SyncFlags.Interpolate )] public float EngineOutput { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsDead { get; set; }

	/// <summary>True while nobody is flying: the ship brakes itself to a halt (see <see cref="ApplyCruiseControl"/>).</summary>
	[Sync] public bool CruiseControl { get; set; }

	/// <summary>Piloted but the fuel tank is empty: no thrust or steering.</summary>
	[Sync] public bool OutOfFuel { get; set; }

	/// <summary>All weapons mounted anywhere under this ship. Call <see cref="RefreshWeapons"/> after adding/removing some.</summary>
	public IReadOnlyList<Weapon> Weapons => _weapons;
	readonly List<Weapon> _weapons = new();

	/// <summary>Seconds until respawn while dead.</summary>
	public float RespawnIn => IsDead ? MathF.Max( 0f, _respawnAt ) : 0f;
	[Sync( SyncFlags.FromHost )] TimeUntil _respawnAt { get; set; }

	/// <summary>A player has claimed this ship as their home ship (kept by the host; see <see cref="PlayerPilot.RequestHelm"/>).</summary>
	[Sync( SyncFlags.FromHost )] public bool IsClaimed { get; set; }

	/// <summary>Connection id of the player who claimed it (meaningful while <see cref="IsClaimed"/>).</summary>
	[Sync( SyncFlags.FromHost )] public Guid ClaimedBy { get; set; }

	/// <summary>Is this ship claimed by connection <paramref name="id"/>?</summary>
	public bool IsClaimedBy( Guid id ) => IsClaimed && ClaimedBy == id;

	/// <summary>Velocity and yaw rate, published by the owner, so a new owner carries on at the same speed.</summary>
	[Sync] public Vector3 NetVelocity { get; set; }
	[Sync] public float NetYawRate { get; set; }

	bool _simulating;

	/// <summary>Who is flying this. Set via <see cref="ShipPilot.Possess"/>.</summary>
	public ShipPilot Pilot { get; internal set; }

	/// <summary>Last input applied (owner only).</summary>
	public ShipInput LastInput { get; private set; }

	public Rigidbody Body { get; private set; }

	/// <summary>
	/// The inventory this ship's mining and ammo use: whoever's piloting it if they're a player, otherwise
	/// the player whose home ship this is. Null for NPC ships.
	/// </summary>
	public PlayerInventory OwnerInventory =>
		(Pilot as PlayerPilot)?.Inventory
		?? (IsClaimed && Networking.IsActive ? Net.InventoryOf( Scene, ClaimedBy ) : null)
		?? Scene.GetAllComponents<PlayerPilot>().FirstOrDefault( p => p.HomeShip == this )?.Inventory;

	public Vector3 Velocity => JumpPhase == JumpPhase.Travel ? NetVelocity : Body.IsValid() ? Body.Velocity.WithZ( 0 ) : Vector3.Zero;
	public float Speed => Velocity.Length;

	/// <summary>Current yaw rate in deg/s (positive = turning left / counter-clockwise).</summary>
	public float YawRate { get; private set; }

	/// <summary>Rough size of the ship on the flight plane (half the longest collider side). Used for spacing/avoidance.</summary>
	public float Radius { get; private set; } = 260f;

	public Vector3 Forward => WorldRotation.Forward.WithZ( 0 ).Normal;
	public Vector3 Right => WorldRotation.Right.WithZ( 0 ).Normal;

	public bool IsBoosting => LastInput.Boost && LastInput.Throttle > 0f;

	[Sync( SyncFlags.FromHost )] TimeSince _timeSinceDamaged { get; set; } = 999f;
	Rotation _visualBaseRotation;
	float _bank, _pitch;
	Vector3 _lastPos;
	float _lastYaw;
	Vector3 _smoothedVel;
	PointLight _engineLight;

	// ───────────────────────────── Lifecycle ─────────────────────────────

	protected override void OnAwake()
	{
		Body = GetComponent<Rigidbody>();
	}

	protected override void OnStart()
	{
		if ( Visual.IsValid() )
			_visualBaseRotation = Visual.LocalRotation;

		if ( Body.IsValid() )
		{
			Body.Gravity = false;
			Body.LinearDamping = 0f;
			Body.AngularDamping = 0f;
			Body.Locking = new PhysicsLock { Z = true, Pitch = true, Roll = true };
			Body.MotionEnabled = !IsProxy && !IsStatic;
			_simulating = Body.MotionEnabled;
		}

		if ( Net.IsAuthority || !GameObject.Network.Active )   // the host (or a local-only ship, like a station on a client)
		{
			Hull = MaxHull;
			Shield = MaxShield;
		}

		if ( AutoFitCollider )
			FitCollider();

		if ( FootprintRadius() is float r )
			Radius = r;

		if ( !IsStatic ) CreateEngineGlow();
		RefreshWeapons();

		_lastPos = WorldPosition;
		_lastYaw = WorldRotation.Angles().yaw;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Body.IsValid() || IsStatic )
			return;

		// Ownership can move (a player takes the helm of a ship the host spawned). The owner simulates the rigidbody;
		// everyone else follows the synced transform. On gaining it, carry on at the last published speed.
		if ( _simulating == IsProxy )
		{
			_simulating = !IsProxy;
			Body.MotionEnabled = _simulating;
			if ( _simulating ) SetMotion( NetVelocity, NetYawRate );
		}
		if ( Net.IsAuthority ) HostHealthUpdate( Time.Delta );
		if ( Net.IsAuthority && IsProxy && !IsDead ) CheckMotion();
		if ( IsProxy ) return;

		if ( _parkTicks > 0 ) { _parkTicks--; Park(); }

		var dt = Time.Delta;

		if ( IsDead )
		{
			Body.Velocity = Vector3.Zero;
			Body.AngularVelocity = Vector3.Zero;
			LastInput = ShipInput.None;
			EngineOutput = 0f;
			return;
		}

		// The jump drive flies the ship (see Ship.Jump.cs): no input, no fuel burn (the jump was paid for).
		if ( IsJumping )
		{
			LastInput = ShipInput.None;
			JumpFixedUpdate( dt );
			EngineOutput = JumpPhase == JumpPhase.Travel ? 2f : 0.3f;
			if ( JumpPhase != JumpPhase.Travel ) NetVelocity = Velocity;
			NetYawRate = YawRate;
			return;
		}

		// Flown from code (a taxi's autopilot, RaidTaxi): it moves the ship itself, kinematic.
		if ( Autopiloted )
		{
			LastInput = ShipInput.None;
			NetYawRate = YawRate;
			return;
		}

		// A disabled pilot component means "hands off the controls".
		bool piloted = Pilot.IsValid() && Pilot.Active;
		var input = piloted ? Pilot.BuildInput( this ) : ShipInput.None;
		LastInput = input;
		CruiseControl = !piloted;

		var loadout = GetComponent<ShipLoadout>();
		OutOfFuel = piloted && loadout is not null && !loadout.BurnFuel( dt );
		if ( OutOfFuel ) input = ShipInput.None with { FirePrimary = input.FirePrimary, FireSecondary = input.FireSecondary, AimPoint = input.AimPoint };

		if ( piloted && !OutOfFuel )
		{
			ApplyThrust( input, dt );
			ApplyRotation( input, dt );
		}
		else
		{
			ApplyCruiseControl( dt );
		}
		UpdateWeapons( input, dt );
		OnShipFixedUpdate( input, dt );

		var output = MathF.Max( input.Throttle, 0f ) + MathF.Abs( input.Strafe ) * 0.3f;
		EngineOutput = output * (IsBoosting ? 1.8f : 1f);
		NetVelocity = Velocity;
		NetYawRate = YawRate;
	}

	protected override void OnUpdate()
	{
		// Dead ships vanish and stop colliding until they respawn (runs on every client from synced IsDead).
		if ( Visual.IsValid() && Visual.Enabled == IsDead ) Visual.Enabled = !IsDead;
		// ... and stop colliding while on a jump's travel.
		bool solid = !IsDead && JumpPhase != JumpPhase.Travel && !Autopiloted;
		if ( GetComponent<BoxCollider>( true ) is BoxCollider col && col.Enabled != solid ) col.Enabled = solid;
		if ( _engineLight.IsValid() && _engineLight.Enabled == IsDead ) _engineLight.Enabled = !IsDead;

		UpdateVisuals( Time.Delta );
	}

	// ───────────────────────────── Commands ─────────────────────────────

	public void ToggleFlightMode() => Mode = Mode == FlightMode.Strafe ? FlightMode.Drive : FlightMode.Strafe;
	public void ToggleFlightAssist() => FlightAssist = !FlightAssist;

	int _parkTicks;

	/// <summary>Host: the player flying or owning this ship left. Once the ship is the host's to simulate, stop it dead
	/// where it is (a jump in progress ends there too); it waits for them to come back.</summary>
	internal void HostPark()
	{
		_parkTicks = 10;
		_hostJumpTo = null;
		if ( Pilot is PlayerPilot ) Pilot = null;
	}

	void Park()
	{
		JumpPhase = JumpPhase.None;
		JumpTargetPath = null;
		if ( Body.IsValid() ) Body.MotionEnabled = true;
		SetMotion( Vector3.Zero, 0f );
		NetVelocity = Vector3.Zero;
		NetYawRate = 0f;
	}

	/// <summary>Teleport-free handover of motion, e.g. when swapping ships.</summary>
	public void SetMotion( Vector3 velocity, float yawRateDegrees )
	{
		if ( !Body.IsValid() ) return;
		Body.Velocity = velocity.WithZ( 0 );
		Body.AngularVelocity = new Vector3( 0, 0, yawRateDegrees.DegreeToRadian() );
		YawRate = yawRateDegrees;
	}

	// ───────────────────────────── Physics ─────────────────────────────

	/// <summary>
	/// Linear motion. Works in ship-local components: vF along the nose, vR to the right.
	/// </summary>
	protected virtual void ApplyThrust( in ShipInput input, float dt )
	{
		var fwd = Forward;
		var right = Right;
		var v = Body.Velocity.WithZ( 0 );

		float vF = v.Dot( fwd );
		float vR = v.Dot( right );

		bool boosting = input.Boost && input.Throttle > 0f;
		float speedCap = MaxSpeed * (boosting ? BoostSpeedMultiplier : 1f);
		float throttle = input.Throttle.Clamp( -1f, 1f );
		float strafe = input.Strafe.Clamp( -1f, 1f );

		// ── Main engine / retro thrusters. Thrust only adds speed while under the cap in that direction.
		if ( throttle > 0f )
		{
			float accel = ForwardAcceleration * (boosting ? BoostAccelerationMultiplier : 1f);
			if ( vF < speedCap ) vF = MathF.Min( vF + throttle * accel * dt, speedCap );
		}
		else if ( throttle < 0f )
		{
			// Reverse thrust: brakes first, then reverses. Braking uses the stronger of the two so stopping feels good.
			float accel = vF > 0f ? MathF.Max( ReverseAcceleration, ForwardAcceleration * 0.75f ) : ReverseAcceleration;
			if ( vF > -MaxReverseSpeed ) vF = MathF.Max( vF + throttle * accel * dt, -MaxReverseSpeed );
		}

		// ── Lateral thrusters
		if ( strafe != 0f )
		{
			float target = strafe * MaxStrafeSpeed;
			// Push toward target strafe speed, but never actively slow down existing drift that's
			// already further in the strafe direction (that's assist's job, or yours).
			if ( MathF.Sign( target - vR ) == MathF.Sign( strafe ) )
				vR = vR.Approach( target, StrafeAcceleration * MathF.Abs( strafe ) * dt );
		}

		// ── Flight assist: kill all motion that isn't "forwards". The nose is the only free axis.
		if ( FlightAssist )
		{
			float before = MathF.Abs( vR );

			if ( strafe == 0f )
				vR = vR.Approach( 0f, AssistGrip * dt );
			else if ( MathF.Sign( vR ) != MathF.Sign( strafe ) )
				vR = vR.Approach( 0f, AssistGrip * dt ); // help the strafe thrusters reverse a drift

			// Redirect part of the scrubbed drift into forward momentum - this is the "drifty car" bit.
			float scrubbed = before - MathF.Abs( vR );
			if ( scrubbed > 0f && vF > 0f && throttle >= 0f )
				vF = MathF.Min( vF + scrubbed * AssistRedirect, MathF.Max( speedCap, vF ) );

			// Backwards drift is also corrected, unless you're deliberately reversing.
			if ( vF < 0f && throttle >= 0f )
				vF = vF.Approach( 0f, AssistGrip * dt );
		}

		var newVel = fwd * vF + right * vR;

		// ── Soft speed cap (always on, assist or not): stops infinite Newtonian stacking.
		float speed = newVel.Length;
		float cap = MathF.Max( speedCap, MaxStrafeSpeed );
		if ( speed > cap )
			newVel = newVel.Normal * speed.Approach( cap, OverspeedDeceleration * dt );

		// ── A whisper of space friction.
		newVel *= MathF.Exp( -Drag * dt );

		Body.Velocity = newVel;
	}

	/// <summary>
	/// Yaw control. Strafe mode: the ship aims itself at <see cref="ShipInput.AimPoint"/> (always stabilised).
	/// Drive mode: A/D command a turn rate (assist on) or a raw turn acceleration (assist off).
	/// </summary>
	protected virtual void ApplyRotation( in ShipInput input, float dt )
	{
		// Read the real yaw rate back from physics so collisions that spin us are respected.
		float yawRate = Body.AngularVelocity.z.RadianToDegree();
		float accel = TurnAcceleration * dt;

		if ( Mode == FlightMode.Strafe )
		{
			if ( input.AimPoint is Vector3 aim )
			{
				var to = (aim - WorldPosition).WithZ( 0 );
				if ( to.LengthSquared > 1f )
				{
					float targetYaw = MathF.Atan2( to.y, to.x ).RadianToDegree();
					float diff = MathX.DeltaDegrees( WorldRotation.Angles().yaw, targetYaw );

					// Time-optimal approach: the fastest rate we can still brake from in time, softened near zero.
					float brakeRate = MathF.Sqrt( 2f * TurnAcceleration * MathF.Abs( diff ) ) * 0.9f;
					float desired = MathF.Sign( diff ) * MathF.Min( MaxTurnRate, MathF.Min( brakeRate, MathF.Abs( diff ) * 12f ) );
					yawRate = yawRate.Approach( desired, accel );
				}
				else
				{
					yawRate = yawRate.Approach( 0f, accel );
				}
			}
			else
			{
				yawRate = yawRate.Approach( 0f, accel );
			}
		}
		else
		{
			float turn = input.Turn.Clamp( -1f, 1f );

			if ( FlightAssist )
			{
				// Rate command: let go and the ship stops rotating.
				yawRate = yawRate.Approach( -turn * MaxTurnRate, accel );
			}
			else
			{
				// Raw torque: you have to counter-steer to stop spinning.
				yawRate += -turn * accel;
				yawRate = yawRate.Clamp( -MaxTurnRate * 1.5f, MaxTurnRate * 1.5f );
			}
		}

		YawRate = yawRate;
		Body.AngularVelocity = new Vector3( 0, 0, yawRate.DegreeToRadian() );
	}

	/// <summary>
	/// Nobody at the controls: bleed off all motion and spin using the ship's own thrusters, regardless
	/// of the flight-assist setting, so an abandoned ship always comes to a gentle stop.
	/// </summary>
	protected virtual void ApplyCruiseControl( float dt )
	{
		// Retro thrusters only, so a big ship coasts to a stop rather than slamming on the brakes.
		var v = Body.Velocity.WithZ( 0 );
		float brake = ReverseAcceleration * dt;
		Body.Velocity = v.Length <= brake ? Vector3.Zero : v - v.Normal * brake;

		float yawRate = Body.AngularVelocity.z.RadianToDegree().Approach( 0f, TurnAcceleration * dt );
		YawRate = yawRate;
		Body.AngularVelocity = new Vector3( 0, 0, yawRate.DegreeToRadian() );
	}

	/// <summary>Extra per-tick logic for subclasses (owner only).</summary>
	protected virtual void OnShipFixedUpdate( in ShipInput input, float dt ) { }

	// ───────────────────────────── Damage ─────────────────────────────

	/// <summary>
	/// Raised on the owner when damage arrives through <see cref="ApplyDamage"/> (before shields and armor):
	/// the ship, the raw amount and the attacker (the shooter's ship or character; null if unknown).
	/// Miners flee on it.
	/// </summary>
	public event Action<Ship, float, GameObject> Damaged;

	/// <summary>
	/// Deal damage to this ship from anywhere (any client). Routed to the host, who applies it.
	/// <paramref name="attacker"/> is the shooter's ship (or character); it's how crimes are pinned on the player
	/// (<see cref="Wanted"/>) and how a miner knows what to flee from.
	/// </summary>
	[Rpc.Host]
	public void ApplyDamage( float amount, Vector3 position, GameObject attacker = null )
	{
		if ( IsDead || amount <= 0f ) return;
		if ( !DamageCheck.Allow( attacker, GameObject, amount ) ) return;
		Damaged?.Invoke( this, amount, attacker );
		TakeDamage( amount );
		Wanted.ReportDamage( GameObject, attacker, killed: IsDead );   // destroying a ship is 3 stars
	}

	/// <summary>Shields soak first, armor reduces what gets through to the hull. Host only - use <see cref="ApplyDamage"/>.</summary>
	public virtual void TakeDamage( float amount )
	{
		if ( !Net.IsAuthority || IsDead || amount <= 0f ) return;

		_timeSinceDamaged = 0f;
		HitFeedback( amount );

		float absorbed = MathF.Min( Shield, amount );
		Shield -= absorbed;
		amount -= absorbed;

		if ( amount <= 0f ) return;

		Hull -= amount * 100f / (100f + MathF.Max( 0f, Armor ));
		if ( Hull <= 0f )
		{
			Hull = 0f;
			Die();
		}
	}

	/// <summary>A little kick on the camera of the player flying this ship, so hits are felt.</summary>
	[Rpc.Owner]
	void HitFeedback( float amount )
	{
		if ( PlayerPilot.Local?.CurrentShip == this && Scene.Camera.IsValid() )
			CameraShake.AddTrauma( MathF.Min( 0.8f, amount * 0.035f ) );   // proportional, so a mining laser's per-frame trickle stays a rumble
	}

	/// <summary>Host: the hull hit zero.</summary>
	void Die()
	{
		IsDead = true;
		_respawnAt = RespawnDelay;
		if ( IsClaimed ) OwnerInventory?.HostShipLost( this );   // a player's ship: they die with it, and the host takes the drop now
		BroadcastDeath( WorldPosition, Radius );
	}

	/// <summary>Every machine: the explosion, then <see cref="Destroyed"/> for that machine's listeners (the host's cargo
	/// spill, the owner's player death). The owner's physics stops while <see cref="IsDead"/> (see OnFixedUpdate).</summary>
	[Rpc.Broadcast]
	void BroadcastDeath( Vector3 position, float radius )
	{
		Effects.Explosion( Scene, position, radius * 2.5f );
		if ( !IsProxy ) OnDestroyed();
		Destroyed?.Invoke( this );
	}

	/// <summary>Called on the owner when the hull hits zero.</summary>
	protected virtual void OnDestroyed() { }

	/// <summary>Host, every tick: shield regen, and bringing a dead ship back when it's due.</summary>
	void HostHealthUpdate( float dt )
	{
		if ( !IsDead ) { RegenShield( dt ); return; }
		if ( !RespawnAfterDeath || _respawnAt > 0f ) return;
		Hull = MaxHull;
		Shield = MaxShield;
		IsDead = false;
		_motion?.Reset();
		MoveForRespawn( GetRespawnPosition() );
	}

	MotionCheck _motion;

	/// <summary>Host, for a ship a player flies: did it move faster than it can (boosting, plus slack for knocks)?
	/// See <see cref="MotionCheck"/>.</summary>
	void CheckMotion()
	{
		_motion ??= new MotionCheck();
		if ( HostJumpAllows() ) { _motion.Reset(); return; }   // on a jump the host approved, along its line
		if ( _motion.Check( GameObject, false, ( a, b ) => MaxSpeed * BoostSpeedMultiplier, 400f ) == MotionCheck.Verdict.TooFast )
		{
			PullBack( _motion.Good );
			MotionCheck.Warn( GameObject, "ship" );
		}
	}

	/// <summary>Owner: the host takes back speed we couldn't have gained (no fuel: see <see cref="ShipLoadout"/>).</summary>
	[Rpc.Owner]
	public void SetVelocityFromHost( Vector3 velocity )
	{
		if ( Body.IsValid() ) Body.Velocity = velocity;
	}

	/// <summary>Owner: the host refused a move; go back to <paramref name="position"/>, at rest.</summary>
	[Rpc.Owner]
	void PullBack( Vector3 position )
	{
		LocalPosition = position;
		Body.Velocity = Vector3.Zero;
		Body.AngularVelocity = Vector3.Zero;
	}

	/// <summary>Owner: put the revived ship somewhere safe-ish, at rest.</summary>
	[Rpc.Owner]
	void MoveForRespawn( Vector3 position )
	{
		WorldPosition = position;
		Body.Velocity = Vector3.Zero;
		Body.AngularVelocity = Vector3.Zero;
	}

	/// <summary>Random spot on a ring around the world origin, clear of the middle.</summary>
	protected virtual Vector3 GetRespawnPosition()
	{
		var dir = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward;
		return dir * Game.Random.Float( 3940f, 9190f );
	}

	// ───────────────────────────── Weapons ─────────────────────────────

	/// <summary>Re-collect mounted weapons and stagger matching pairs so they fire alternately.</summary>
	public void RefreshWeapons()
	{
		_weapons.Clear();
		_weapons.AddRange( GetComponentsInChildren<Weapon>() );

		foreach ( var set in _weapons.GroupBy( w => (w.Group, w.GetType()) ) )
		{
			var list = set.ToList();
			for ( int i = 0; i < list.Count; i++ )
				list[i].PhaseOffset = list[i].FireInterval * i / list.Count;
		}
	}

	TimeSince _sinceWeaponScan;

	protected virtual void UpdateWeapons( in ShipInput input, float dt )
	{
		// Ships that were disabled when they first started can miss their guns; if we have none, look again now and then.
		if ( _weapons.Count == 0 && _sinceWeaponScan > 1f )
		{
			_sinceWeaponScan = 0f;
			RefreshWeapons();
		}

		foreach ( var w in _weapons )
		{
			if ( !w.IsValid() || !w.Active ) continue;
			bool held = w.Group == FireGroup.Primary ? input.FirePrimary : input.FireSecondary;
			w.UpdateTrigger( held, input, dt );
		}
	}

	void RegenShield( float dt )
	{
		if ( _timeSinceDamaged < ShieldRegenDelay ) return;
		Shield = MathF.Min( MaxShield, Shield + ShieldRegen * dt );
	}

	// ───────────────────────────── Visuals ─────────────────────────────

	/// <summary>
	/// Banks the model into turns and strafes. Runs on every client using observed motion,
	/// so proxies bank correctly without extra network data.
	/// </summary>
	protected virtual void UpdateVisuals( float dt )
	{
		if ( dt <= 0f ) return;

		var pos = WorldPosition;
		float yaw = WorldRotation.Angles().yaw;

		var frameVel = (pos - _lastPos) / dt;
		float frameYawRate = MathX.DeltaDegrees( _lastYaw, yaw ) / dt;
		_lastPos = pos;
		_lastYaw = yaw;

		var prevVel = _smoothedVel;
		_smoothedVel = Vector3.Lerp( _smoothedVel, frameVel, 1f - MathF.Exp( -10f * dt ) );
		var accel = (_smoothedVel - prevVel) / dt;

		float lateralVel = _smoothedVel.Dot( Right );
		float forwardAccel = accel.Dot( Forward );

		float targetBank = -frameYawRate * BankPerTurnRate + (lateralVel / MathF.Max( 1f, MaxStrafeSpeed )) * BankPerStrafe;
		targetBank = targetBank.Clamp( -MaxBank, MaxBank );
		float targetPitch = (-forwardAccel / MathF.Max( 1f, ForwardAcceleration ) * 4f).Clamp( -6f, 6f );

		float k = 1f - MathF.Exp( -BankSmoothing * dt );
		_bank = _bank.LerpTo( targetBank, k );
		_pitch = _pitch.LerpTo( targetPitch, k );

		if ( Visual.IsValid() )
		{
			// Left-multiply = rotate in the ship's frame (X = nose), on top of the model's import orientation.
			Visual.LocalRotation = Rotation.FromAxis( Vector3.Forward, _bank )
				* Rotation.FromAxis( Vector3.Right, _pitch )
				* _visualBaseRotation;
		}

		if ( _engineLight.IsValid() )
		{
			float flicker = 1f + MathF.Sin( Time.Now * 40f ) * 0.05f;
			_engineLight.LightColor = EngineColor * (0.15f + EngineOutput * 1.6f) * flicker;
		}
	}

	/// <summary>
	/// Size on the flight plane from the root collider, readable before OnStart: half the longest side of a
	/// BoxCollider, or the radius of a cylinder HullCollider (stations: round, so ships can fly right up to the
	/// ring instead of bumping into the corners of a box). Null if the root has neither.
	/// </summary>
	public float? FootprintRadius()
	{
		if ( FootprintOverride > 0f )
			return FootprintOverride;
		if ( GetComponent<BoxCollider>() is BoxCollider box )
			return MathF.Max( box.Scale.x, box.Scale.y ) * 0.5f;
		if ( GetComponent<HullCollider>() is HullCollider hull && hull.Type == HullCollider.PrimitiveType.Cylinder )
			return hull.Radius;
		return null;
	}

	/// <summary>Ship-local x of the back of the hull (where airlocks let you out), from the root collider.</summary>
	public float RearX( float fallback )
	{
		if ( GetComponent<BoxCollider>() is BoxCollider box )
			return box.Center.x - box.Scale.x * 0.5f;
		if ( GetComponent<HullCollider>() is HullCollider hull && hull.Type == HullCollider.PrimitiveType.Cylinder )
			return hull.Center.x - hull.Radius;
		return fallback;
	}

	/// <summary>Fit the root BoxCollider to the visual model's bounds (in ship space).</summary>
	protected void FitCollider()
	{
		var box = GetComponent<BoxCollider>();
		var renderer = Visual.IsValid() ? Visual.GetComponentInChildren<ModelRenderer>() : null;
		if ( !box.IsValid() || !renderer.IsValid() || renderer.Model is null ) return;

		var b = renderer.Model.Bounds;
		var toShip = WorldTransform.ToLocal( renderer.WorldTransform );

		Vector3 min = new( float.MaxValue ), max = new( float.MinValue );
		for ( int i = 0; i < 8; i++ )
		{
			var corner = new Vector3(
				(i & 1) == 0 ? b.Mins.x : b.Maxs.x,
				(i & 2) == 0 ? b.Mins.y : b.Maxs.y,
				(i & 4) == 0 ? b.Mins.z : b.Maxs.z );
			var p = toShip.PointToWorld( corner );
			min = Vector3.Min( min, p );
			max = Vector3.Max( max, p );
		}

		var size = max - min;
		if ( size.Length < 1f ) return;

		// Slightly smaller than the mesh - wingtips clipping a rock feels unfair.
		box.Center = (min + max) * 0.5f;
		box.Scale = new Vector3( size.x * 0.85f, size.y * 0.75f, MathF.Max( size.z, 84f ) );
	}

	void CreateEngineGlow()
	{
		var box = GetComponent<BoxCollider>();
		float back = box.IsValid() ? box.Center.x - box.Scale.x * 0.5f : -210f;
		float length = box.IsValid() ? box.Scale.x : 420f;

		var go = new GameObject( GameObject, true, "Engine Glow" );
		go.LocalPosition = new Vector3( back - 52f, 0, 0 );
		go.NetworkMode = NetworkMode.Never;

		_engineLight = go.Components.Create<PointLight>();
		_engineLight.Radius = length * 1.6f;
		_engineLight.Shadows = false;
		_engineLight.LightColor = EngineColor * 0.15f;
	}
}
