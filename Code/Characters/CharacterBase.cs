using System;
using Sandbox.Citizen;

namespace SpaceBox;

/// <summary>
/// What every person in the game shares, player or NPC:
///  - a citizen body animated by <see cref="CitizenAnimationHelper"/>;
///  - the <see cref="Ship"/> / <see cref="Interior"/> it's in, and walking in that ship's local space
///    (walls from <see cref="ShipInterior.ResolveCircle"/>, no momentum);
///  - health with regen, <see cref="ApplyDamage"/> and the projectile hit test <see cref="SegmentHits"/>;
///  - firing a hand weapon, <see cref="FireHandWeapon"/> (the shot itself is <see cref="HandWeapon"/>);
///  - a registry of every live character, <see cref="All"/>, that weapons check for hits.
/// <see cref="PlayerCharacter"/> adds input, the hotbar, spacewalks and building on top; <see cref="NpcCharacter"/> is an NPC body.
/// </summary>
public abstract class CharacterBase : Component
{
	/// <summary>Every enabled character in the scene (players and, later, NPCs).</summary>
	public static readonly List<CharacterBase> All = new();

	/// <summary>Characters on a spacewalk: the only ones ship weapons (projectiles, missiles) can hit.</summary>
	public static IEnumerable<CharacterBase> Spacewalkers => All.Where( c => c.IsValid() && c.IsEva && c.CanBeShot );

	[Property, Group( "Movement" )] public float MaxSpeed { get; set; } = 240f;
	/// <summary>Top speed while sprinting, moving the way you face (see <see cref="SprintCone"/>).</summary>
	[Property, Group( "Movement" )] public float SprintSpeed { get; set; } = 480f;
	/// <summary>Sprint only works within this many degrees of the facing direction: no sprinting sideways or backwards.</summary>
	[Property, Group( "Movement" )] public float SprintCone { get; set; } = 45f;
	/// <summary>Units/s² when pushing. High = snappy start.</summary>
	[Property, Group( "Movement" )] public float Acceleration { get; set; } = 2600f;
	/// <summary>Units/s² when letting go. Higher still, so you stop dead.</summary>
	[Property, Group( "Movement" )] public float Deceleration { get; set; } = 4000f;
	[Property, Group( "Movement" )] public float Radius { get; set; } = 16f;

	[Property, Group( "Health" )] public float MaxHealth { get; set; } = 100f;
	/// <summary>Health per second, starting 5 s after the last hit.</summary>
	[Property, Group( "Health" )] public float HealthRegen { get; set; } = 2f;
	[Sync] public float Health { get; set; } = 100f;

	/// <summary>The ship you're inside (or, for the player on a spacewalk, tethered to).</summary>
	public Ship Ship { get; protected set; }
	public ShipInterior Interior { get; protected set; }

	/// <summary>Outside a ship, floating free in world space (the player on a spacewalk, or an NPC placed in space).</summary>
	public bool IsEva { get; protected set; }

	/// <summary>Velocity relative to the ship, in ship-local XY (inside).</summary>
	public Vector2 LocalVelocity { get; protected set; }

	/// <summary>World-space velocity, for animation. Inside: the walk velocity turned by the ship (not the ship's own motion).</summary>
	public virtual Vector3 WorldVelocity => Ship.IsValid() ? Ship.WorldRotation * new Vector3( LocalVelocity.x, LocalVelocity.y, 0 ) : Vector3.Zero;

	protected GameObject Body { get; private set; }
	protected CitizenAnimationHelper Anim { get; private set; }
	protected TimeSince SinceDamaged { get; set; } = 999f;

	protected override void OnEnabled()
	{
		if ( !All.Contains( this ) ) All.Add( this );
	}

	protected override void OnDisabled()
	{
		All.Remove( this );
	}

	/// <summary>The default s&box citizen as a child "Body", animated by the citizen helper.</summary>
	protected void CreateBody()
	{
		Body = new GameObject( GameObject, true, "Body" );
		var renderer = Body.Components.Create<SkinnedModelRenderer>();
		renderer.Model = Model.Load( "models/citizen/citizen.vmdl" );
		renderer.CreateAttachments = true;   // hold_R: where a held gun goes
		Anim = Body.Components.Create<CitizenAnimationHelper>();
		Anim.Target = renderer;
	}

	/// <summary>Stand at a marker (a child somewhere under the ship), facing its forward.</summary>
	public void PlaceAt( GameObject marker )
	{
		var rel = Interior.ToShipLocal( marker );
		LocalPosition = rel.Position.WithZ( Interior.FloorHeight );
		LocalRotation = Rotation.FromYaw( rel.Rotation.Yaw() );
		LocalVelocity = Vector2.Zero;
	}

	// ───────────────────────────── Walking ─────────────────────────────

	/// <summary>One step of walking inside the ship. <paramref name="wishLocal"/> is ship-local XY, length 0..1.
	/// No momentum: snaps toward the wish velocity, faster when stopping; walls stop you dead.
	/// <paramref name="sprint"/>: go at <see cref="SprintSpeed"/>, but only while moving within <see cref="SprintCone"/>
	/// of where the character faces (its local yaw); otherwise it's a walk.</summary>
	protected void WalkLocal( Vector2 wishLocal, float dt, bool sprint = false )
	{
		IsSprinting = sprint && wishLocal.LengthSquared > 0.01f && FacingWithin( wishLocal, SprintCone );
		var wish = wishLocal * (IsSprinting ? SprintSpeed : MaxSpeed);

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

	/// <summary>Sprinting this frame (set by <see cref="WalkLocal"/>).</summary>
	public bool IsSprinting { get; private set; }

	/// <summary>Is ship-local direction <paramref name="dirLocal"/> within <paramref name="degrees"/> of our facing?</summary>
	bool FacingWithin( Vector2 dirLocal, float degrees )
	{
		var f = LocalRotation.Forward;
		var facing = new Vector2( f.x, f.y ).Normal;
		return Vector2.Dot( facing, dirLocal.Normal ) >= MathF.Cos( degrees.DegreeToRadian() );
	}

	/// <summary>Feed the citizen animator this frame's movement and facing.</summary>
	protected void Animate()
	{
		if ( !Anim.IsValid() ) return;

		// Inside: movement relative to the ship (so standing still on a flying ship looks still).
		var vel = WorldVelocity;
		Anim.WithVelocity( vel );
		Anim.WithWishVelocity( vel );
		Anim.IsGrounded = !IsEva;
		Anim.WithLook( WorldRotation.Forward, 1f, 0.75f, 0.5f );
		UpdateHeld();
	}

	ItemDefinition _shownHeld;
	GameObject _heldModel;

	/// <summary>The model in the character's hand right now (for tests / tuning), or null.</summary>
	public GameObject HeldModelObject => _heldModel;

	/// <summary>Hold pose and hand model for <see cref="HeldWeapon"/>: the citizen's own pistol/rifle animations
	/// (pose, aim, fire, reload) come from its hold type; the gun model rides the hold_R hand attachment.</summary>
	void UpdateHeld()
	{
		var gun = HeldWeapon;
		Anim.HoldType = gun?.HoldType ?? CitizenAnimationHelper.HoldTypes.None;
		Anim.Handedness = gun?.Handedness ?? CitizenAnimationHelper.Hand.Both;
		if ( gun == _shownHeld && (gun?.HeldModel is null || _heldModel.IsValid()) ) return;

		_shownHeld = gun;
		_heldModel?.Destroy();
		_heldModel = null;
		if ( gun is null ) return;
		Anim.TriggerDeploy();

		if ( gun.HeldModel is not Model model || Anim.Target.GetAttachmentObject( "hold_R" ) is not GameObject hand ) return;
		_heldModel = new GameObject( hand, true, "Held Item" );
		_heldModel.NetworkMode = NetworkMode.Never;
		_heldModel.Flags |= GameObjectFlags.NotSaved;
		_heldModel.LocalPosition = gun.HeldOffset;
		_heldModel.LocalRotation = gun.HeldAngles;
		_heldModel.LocalScale = gun.HeldScale;
		var r = _heldModel.Components.Create<ModelRenderer>();
		r.Model = model;
	}

	// ───────────────────────────── Health ─────────────────────────────

	/// <summary>Regen after 5 s without damage. Call once a frame from the owner.</summary>
	protected void RegenHealth()
	{
		if ( Health > 0f && SinceDamaged > 5f ) Health = MathF.Min( MaxHealth, Health + HealthRegen * Time.Delta );
	}

	/// <summary>Can shots and bolts hit this character right now (alive, and for the player: on foot, not at the helm)?</summary>
	public virtual bool CanBeShot => Health > 0f;

	/// <summary>Damage from anywhere; applied by the owner. <paramref name="attacker"/> is the shooter's ship or
	/// character (null if unknown). Whether it lands is up to <see cref="CanBeDamaged"/>.</summary>
	[Rpc.Owner]
	public void ApplyDamage( float amount, GameObject attacker = null )
	{
		if ( Health <= 0f || !CanBeDamaged( attacker ) ) return;
		Health = MathF.Max( 0f, Health - amount );
		SinceDamaged = 0f;
		Wanted.ReportDamage( GameObject, attacker );   // hurting an NPC near the station is a crime
		OnDamaged( amount, attacker );
		if ( Health <= 0f ) OnKilled( attacker );
	}

	/// <summary>The damage rule: anything hurts you on a spacewalk; inside a ship only a hand weapon fired aboard
	/// that same ship does (ship weapons can't reach you in there).</summary>
	protected virtual bool CanBeDamaged( GameObject attacker ) => IsEva || ShotAboardSameShip( attacker );

	/// <summary>Is <paramref name="attacker"/> a character standing inside the same ship as us (so its damage is a
	/// hand-weapon shot fired aboard)? Characters are the only attackers that are characters; ship weapons pass ships.</summary>
	protected bool ShotAboardSameShip( GameObject attacker )
	{
		if ( IsEva || !Ship.IsValid() || !attacker.IsValid() ) return false;
		var c = attacker.GetComponent<CharacterBase>();
		return c.IsValid() && c != this && !c.IsEva && c.Ship == Ship;
	}

	/// <summary>Damage landed (owner side).</summary>
	protected virtual void OnDamaged( float amount, GameObject attacker ) { }

	/// <summary>Health hit zero (owner side).</summary>
	protected virtual void OnKilled( GameObject attacker ) { }

	/// <summary>Does the segment from→to (flattened to the play plane) pass within reach of this character?
	/// World space; used for projectile hits on spacewalkers.</summary>
	public bool SegmentHits( Vector3 from, Vector3 to, float extraRadius = 0f )
	{
		var p = WorldPosition.WithZ( 0 ); var a = from.WithZ( 0 ); var b = to.WithZ( 0 );
		var ab = b - a;
		float t = ab.LengthSquared > 0.001f ? Math.Clamp( Vector3.Dot( p - a, ab ) / ab.LengthSquared, 0f, 1f ) : 0f;
		return (a + ab * t).Distance( p ) <= Radius + 8f + extraRadius;
	}

	// ───────────────────────────── Hand weapons ─────────────────────────────

	/// <summary>Shots actually fired (not dry clicks). For tests and the HUD.</summary>
	public int ShotsFired { get; protected set; }

	/// <summary>The hand weapon this character is holding (null if none).</summary>
	public virtual ItemDefinition HeldWeapon => null;

	TimeSince _sinceShot = 999f;

	/// <summary>Fire the held hand weapon at a world point, if its fire interval has passed. Uses one round of its
	/// <see cref="ItemDefinition.AmmoItem"/> (<see cref="TakeRound"/>); with none it clicks empty. Semi-auto vs automatic is
	/// the caller's business (when to call); this only enforces the rate. One method so it can become a host RPC.</summary>
	public ShotResult FireHandWeapon( Vector3 aim )
	{
		var gun = HeldWeapon;
		if ( gun is null || !gun.IsHandWeapon ) return ShotResult.NoWeapon;
		if ( _sinceShot < gun.FireInterval ) return ShotResult.Cooldown;
		_sinceShot = 0f;

		if ( gun.AmmoItem is not null && !TakeRound( gun.AmmoItem ) )
		{
			OnDryFire( gun );
			return ShotResult.Empty;
		}

		ShotsFired++;
		Anim?.Target?.Set( "b_attack", true );   // the hold type's fire animation (recoil)
		HandWeapon.Fire( this, gun, aim );
		return ShotResult.Fired;
	}

	/// <summary>Damage one shot of <paramref name="gun"/> does when this character fires it. Default: the gun's own
	/// <see cref="ItemDefinition.Damage"/>; a captain fires the same pistol weaker.</summary>
	public virtual float HandWeaponDamage( ItemDefinition gun ) => gun.Damage;

	/// <summary>Use one round. Default: unlimited.</summary>
	protected virtual bool TakeRound( ItemDefinition ammo ) => true;

	/// <summary>Rounds available for the held weapon (for the HUD). Default: unlimited.</summary>
	public virtual int RoundsLeft( ItemDefinition ammo ) => int.MaxValue;

	/// <summary>Pulled the trigger with no ammo.</summary>
	protected virtual void OnDryFire( ItemDefinition gun ) { }
}
