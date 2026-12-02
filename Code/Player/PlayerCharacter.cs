using System;
using Sandbox.Citizen;

namespace SpaceBox;

/// <summary>
/// The player's body when walking around inside a ship. Hotline Miami style: WASD moves relative to
/// the screen, the body always faces the mouse, and there's no momentum - it gets up to speed almost
/// instantly and stops dead when you let go.
///
/// It's a child of the ship and moves purely in the ship's local space, so the ship's movement, turning
/// and collision spins carry it along for free. Walls come from <see cref="ShipInterior"/> (2D maths, no
/// physics). Created by <see cref="PlayerPilot"/>; hidden while its player is at the helm.
/// </summary>
[Title( "Player Character" ), Category( "SpaceBox" ), Icon( "directions_walk" )]
public class PlayerCharacter : Component
{
	/// <summary>The character controlled by this machine.</summary>
	public static PlayerCharacter Local { get; private set; }

	[Property, Group( "Movement" )] public float MaxSpeed { get; set; } = 240f;
	/// <summary>Units/s² when pushing. High = snappy start.</summary>
	[Property, Group( "Movement" )] public float Acceleration { get; set; } = 2600f;
	/// <summary>Units/s² when letting go. Higher still, so you stop dead.</summary>
	[Property, Group( "Movement" )] public float Deceleration { get; set; } = 4000f;
	[Property, Group( "Movement" )] public float Radius { get; set; } = 16f;

	public PlayerPilot Player { get; private set; }
	public Ship Ship { get; private set; }
	public ShipInterior Interior { get; private set; }

	public bool IsOnFoot { get; private set; } = true;

	/// <summary>Outside the ship on a spacewalk (tethered to your ship).</summary>
	public bool IsEva { get; protected set; }

	[Property, Group( "Health" )] public float MaxHealth { get; set; } = 100f;
	[Sync] public float Health { get; set; } = 100f;

	static readonly string[] HotbarActions = { "Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6" };

	/// <summary>The interactable the HUD should prompt for (nearest usable one in range).</summary>
	public Interactable Focus { get; private set; }

	/// <summary>
	/// For automated tests: when set, replaces WASD (x = right, y = up, screen-relative, -1..1).
	/// </summary>
	public Vector2? ScriptedMove { get; set; }

	/// <summary>Velocity relative to the ship, in ship-local XY.</summary>
	public Vector2 LocalVelocity { get; private set; }

	GameObject _body;
	CitizenAnimationHelper _anim;

	public static PlayerCharacter Create( PlayerPilot player, ShipInterior interior )
	{
		var ship = interior.Ship;
		var go = new GameObject( ship.GameObject, true, "Character" );
		go.Flags |= GameObjectFlags.NoInterpolation; // moved every frame in local space; never smoothed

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

		if ( Networking.IsActive ) go.NetworkSpawn( Connection.Local );

		if ( interior.SpawnPoint.IsValid() ) c.PlaceAt( interior.SpawnPoint );
		else go.LocalPosition = new Vector3( 0, 0, interior.FloorHeight );

		c.SetOnFoot( true );
		return c;
	}

	protected override void OnStart()
	{
		if ( !IsProxy ) Local = this;
	}

	protected override void OnDestroy()
	{
		if ( Local == this )
		{
			Interior?.SetLocalViewInside( false );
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
		LocalVelocity = Vector2.Zero;
		Focus = null;
		if ( _body.IsValid() ) _body.Enabled = onFoot;
		if ( !IsProxy ) Interior?.SetLocalViewInside( onFoot );
	}

	protected override void OnUpdate()
	{
		if ( IsProxy || !Ship.IsValid() || !Interior.IsValid() ) return;

		// Dead ship: nothing to stand on until it respawns.
		if ( _body.IsValid() ) _body.Enabled = IsOnFoot && !Ship.IsDead;

		// Top-down view into the ship while walking (idempotent; also covers spawn-order and camera changes).
		Interior.SetLocalViewInside( IsOnFoot && !Ship.IsDead );

		if ( !IsOnFoot || Ship.IsDead ) return;

		float dt = Time.Delta;

		// Hotbar: number keys pick the held item (on foot only - they're not ship controls).
		var inv = Player?.Inventory;
		if ( inv is not null )
			for ( int i = 0; i < HotbarActions.Length; i++ )
				if ( Input.Pressed( HotbarActions[i] ) ) inv.ActiveHotbar = i;

		Move( dt );
		// Don't spin around following the mouse while it's busy in the inventory.
		if ( inv?.IsOpen != true ) Aim();
		FindFocus();

		if ( Focus.IsValid() && InputActions.Pressed( "Use", "e" ) )
			Focus.Interact( this );

		Animate();
	}

	void Move( float dt )
	{
		// WASD relative to the screen. The on-foot camera turns with the ship, but use its real
		// orientation so input stays right during camera transitions.
		var cam = Scene.Camera;
		var up = cam.IsValid() ? cam.WorldRotation.Up.WithZ( 0 ).Normal : Ship.Forward;
		var right = cam.IsValid() ? cam.WorldRotation.Right.WithZ( 0 ).Normal : Ship.Right;

		var move = ScriptedMove ?? new Vector2( InputActions.Axis( "Left", "Right" ), InputActions.Axis( "Backward", "Forward" ) );
		var wishWorld = up * move.y + right * move.x;
		if ( wishWorld.Length > 1f ) wishWorld = wishWorld.Normal;

		var wishLocal3 = Ship.WorldRotation.Inverse * wishWorld;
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

	void Aim()
	{
		var mouse = PlayerPilot.MouseOnPlane( WorldPosition.z );
		if ( mouse is not Vector3 m ) return;

		var dirWorld = (m - WorldPosition).WithZ( 0 );
		if ( dirWorld.LengthSquared < 1f ) return;

		var dirLocal = Ship.WorldRotation.Inverse * dirWorld;
		LocalRotation = Rotation.FromYaw( MathF.Atan2( dirLocal.y, dirLocal.x ).RadianToDegree() );
	}

	void FindFocus()
	{
		Focus = null;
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

	void Animate()
	{
		if ( !_anim.IsValid() ) return;

		// Animate from movement relative to the ship (not world), so standing still on a flying ship looks still.
		var worldVel = Ship.WorldRotation * new Vector3( LocalVelocity.x, LocalVelocity.y, 0 );
		_anim.WithVelocity( worldVel );
		_anim.WithWishVelocity( worldVel );
		_anim.IsGrounded = true;
		_anim.WithLook( WorldRotation.Forward, 1f, 0.75f, 0.5f );
	}
}
