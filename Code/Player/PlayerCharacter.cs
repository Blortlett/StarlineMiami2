using System;
using Sandbox.Citizen;

namespace SpaceBox;

/// <summary>
/// The player's body. Two states:
///  - Inside a ship (on foot): Hotline Miami style - WASD relative to the screen, always facing the mouse,
///    no momentum. A child of the ship, moving in its local space (walls from <see cref="ShipInterior"/>).
///  - Spacewalk (EVA), out through an <see cref="Airlock"/>: free in world space with a little jetpack drift,
///    tethered to your ship, able to use the Hand Miner on asteroids, and able to be shot.
/// Created by <see cref="PlayerPilot"/>; hidden while its player is at the helm.
/// </summary>
[Title( "Player Character" ), Category( "SpaceBox" ), Icon( "directions_walk" )]
public class PlayerCharacter : Component
{
	/// <summary>The character controlled by this machine.</summary>
	public static PlayerCharacter Local { get; private set; }

	/// <summary>Everyone currently on a spacewalk (projectiles check these for hits).</summary>
	public static readonly List<PlayerCharacter> Spacewalkers = new();

	[Property, Group( "Movement" )] public float MaxSpeed { get; set; } = 240f;
	/// <summary>Units/s² when pushing. High = snappy start.</summary>
	[Property, Group( "Movement" )] public float Acceleration { get; set; } = 2600f;
	/// <summary>Units/s² when letting go. Higher still, so you stop dead.</summary>
	[Property, Group( "Movement" )] public float Deceleration { get; set; } = 4000f;
	[Property, Group( "Movement" )] public float Radius { get; set; } = 16f;

	[Property, Group( "Spacewalk" )] public float EvaMaxSpeed { get; set; } = 420f;
	[Property, Group( "Spacewalk" )] public float EvaAcceleration { get; set; } = 900f;
	/// <summary>How quickly drift dies off when you let go (per second). Low = floaty.</summary>
	[Property, Group( "Spacewalk" )] public float EvaDrag { get; set; } = 1.6f;
	/// <summary>Max distance from the ship's airlock. Set so the ship stays on screen.</summary>
	[Property, Group( "Spacewalk" )] public float TetherLength { get; set; } = 1500f;

	[Property, Group( "Hand Miner" )] public float MinerRange { get; set; } = 650f;
	/// <summary>Rock per second.</summary>
	[Property, Group( "Hand Miner" )] public float MinerRate { get; set; } = 0.85f;

	[Property, Group( "Health" )] public float MaxHealth { get; set; } = 100f;
	[Property, Group( "Health" )] public float HealthRegen { get; set; } = 2f;
	[Sync] public float Health { get; set; } = 100f;

	public PlayerPilot Player { get; private set; }
	/// <summary>The ship you're inside (or tethered to, on a spacewalk).</summary>
	public Ship Ship { get; private set; }
	public ShipInterior Interior { get; private set; }

	public bool IsOnFoot { get; private set; } = true;

	/// <summary>Outside the ship on a spacewalk (tethered to your ship).</summary>
	public bool IsEva { get; private set; }

	/// <summary>The interactable the HUD should prompt for (nearest usable one in range).</summary>
	public Interactable Focus { get; private set; }

	/// <summary>Trader whose window is open.</summary>
	public Trader OpenTrader { get; set; }

	/// <summary>Smeltery / Crafting Station whose window is open.</summary>
	public CraftingBench OpenBench { get; set; }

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

	/// <summary>Velocity relative to the ship, in ship-local XY (inside).</summary>
	public Vector2 LocalVelocity { get; private set; }
	/// <summary>World velocity (spacewalk).</summary>
	public Vector3 EvaVelocity { get; private set; }

	static readonly string[] HotbarActions = { "Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6" };

	GameObject _body;
	CitizenAnimationHelper _anim;
	GameObject _tether, _beam;
	/// <summary>Your own ship's airlock: the tether is always anchored here.</summary>
	Airlock _airlock;
	TimeSince _sinceDamaged = 999f;

	public static PlayerCharacter Create( PlayerPilot player, ShipInterior interior )
	{
		var ship = interior.Ship;
		var go = new GameObject( ship.GameObject, true, "Character" );
		go.Flags |= GameObjectFlags.NoInterpolation; // moved every frame; never smoothed

		var c = go.Components.Create<PlayerCharacter>();
		c.Player = player;
		c.Ship = ship;
		c.Interior = interior;

		// Body: default s&box citizen, animated by the citizen helper.
		c._body = new GameObject( go, true, "Body" );
		var renderer = c._body.Components.Create<SkinnedModelRenderer>();
		renderer.Model = Model.Load( "models/citizen/citizen.vmdl" );
		c._anim = c._body.Components.Create<CitizenAnimationHelper>();
		c._anim.Target = renderer;

		go.Components.Create<BuildMode>();

		if ( Networking.IsActive ) go.NetworkSpawn( Connection.Local );

		if ( interior.SpawnPoint.IsValid() ) c.PlaceAt( interior.SpawnPoint );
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
		Spacewalkers.Remove( this );
		_tether?.Destroy();
		_beam?.Destroy();
		if ( Local == this )
		{
			if ( Interior.IsValid() ) Interior.SetLocalViewInside( false );
			Local = null;
		}
	}

	/// <summary>Stand at a marker (a child somewhere under the ship), facing its forward.</summary>
	public void PlaceAt( GameObject marker )
	{
		var rel = Interior.ToShipLocal( marker );
		LocalPosition = rel.Position.WithZ( Interior.FloorHeight );
		LocalRotation = Rotation.FromYaw( rel.Rotation.Yaw() );
		LocalVelocity = Vector2.Zero;
	}

	/// <summary>On foot = visible and walking; off = at the helm (hidden, frozen).</summary>
	public void SetOnFoot( bool onFoot )
	{
		IsOnFoot = onFoot;
		if ( !onFoot ) { OpenBench = null; if ( Build?.IsActive == true ) Build.Toggle(); }
		LocalVelocity = Vector2.Zero;
		Focus = null;
		if ( _body.IsValid() ) _body.Enabled = onFoot;
		if ( !IsProxy ) Interior?.SetLocalViewInside( onFoot && !IsEva );
	}

	// ───────────────────────────── Spacewalk ─────────────────────────────

	/// <summary>Out through an airlock (your ship's or a station's): un-parent and float just outside the hull.
	/// You stay tethered to your own ship.</summary>
	public void StartSpacewalk( Airlock airlock )
	{
		if ( IsEva || !airlock.IsValid() ) return;
		var outside = airlock.OutsidePoint;
		var leaving = airlock.Ship;
		Interior.SetLocalViewInside( false );
		OpenTrader = null; OpenBench = null;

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
		if ( !Spacewalkers.Contains( this ) ) Spacewalkers.Add( this );
	}

	/// <summary>In through an airlock (your ship or a station), standing at it inside.</summary>
	public void EnterShip( Airlock airlock )
	{
		if ( !IsEva || !airlock.IsValid() ) return;
		var interior = airlock.Ship?.GetComponentInChildren<ShipInterior>();
		if ( !interior.IsValid() ) return;
		IsEva = false;
		Spacewalkers.Remove( this );
		Ship = airlock.Ship; Interior = interior;
		GameObject.SetParent( Ship.GameObject, false );
		PlaceAt( airlock.GameObject );
		_tether?.Destroy(); _tether = null;
		_beam?.Destroy(); _beam = null;
	}

	// ───────────────────────────── Health ─────────────────────────────

	/// <summary>Damage from anywhere; applied by the owner. Only possible on a spacewalk.</summary>
	[Rpc.Owner]
	public void ApplyDamage( float amount )
	{
		if ( !IsEva || Health <= 0f ) return;
		Health = MathF.Max( 0f, Health - amount );
		_sinceDamaged = 0f;
		Scene.Camera?.AddShake( amplitude: 4f, frequency: 30f, duration: 0.15f );
		if ( Health <= 0f ) Player?.OnCharacterKilled();
	}

	/// <summary>Distance from a point to a segment, for projectile hits on spacewalkers.</summary>
	public bool SegmentHits( Vector3 from, Vector3 to, float extraRadius = 0f )
	{
		var p = WorldPosition.WithZ( 0 ); var a = from.WithZ( 0 ); var b = to.WithZ( 0 );
		var ab = b - a;
		float t = ab.LengthSquared > 0.001f ? Math.Clamp( Vector3.Dot( p - a, ab ) / ab.LengthSquared, 0f, 1f ) : 0f;
		return (a + ab * t).Distance( p ) <= Radius + 8f + extraRadius;
	}

	// ───────────────────────────── Update ─────────────────────────────

	protected override void OnUpdate()
	{
		if ( IsProxy || !Ship.IsValid() || !Interior.IsValid() ) return;

		if ( _body.IsValid() ) _body.Enabled = IsOnFoot && (IsEva || !Ship.IsDead);

		// Top-down view into the ship while walking inside (idempotent).
		Interior.SetLocalViewInside( IsOnFoot && !IsEva && !Ship.IsDead );

		if ( Health > 0f && _sinceDamaged > 5f ) Health = MathF.Min( MaxHealth, Health + HealthRegen * Time.Delta );

		if ( !IsOnFoot || (!IsEva && Ship.IsDead) ) return;

		float dt = Time.Delta;

		// Hotbar: number keys pick the held item (on foot only - they're not ship controls).
		var inv = Player?.Inventory;
		if ( inv is not null )
			for ( int i = 0; i < HotbarActions.Length; i++ )
				if ( Input.Pressed( HotbarActions[i] ) ) inv.ActiveHotbar = i;

		if ( IsEva ) { EvaMove( dt ); UpdateTether(); }
		else Move( dt );

		// Don't spin around following the mouse while it's busy in the inventory.
		if ( inv?.IsOpen != true ) Aim();
		FindFocus();

		if ( Focus.IsValid() && InputActions.Pressed( "Use", "e" ) )
			Focus.Interact( this );

		// Bench / trader windows close when you walk away (or go outside, or take the helm).
		bool TooFar( Interactable it ) => IsEva || !it.IsValid() || it.Ship != Ship
			|| (new Vector2( Interior.ToShipLocal( it.GameObject ).Position.x, Interior.ToShipLocal( it.GameObject ).Position.y ) - new Vector2( LocalPosition.x, LocalPosition.y )).Length > it.Range * 1.6f;
		if ( OpenBench is not null && TooFar( OpenBench ) ) OpenBench = null;
		if ( OpenTrader is not null && TooFar( OpenTrader ) ) OpenTrader = null;

		if ( Build?.IsActive != true ) UseHeldItem( dt );
		Animate();
	}

	Vector2 MoveInput => ScriptedMove ?? new Vector2( InputActions.Axis( "Left", "Right" ), InputActions.Axis( "Backward", "Forward" ) );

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
		var wish = new Vector2( wishLocal3.x, wishLocal3.y ) * MaxSpeed;

		// No momentum: snap toward the wish velocity, faster when stopping.
		float rate = wish.LengthSquared > 1f ? Acceleration : Deceleration;
		var vel = LocalVelocity;
		var delta = wish - vel;
		float step = rate * dt;
		vel = delta.Length <= step ? wish : vel + delta.Normal * step;

		var from = new Vector2( LocalPosition.x, LocalPosition.y );
		var to = Interior.ResolveCircle( from + vel * dt, Radius );

		// Whatever the walls removed is velocity we no longer have (no sliding off into them next frame).
		LocalVelocity = dt > 0f ? (to - from) / dt : Vector2.Zero;
		LocalPosition = new Vector3( to.x, to.y, Interior.FloorHeight );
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
		foreach ( var it in Ship.GetComponentsInChildren<Interactable>() )
		{
			var p = Interior.ToShipLocal( it.GameObject ).Position;
			float d = (new Vector2( p.x, p.y ) - me).Length;
			if ( d > it.Range || d >= best || !it.CanInteract( this ) ) continue;
			best = d;
			Focus = it;
		}
	}

	/// <summary>The held hotbar item's left-click action. For now: the Hand Miner beam, on a spacewalk.</summary>
	void UseHeldItem( float dt )
	{
		AimedMineable = null;
		var inv = Player?.Inventory;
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

	void Animate()
	{
		if ( !_anim.IsValid() ) return;

		// Inside: movement relative to the ship (so standing still on a flying ship looks still).
		var vel = IsEva ? EvaVelocity : Ship.WorldRotation * new Vector3( LocalVelocity.x, LocalVelocity.y, 0 );
		_anim.WithVelocity( vel );
		_anim.WithWishVelocity( vel );
		_anim.IsGrounded = !IsEva;
		_anim.WithLook( WorldRotation.Forward, 1f, 0.75f, 0.5f );
	}
}
