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
public class Ship : Component
{
	// ───────────────────────────── Identity ─────────────────────────────

	[Property, Group( "Identity" )] public string DisplayName { get; set; } = "Ship";
	[Property, Group( "Identity" ), TextArea] public string Description { get; set; }

	/// <summary>Child object holding the model. Banking/leaning is applied to it, never to the physics root.</summary>
	[Property, Group( "Identity" )] public GameObject Visual { get; set; }

	// ───────────────────────────── Durability ─────────────────────────────

	[Property, Group( "Durability" )] public float MaxHull { get; set; } = 100f;
	/// <summary>Flat damage reduction. Damage taken = dmg * 100 / (100 + Armor).</summary>
	[Property, Group( "Durability" )] public float Armor { get; set; } = 10f;
	[Property, Group( "Durability" )] public float MaxShield { get; set; } = 50f;
	[Property, Group( "Durability" )] public float ShieldRegen { get; set; } = 8f;
	[Property, Group( "Durability" )] public float ShieldRegenDelay { get; set; } = 3f;

	// ───────────────────────────── Linear ─────────────────────────────

	/// <summary>Top cruising speed (units/s). Assist and the soft cap pull you back to this.</summary>
	[Property, Group( "Linear" )] public float MaxSpeed { get; set; } = 1000f;
	[Property, Group( "Linear" )] public float ForwardAcceleration { get; set; } = 900f;
	[Property, Group( "Linear" )] public float ReverseAcceleration { get; set; } = 500f;
	[Property, Group( "Linear" )] public float MaxReverseSpeed { get; set; } = 450f;
	[Property, Group( "Linear" )] public float StrafeAcceleration { get; set; } = 700f;
	[Property, Group( "Linear" )] public float MaxStrafeSpeed { get; set; } = 550f;

	/// <summary>Space friction (per second, exponential). Keep tiny.</summary>
	[Property, Group( "Linear" )] public float Drag { get; set; } = 0.05f;

	/// <summary>How hard (units/s²) the soft cap pulls you back to MaxSpeed when going faster (collisions, boost ending).</summary>
	[Property, Group( "Linear" )] public float OverspeedDeceleration { get; set; } = 600f;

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
	[Property, Group( "Flight Assist" )] public float AssistGrip { get; set; } = 1000f;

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

	// ───────────────────────────── State ─────────────────────────────

	[Sync] public FlightMode Mode { get; set; } = FlightMode.Strafe;
	[Sync] public bool FlightAssist { get; set; } = true;
	[Sync] public float Hull { get; set; }
	[Sync] public float Shield { get; set; }
	/// <summary>0..~2 engine glow intensity, synced so proxies light up too.</summary>
	[Sync] public float EngineOutput { get; set; }

	/// <summary>Who is flying this. Set via <see cref="ShipPilot.Possess"/>.</summary>
	public ShipPilot Pilot { get; internal set; }

	/// <summary>Last input applied (owner only).</summary>
	public ShipInput LastInput { get; private set; }

	public Rigidbody Body { get; private set; }

	public Vector3 Velocity => Body.IsValid() ? Body.Velocity.WithZ( 0 ) : Vector3.Zero;
	public float Speed => Velocity.Length;

	/// <summary>Current yaw rate in deg/s (positive = turning left / counter-clockwise).</summary>
	public float YawRate { get; private set; }

	/// <summary>Rough size of the ship on the flight plane (half the longest collider side). Used for spacing/avoidance.</summary>
	public float Radius { get; private set; } = 100f;

	public Vector3 Forward => WorldRotation.Forward.WithZ( 0 ).Normal;
	public Vector3 Right => WorldRotation.Right.WithZ( 0 ).Normal;

	public bool IsBoosting => LastInput.Boost && LastInput.Throttle > 0f;

	TimeSince _timeSinceDamaged = 999f;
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
			Body.MotionEnabled = !IsProxy;
		}

		if ( !IsProxy )
		{
			Hull = MaxHull;
			Shield = MaxShield;
		}

		if ( AutoFitCollider )
			FitCollider();

		if ( GetComponent<BoxCollider>() is BoxCollider box )
			Radius = MathF.Max( box.Scale.x, box.Scale.y ) * 0.5f;

		CreateEngineGlow();

		_lastPos = WorldPosition;
		_lastYaw = WorldRotation.Angles().yaw;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || !Body.IsValid() )
			return;

		var dt = Time.Delta;
		var input = Pilot.IsValid() ? Pilot.BuildInput( this ) : ShipInput.None;
		LastInput = input;

		ApplyThrust( input, dt );
		ApplyRotation( input, dt );
		RegenShield( dt );
		OnShipFixedUpdate( input, dt );

		var output = MathF.Max( input.Throttle, 0f ) + MathF.Abs( input.Strafe ) * 0.3f;
		EngineOutput = output * (IsBoosting ? 1.8f : 1f);
	}

	protected override void OnUpdate()
	{
		UpdateVisuals( Time.Delta );
	}

	// ───────────────────────────── Commands ─────────────────────────────

	public void ToggleFlightMode() => Mode = Mode == FlightMode.Strafe ? FlightMode.Drive : FlightMode.Strafe;
	public void ToggleFlightAssist() => FlightAssist = !FlightAssist;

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

	/// <summary>Extra per-tick logic for subclasses (owner only).</summary>
	protected virtual void OnShipFixedUpdate( in ShipInput input, float dt ) { }

	// ───────────────────────────── Damage ─────────────────────────────

	/// <summary>Shields soak first, armor reduces what gets through to the hull. Owner-authoritative.</summary>
	public virtual void TakeDamage( float amount )
	{
		if ( IsProxy || amount <= 0f ) return;

		_timeSinceDamaged = 0f;

		float absorbed = MathF.Min( Shield, amount );
		Shield -= absorbed;
		amount -= absorbed;

		if ( amount <= 0f ) return;

		Hull -= amount * 100f / (100f + MathF.Max( 0f, Armor ));
		if ( Hull <= 0f )
		{
			Hull = 0f;
			OnDestroyed();
		}
	}

	protected virtual void OnDestroyed()
	{
		Log.Info( $"{DisplayName} destroyed" );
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
		box.Scale = new Vector3( size.x * 0.85f, size.y * 0.75f, MathF.Max( size.z, 32f ) );
	}

	void CreateEngineGlow()
	{
		var box = GetComponent<BoxCollider>();
		float back = box.IsValid() ? box.Center.x - box.Scale.x * 0.5f : -80f;
		float length = box.IsValid() ? box.Scale.x : 160f;

		var go = new GameObject( GameObject, true, "Engine Glow" );
		go.LocalPosition = new Vector3( back - 20f, 0, 0 );
		go.NetworkMode = NetworkMode.Never;

		_engineLight = go.Components.Create<PointLight>();
		_engineLight.Radius = length * 1.6f;
		_engineLight.Shadows = false;
		_engineLight.LightColor = EngineColor * 0.15f;
	}
}
