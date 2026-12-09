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
	/// <summary>Kept by the host: only the host damages, heals and kills (see <see cref="ApplyDamage"/>).</summary>
	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = 100f;

	/// <summary>The ship you're inside (or, for the player on a spacewalk, tethered to).</summary>
	public Ship Ship { get; protected set; }
	public ShipInterior Interior { get; protected set; }

	/// <summary>Outside a ship, floating free in world space (the player on a spacewalk, or an NPC placed in space).</summary>
	[Sync] public bool IsEva { get; protected set; }

	/// <summary>Velocity relative to the ship, in ship-local XY (inside).</summary>
	public Vector2 LocalVelocity { get; protected set; }

	/// <summary>World-space velocity, for animation. Inside: the walk velocity turned by the ship (not the ship's own motion).</summary>
	public virtual Vector3 WorldVelocity => Ship.IsValid() ? Ship.WorldRotation * new Vector3( LocalVelocity.x, LocalVelocity.y, 0 ) : Vector3.Zero;

	protected GameObject Body { get; private set; }
	protected CitizenAnimationHelper Anim { get; private set; }

	bool _bodyShown = true;
	bool _bodyCulled;

	/// <summary>Should the body be drawn, as far as the game is concerned (hidden at the helm, flying, ...)? Owners set it and
	/// it's published as <see cref="NetBodyShown"/>. What's actually on screen also depends on <see cref="BodyCulled"/>.</summary>
	protected bool BodyShown
	{
		get => _bodyShown;
		set { _bodyShown = value; ApplyBodyEnabled(); }
	}

	/// <summary>This machine's camera can't see the body (<see cref="CharacterCulling"/>), so it's switched off here: no
	/// animation, skinning or clothes to pay for. Purely local and visual; gameplay never reads it.</summary>
	public bool BodyCulled
	{
		get => _bodyCulled;
		set { if ( _bodyCulled == value ) return; _bodyCulled = value; ApplyBodyEnabled(); }
	}

	void ApplyBodyEnabled()
	{
		if ( Body.IsValid() ) Body.Enabled = _bodyShown && !_bodyCulled;
	}
	protected TimeSince SinceDamaged { get; set; } = 999f;

	protected override void OnEnabled()
	{
		if ( !All.Contains( this ) ) All.Add( this );
	}

	protected override void OnDisabled()
	{
		All.Remove( this );
		MeleeSlots.ReleaseAll( this );
		_meleeSlots?.Clear();
	}

	// ───────────────────────────── Melee slots ─────────────────────────────

	MeleeSlots _meleeSlots;

	/// <summary>The spots melee attackers reserve around this character (host only; see <see cref="SpaceBox.MeleeSlots"/>).</summary>
	public MeleeSlots MeleeSlots => _meleeSlots ??= new MeleeSlots( this );

	/// <summary>How many neighbouring melee spots this character takes as an attacker (a big brute: 2+).</summary>
	public virtual int MeleeSlotWidth => 1;

	/// <summary>The default s&box citizen as a child "Body", animated by the citizen helper.</summary>
	protected void CreateBody()
	{
		Body = new GameObject( GameObject, true, "Body" );
		var renderer = Body.Components.Create<SkinnedModelRenderer>();
		renderer.Model = Model.Load( "models/citizen/citizen.vmdl" );
		renderer.CreateAttachments = true;   // hold_R: where a held gun goes
		Anim = Body.Components.Create<CitizenAnimationHelper>();
		Anim.Target = renderer;
		ApplyBodyEnabled();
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
	/// of where the character faces (its local yaw); otherwise it's a walk. Only players sprint: for NPCs it's ignored.</summary>
	protected void WalkLocal( Vector2 wishLocal, float dt, bool sprint = false )
	{
		IsSprinting = sprint && this is PlayerCharacter && wishLocal.LengthSquared > 0.01f && FacingWithin( wishLocal, SprintCone );
		var wish = wishLocal * (IsSprinting ? SprintSpeed : MaxSpeed);

		float rate = wish.LengthSquared > 1f ? Acceleration : Deceleration;
		var vel = LocalVelocity;
		var delta = wish - vel;
		float step = rate * dt;
		vel = delta.Length <= step ? wish : vel + delta.Normal * step;

		var from = new Vector2( LocalPosition.x, LocalPosition.y );
		var to = Interior.ResolveCircle( from + vel * dt, Radius, this );   // (locked house doors too)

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

	/// <summary>Feed the citizen animator this frame's movement and facing. The owner calls it from its update and
	/// publishes what other machines need (<see cref="NetVelocity"/>, <see cref="NetHeldWeapon"/>); on a proxy
	/// <see cref="ProxyUpdate"/> calls it with those synced values.</summary>
	protected void Animate()
	{
		if ( !Anim.IsValid() ) return;

		// Inside: movement relative to the ship (so standing still on a flying ship looks still).
		var vel = IsProxy ? NetVelocity : WorldVelocity;
		if ( !IsProxy )
		{
			// (Only when changed: a synced property's setter isn't free, and this runs for every character every frame.)
			if ( NetVelocity != vel ) NetVelocity = vel;
			var held = HeldWeapon?.ResourcePath;
			if ( NetHeldWeapon != held ) NetHeldWeapon = held;
			UpdateReload();
			UpdateSwing();
		}
		if ( _bodyCulled ) return;   // nobody here can see it: the rest only feeds the (switched off) body

		UpdateOutfit();
		HookFootsteps();
		Anim.WithVelocity( vel );
		Anim.WithWishVelocity( vel );
		Anim.IsGrounded = !IsEva;
		Anim.WithLook( WorldRotation.Forward, 1f, 0.75f, 0.5f );
		Anim.DuckLevel = Crouching ? 1f : 0f;
		UpdateHeld();
	}

	// ───────────────────────────── Footsteps ─────────────────────────────
	// The citizen animgraph fires a footstep event as each foot lands. Every machine animates every character itself,
	// so each plays its own footsteps locally: nothing goes over the network.

	const string FootstepSoundPath = "sounds/footsteps/footstep.sound";
	/// <summary>Ignore a second footstep this soon after the last (blended animations can fire both).</summary>
	const float FootstepMinGap = 0.15f;
	/// <summary>Slower than this (units/s) is standing/turning on the spot: no footsteps.</summary>
	const float FootstepMinSpeed = 20f;
	/// <summary>Loudness of your own footsteps. The overhead camera is the listener and far too high for 3D sound,
	/// so footsteps play flat (like the radios) and fade by flat distance from the local player's character.</summary>
	const float FootstepVolume = 0.3f;
	/// <summary>Other characters' footsteps are this loud next to you…</summary>
	const float FootstepOthersVolume = 0.225f;
	/// <summary>…and fade out to nothing by this flat distance (units) from you.</summary>
	const float FootstepRange = 900f;

	SkinnedModelRenderer _footstepRenderer;
	RealTimeSince _sinceFootstep;

	/// <summary>Footsteps this character has played on this machine (for tests).</summary>
	public int FootstepCount { get; private set; }

	void HookFootsteps()
	{
		if ( Anim.Target is not SkinnedModelRenderer r || r == _footstepRenderer ) return;
		if ( _footstepRenderer.IsValid() ) _footstepRenderer.OnFootstepEvent -= OnFootstep;
		_footstepRenderer = r;
		r.OnFootstepEvent += OnFootstep;
	}

	void OnFootstep( SceneModel.FootstepEvent e )
	{
		if ( IsEva || _sinceFootstep < FootstepMinGap ) return;
		var vel = IsProxy ? NetVelocity : WorldVelocity;
		if ( vel.WithZ( 0 ).Length < FootstepMinSpeed ) return;
		if ( ResourceLibrary.Get<SoundEvent>( FootstepSoundPath ) is not SoundEvent sound ) return;
		var me = PlayerPilot.Local?.Character;
		float volume;
		if ( me == this ) volume = FootstepVolume;
		else
		{
			if ( !me.IsValid() || me.IsEva ) return;
			float d = (me.WorldPosition - WorldPosition).WithZ( 0 ).Length;
			float t = Math.Clamp( 1f - d / FootstepRange, 0f, 1f );
			volume = FootstepOthersVolume * t * t;
		}
		_sinceFootstep = 0;
		FootstepCount++;
		if ( volume <= 0.01f ) return;
		var h = Sound.Play( sound );
		if ( h.IsValid() ) h.Volume = volume;
	}

	// ───────────────────────────── Network ─────────────────────────────
	// The owner simulates a character; every other machine has a proxy that only draws it. The body and its animator
	// come along with the network spawn, but the C# state that drives them (inventory, ship, velocity) doesn't, so the
	// owner publishes what a proxy needs to draw it and the proxy animates itself from that.

	/// <summary>World-space walk velocity (what the animator gets), published by the owner for proxies.</summary>
	[Sync( SyncFlags.Interpolate )] public Vector3 NetVelocity { get; set; }

	/// <summary>Resource path of the hand weapon in this character's hand (null = none), published by the owner.</summary>
	[Sync] public string NetHeldWeapon { get; set; }

	/// <summary>Crouched down (a cowering scientist), set by the owner.</summary>
	[Sync] public bool Crouching { get; set; }

	/// <summary>The body's visibility, pose (a corpse lies flat) and tint, published by the owner.</summary>
	[Sync] public bool NetBodyShown { get; set; } = true;
	[Sync( SyncFlags.Interpolate )] public Rotation NetBodyRotation { get; set; } = Rotation.Identity;
	[Sync] public Color NetBodyTint { get; set; } = Color.White;

	/// <summary>What this character wears: a <see cref="Wardrobe"/> resource path (or <see cref="AvatarOutfit"/>), plus
	/// the seed that picks the outfit from it. Set by the owner with <see cref="Wear"/>; every machine dresses its own
	/// copy of the body from these two values, so the clothes themselves are never sent.</summary>
	[Sync] public string NetWardrobe { get; set; }
	[Sync] public int NetOutfitSeed { get; set; }

	/// <summary><see cref="NetWardrobe"/> value meaning "the owning player's own s&box avatar".</summary>
	public const string AvatarOutfit = "avatar";

	// What the body was last dressed in (compared every frame without allocating).
	bool _dressed;
	string _wornWardrobe;
	int _wornSeed;
	readonly List<ItemDefinition> _wornArmor = new();

	/// <summary>Owner: dress in an outfit from <paramref name="wardrobePath"/> picked by <paramref name="seed"/>.</summary>
	public void Wear( string wardrobePath, int seed )
	{
		NetWardrobe = wardrobePath;
		NetOutfitSeed = seed;
		UpdateOutfit();
	}

	/// <summary>Is what we're dressed in still what we should wear (no allocation: runs every frame for every character)?</summary>
	bool OutfitCurrent()
	{
		if ( !_dressed || _wornWardrobe != NetWardrobe || _wornSeed != NetOutfitSeed ) return false;
		int i = 0;
		foreach ( var a in WornArmor )
		{
			if ( i >= _wornArmor.Count || _wornArmor[i] != a ) return false;
			i++;
		}
		return i == _wornArmor.Count;
	}

	/// <summary>Dress the body if what it should wear changed (owner and proxies alike; cheap when nothing did).</summary>
	protected void UpdateOutfit()
	{
		if ( OutfitCurrent() ) return;
		if ( Body?.GetComponent<SkinnedModelRenderer>( true ) is not SkinnedModelRenderer r ) return;
		var armor = WornArmor.ToList();
		_dressed = true;
		_wornWardrobe = NetWardrobe;
		_wornSeed = NetOutfitSeed;
		_wornArmor.Clear();
		_wornArmor.AddRange( armor );

		if ( string.IsNullOrEmpty( NetWardrobe ) ) Outfits.Undress( r );
		else if ( NetWardrobe == AvatarOutfit ) Outfits.Dress( r, Outfits.WithArmor( AvatarClothing(), armor ) );
		else if ( Wardrobe.Get( NetWardrobe ) is Wardrobe w )
		{
			r.Tint = Color.White;
			Outfits.Dress( r, Outfits.WithArmor( w.Build( NetOutfitSeed ), armor ) );
		}
		else Outfits.Undress( r );
	}

	/// <summary>The owning player's own s&box avatar (owned items only).</summary>
	public ClothingContainer AvatarClothing()
	{
		var owner = Network.Owner;
		return owner is not null ? ClothingContainer.CreateFromConnection( owner ) : ClothingContainer.CreateFromLocalUser();
	}

	/// <summary>What this character looks like now, armor included (the inventory's character preview).</summary>
	public ClothingContainer CurrentOutfit()
	{
		if ( string.IsNullOrEmpty( NetWardrobe ) ) return new ClothingContainer();
		var baseOutfit = NetWardrobe == AvatarOutfit ? AvatarClothing() : Wardrobe.Get( NetWardrobe )?.Build( NetOutfitSeed ) ?? new ClothingContainer();
		return Outfits.WithArmor( baseOutfit, WornArmor );
	}

	string _netHeldPath;
	ItemDefinition _netHeld;

	/// <summary>The weapon to show in the hand: our own <see cref="HeldWeapon"/>, or on a proxy the synced one.</summary>
	public ItemDefinition ShownWeapon
	{
		get
		{
			if ( !IsProxy ) return HeldWeapon;
			if ( _netHeldPath != NetHeldWeapon )
			{
				_netHeldPath = NetHeldWeapon;
				_netHeld = string.IsNullOrEmpty( NetHeldWeapon ) ? null : ResourceLibrary.Get<ItemDefinition>( NetHeldWeapon );
			}
			return _netHeld;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || !Body.IsValid() ) return;
		if ( NetBodyShown != BodyShown ) NetBodyShown = BodyShown;
		var rot = Body.LocalRotation;
		if ( NetBodyRotation != rot ) NetBodyRotation = rot;
		if ( Anim.IsValid() && Anim.Target is SkinnedModelRenderer r && NetBodyTint != r.Tint ) NetBodyTint = r.Tint;
	}

	GameObject _proxyParent;

	/// <summary>A proxy's whole update: find the body that came with the network spawn, work out the ship from our
	/// parent (so hand-weapon hits and damage rules see it aboard), apply the owner's body state and animate.</summary>
	protected void ProxyUpdate()
	{
		if ( !Anim.IsValid() )
		{
			Body = GameObject.Children.FirstOrDefault( c => c.Name == "Body" );
			Anim = Body?.GetComponent<CitizenAnimationHelper>( true );
			if ( !Anim.IsValid() ) return;
		}

		if ( GameObject.Parent != _proxyParent )
		{
			_proxyParent = GameObject.Parent;
			if ( !IsEva )
			{
				Ship = _proxyParent?.GetComponentInParent<Ship>( true );
				Interior = Ship?.GetComponentInChildren<ShipInterior>();
			}
		}

		BodyShown = NetBodyShown;   // (also re-asserts our own culling over whatever the network spawn carried)
		Body.LocalRotation = NetBodyRotation;
		if ( Anim.Target is SkinnedModelRenderer r && r.Tint != NetBodyTint ) r.Tint = NetBodyTint;
		if ( NetBodyShown && !BodyCulled ) Animate();
	}

	// ───────────────────────────── Held weapon ─────────────────────────────

	ItemDefinition _shownHeld;
	GameObject _heldModel;

	/// <summary>The model in the character's hand right now (for tests / tuning), or null.</summary>
	public GameObject HeldModelObject => _heldModel;

	/// <summary>Hold pose and hand model for <see cref="ShownWeapon"/>: the citizen's own pistol/rifle animations
	/// (pose, aim, fire, reload) come from its hold type; the gun model rides the hold_R hand attachment.</summary>
	void UpdateHeld()
	{
		var gun = ShownWeapon;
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
		if ( gun.HeldMaterial is not null ) r.MaterialOverride = gun.HeldMaterial;
	}

	// ───────────────────────────── Health ─────────────────────────────

	/// <summary>Regen after 5 s without damage. Call once a frame on the host (<see cref="Net.IsAuthority"/>).</summary>
	protected void RegenHealth()
	{
		if ( Health > 0f && SinceDamaged > 5f ) Health = MathF.Min( MaxHealth, Health + HealthRegen * Time.Delta );
		TickHealOverTime();
	}

	/// <summary>Health still to come from a heal over time (a burger), host-kept. The HUD shows it as the see-through
	/// part of the health bar. Any damage cuts it to 0 (<see cref="ApplyDamage"/>); what was already healed stays.</summary>
	[Sync( SyncFlags.FromHost )] public float PendingHeal { get; set; }
	/// <summary>Health per second <see cref="PendingHeal"/> comes in at.</summary>
	[Sync( SyncFlags.FromHost )] public float PendingHealRate { get; set; }

	/// <summary>Host: heal <paramref name="amount"/>, at once (<paramref name="duration"/> 0) or spread over
	/// <paramref name="duration"/> seconds. Heals over time stack: the amounts add, the faster rate wins.</summary>
	public void Heal( float amount, float duration = 0f )
	{
		if ( amount <= 0f || Health <= 0f ) return;
		if ( duration <= 0f ) { Health = MathF.Min( MaxHealth, Health + amount ); return; }
		PendingHeal = MathF.Min( PendingHeal + amount, MathF.Max( 0f, MaxHealth - Health ) );
		PendingHealRate = MathF.Max( PendingHealRate, amount / duration );
	}

	void TickHealOverTime()
	{
		if ( PendingHeal <= 0f ) return;
		if ( Health <= 0f || Health >= MaxHealth ) { PendingHeal = 0f; PendingHealRate = 0f; return; }
		float step = MathF.Min( PendingHeal, PendingHealRate * Time.Delta );
		Health = MathF.Min( MaxHealth, Health + step );
		PendingHeal -= step;
		if ( PendingHeal <= 0.001f ) { PendingHeal = 0f; PendingHealRate = 0f; }
	}

	/// <summary>Can shots and bolts hit this character right now (alive, and for the player: on foot, not at the helm)?</summary>
	public virtual bool CanBeShot => Health > 0f;

	/// <summary>Damage from anywhere; applied by the host, so a modified client can't shrug it off.
	/// <paramref name="attacker"/> is the shooter's ship or character (null if unknown). Whether it lands is up to
	/// <see cref="CanBeDamaged"/>. The character's owner then hears about it through <see cref="DamageLanded"/>.
	/// <paramref name="weapon"/>: resource path of the hand weapon that did it, if one did (for the victim's screen shake).</summary>
	[Rpc.Host]
	public void ApplyDamage( float amount, GameObject attacker = null, string weapon = null )
	{
		if ( amount <= 0f || Health <= 0f || !CanBeDamaged( attacker ) ) return;
		if ( !DamageCheck.Allow( attacker, GameObject, amount ) ) return;
		amount *= 1f - Math.Clamp( ArmorProtection, 0f, MaxArmorProtection ) / 100f;
		Health = MathF.Max( 0f, Health - amount );
		SinceDamaged = 0f;
		PendingHeal = 0f;   // a hit cuts off any heal over time (keep what's come in so far)
		PendingHealRate = 0f;
		Wanted.ReportDamage( GameObject, attacker, killed: Health <= 0f );   // killing a civilian or a cop is a crime
		if ( Health <= 0f )
		{
			MeleeSlots.ReleaseAll( this );   // as an attacker; its own spots clear themselves (target dead)
			OnHostKilled( attacker );
			NpcCharacter.HeardDeath( this );   // scientists nearby run
		}
		DamageLanded( amount, attacker, Health <= 0f, weapon );
	}

	/// <summary>Owner: the host applied damage (and maybe killed us). Camera shake, NPC reactions, player death.</summary>
	[Rpc.Owner]
	void DamageLanded( float amount, GameObject attacker, bool killed, string weapon )
	{
		OnDamaged( amount, attacker, string.IsNullOrEmpty( weapon ) ? null : ResourceLibrary.Get<ItemDefinition>( weapon ) );
		if ( killed ) OnKilled( attacker );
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

	/// <summary>Most of the damage worn armor can take away, in %.</summary>
	public const float MaxArmorProtection = 90f;

	/// <summary>Protection of the armor this character wears: the % cut from each hit (players only; host side).</summary>
	public virtual float ArmorProtection => 0f;

	/// <summary>Armor worn over the outfit (players only), head first. Every machine reads it to dress its copy of the body.</summary>
	public virtual IEnumerable<ItemDefinition> WornArmor => Enumerable.Empty<ItemDefinition>();

	/// <summary>Damage landed (owner side). <paramref name="weapon"/>: the hand weapon that did it, if one did.</summary>
	protected virtual void OnDamaged( float amount, GameObject attacker, ItemDefinition weapon ) { }

	/// <summary>Health hit zero (owner side).</summary>
	protected virtual void OnKilled( GameObject attacker ) { }

	/// <summary>Health hit zero (host side, before the owner hears). What the death costs is settled here.</summary>
	protected virtual void OnHostKilled( GameObject attacker ) { }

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

	ItemDefinition _reloading;
	TimeSince _sinceLoad;

	// The rounds in a magazine belong to the gun (ItemStack.Loaded, NpcCharacter.WeaponLoaded), not to whoever holds it,
	// and a gun nobody has used yet comes full. The holder's machine keeps its own count of what it fired and loaded
	// (_mags, by MagazineSlot) because its inventory is the host's mirror and lags a shot or two behind. An entry is
	// trusted for a couple of seconds after it last changed; after that the stored value has caught up and wins.
	readonly Dictionary<int, (ItemDefinition Gun, int Rounds, TimeSince Since)> _mags = new();
	const float MagazineTrust = 2f;

	/// <summary>Rounds loaded in <paramref name="gun"/>'s magazine, the held gun (0 for a gun without one).</summary>
	public int LoadedRounds( ItemDefinition gun )
	{
		if ( gun is null || !gun.HasMagazine ) return 0;
		if ( _mags.TryGetValue( MagazineSlot, out var m ) && m.Gun == gun && m.Since < MagazineTrust ) return m.Rounds;
		return ItemStack.Magazine( gun, StoredMagazine( gun ) );
	}

	/// <summary>Set the held <paramref name="gun"/>'s magazine: this machine's count now, and the stored one where this
	/// machine owns it (the host, or offline); a client's change reaches the host through the shot or reload broadcast.</summary>
	void SetLoadedRounds( ItemDefinition gun, int rounds )
	{
		rounds = Math.Clamp( rounds, 0, gun.MagazineSize );
		_mags[MagazineSlot] = (gun, rounds, 0f);
		StoreMagazine( gun, rounds );
	}

	/// <summary>Test hook: empty (or fill) the held gun's magazine.</summary>
	public void SetLoadedRoundsForTest( int rounds ) { if ( HeldWeapon is { HasMagazine: true } g ) SetLoadedRounds( g, rounds ); }

	/// <summary>Which of this character's guns the held one is (a player's hotbar slot), for <see cref="_mags"/> and the
	/// host's copy. -1 = no slot (an NPC's one gun).</summary>
	protected virtual int MagazineSlot => -1;

	/// <summary>The held <paramref name="gun"/>'s stored rounds (-1 = never used, full).</summary>
	protected virtual int StoredMagazine( ItemDefinition gun ) => -1;

	/// <summary>Store the held <paramref name="gun"/>'s rounds, where this machine may (see <see cref="SetLoadedRounds"/>).</summary>
	protected virtual void StoreMagazine( ItemDefinition gun, int rounds ) { }

	/// <summary>Host: a remote player's gun in hotbar <paramref name="slot"/> gained (or lost) <paramref name="delta"/>
	/// rounds on their machine.</summary>
	protected virtual void HostMagazineChanged( int slot, ItemDefinition gun, int delta ) { }

	/// <summary>Loading rounds into the held gun's magazine right now.</summary>
	public bool IsReloading => _reloading is not null;

	/// <summary>Start loading the held gun one round at a time (R, or firing it empty). False if it has no magazine, is
	/// full, or there are no rounds to load. Firing a loaded round stops the reload.</summary>
	public bool StartReload()
	{
		var gun = HeldWeapon;
		if ( gun is null || !gun.HasMagazine || IsReloading || LoadedRounds( gun ) >= gun.MagazineSize ) return false;
		if ( gun.AmmoItem is not null && RoundsLeft( gun.AmmoItem ) <= 0 ) return false;
		_reloading = gun;
		_sinceLoad = 0f;
		_reloadLoaded = 0;
		_magInPlayed = false;
		if ( gun.ReloadWholeMagazine )
		{
			ReloadStartEffects();
			PlayWeaponSound( gun.MagOutSound );
		}
		return true;
	}

	/// <summary>Rounds loaded so far in the current reload (a round-at-a-time reload racks at the end only if it loaded any).</summary>
	int _reloadLoaded;
	/// <summary>Whole-magazine reload: the mag-in sound has played.</summary>
	bool _magInPlayed;

	/// <summary>Owner, every frame (from <see cref="Animate"/>): load the next round when its <see cref="ItemDefinition.ReloadTime"/>
	/// is up, or with <see cref="ItemDefinition.ReloadWholeMagazine"/> fill the magazine at the end.</summary>
	void UpdateReload()
	{
		var gun = _reloading;
		if ( gun is null ) return;
		if ( HeldWeapon != gun || Health <= 0f ) { _reloading = null; return; }   // put away or died: stop

		if ( gun.ReloadWholeMagazine )
		{
			// Mag out at the start (StartReload), the new mag in a bit under halfway, the rack and the rounds at the end.
			if ( !_magInPlayed && _sinceLoad >= gun.ReloadTime * 0.45f ) { _magInPlayed = true; PlayWeaponSound( gun.MagInSound ); }
			if ( _sinceLoad < gun.ReloadTime ) return;
			_reloading = null;
			int want = gun.MagazineSize - LoadedRounds( gun );
			int got = 0;
			while ( got < want && (gun.AmmoItem is null || TakeRound( gun.AmmoItem )) ) got++;
			if ( got <= 0 ) return;
			SetLoadedRounds( gun, LoadedRounds( gun ) + got );
			ReloadEffects( gun.ResourcePath, MagazineSlot, gun.AmmoItem?.ResourcePath, got, false );
			PlayWeaponSound( gun.RackSound );
			return;
		}

		if ( _sinceLoad < gun.ReloadTime ) return;
		_sinceLoad = 0f;

		if ( LoadedRounds( gun ) >= gun.MagazineSize || (gun.AmmoItem is not null && !TakeRound( gun.AmmoItem )) ) { FinishRoundReload( gun ); return; }
		SetLoadedRounds( gun, LoadedRounds( gun ) + 1 );
		_reloadLoaded++;
		ReloadEffects( gun.ResourcePath, MagazineSlot, gun.AmmoItem?.ResourcePath, 1, true );
		PlayWeaponSound( gun.MagInSound );
		if ( LoadedRounds( gun ) >= gun.MagazineSize ) FinishRoundReload( gun );
	}

	/// <summary>A round-at-a-time reload is done (full or out of rounds): rack it if anything went in.</summary>
	void FinishRoundReload( ItemDefinition gun )
	{
		_reloading = null;
		if ( _reloadLoaded > 0 ) PlayWeaponSound( gun.RackSound );
	}

	/// <summary>Rounds loaded, on every machine: the hold type's reload animation (<paramref name="animate"/>; a whole-magazine
	/// reload played it at the start instead), and on the host a remote player's rounds come out of their inventory and go
	/// into the gun in hotbar <paramref name="slot"/> (the owner only predicted it).</summary>
	[Rpc.Broadcast]
	void ReloadEffects( string gunPath, int slot, string ammoPath, int count, bool animate )
	{
		if ( Net.IsAuthority && IsProxy && this is PlayerCharacter )
		{
			if ( !string.IsNullOrEmpty( ammoPath ) )
				Net.InventoryOf( Scene, Network.OwnerId )?.Remove( ResourceLibrary.Get<ItemDefinition>( ammoPath ), count );
			HostMagazineChanged( slot, ResourceLibrary.Get<ItemDefinition>( gunPath ), count );
		}
		if ( animate ) Anim?.Target?.Set( "b_reload", true );
	}

	/// <summary>A whole-magazine reload starting, on every machine: the hold type's reload animation.</summary>
	[Rpc.Broadcast]
	void ReloadStartEffects() => Anim?.Target?.Set( "b_reload", true );

	/// <summary>Play a weapon sound on this character, heard by everyone nearby. Null = no sound set.</summary>
	protected void PlayWeaponSound( SoundEvent sound )
	{
		if ( sound is not null ) WeaponSoundEffects( sound.ResourcePath );
	}

	[Rpc.Broadcast]
	void WeaponSoundEffects( string soundPath )
	{
		if ( ResourceLibrary.Get<SoundEvent>( soundPath ) is SoundEvent sound )
			GameObject.PlaySound( sound, Vector3.Zero );
	}

	/// <summary>Fire the held hand weapon at a world point, if its fire interval has passed. A gun without a magazine uses
	/// one round of its <see cref="ItemDefinition.AmmoItem"/> from the bag (<see cref="TakeRound"/>); one with a magazine uses
	/// a loaded round, and fired empty starts a reload. With nothing to fire it clicks empty. Each of the gun's
	/// <see cref="ItemDefinition.Pellets"/> is its own hitscan shot. Semi-auto vs automatic is the caller's business (when
	/// to call); this only enforces the rate. One method so it can become a host RPC.</summary>
	public ShotResult FireHandWeapon( Vector3 aim )
	{
		var gun = HeldWeapon;
		if ( gun is null || !gun.IsWeapon ) return ShotResult.NoWeapon;
		if ( _sinceShot < gun.FireInterval ) return ShotResult.Cooldown;
		// Mid magazine swap there's no magazine in the gun (a round-at-a-time reload is cut short by firing instead).
		if ( _reloading == gun && gun.ReloadWholeMagazine ) return ShotResult.Cooldown;
		_sinceShot = 0f;
		if ( gun.IsMeleeWeapon ) return StartSwing( gun, aim );

		if ( gun.HasMagazine )
		{
			if ( LoadedRounds( gun ) <= 0 )
			{
				if ( !StartReload() && !IsReloading ) DryFire( gun );
				return ShotResult.Empty;
			}
			SetLoadedRounds( gun, LoadedRounds( gun ) - 1 );
			_reloading = null;
		}
		else if ( gun.AmmoItem is not null && !TakeRound( gun.AmmoItem ) )
		{
			DryFire( gun );
			return ShotResult.Empty;
		}

		ShotsFired++;
		// Everyone sees the shot. Inside a ship it's sent in the ship's own frame, so it lines up with each machine's copy of the ship.
		var ship = !IsEva && Ship.IsValid() ? Ship.GameObject : null;
		// A magazine gun's round left the bag when it was loaded (ReloadEffects), so the shot takes nothing more.
		var ammoPath = gun.HasMagazine ? null : gun.AmmoItem?.ResourcePath;
		// ...it comes out of the magazine instead, which the host takes from the gun in this hotbar slot.
		var magGun = gun.HasMagazine ? gun.ResourcePath : null;
		for ( int i = 0; i < Math.Max( 1, gun.Pellets ); i++ )
		{
			var shot = HandWeapon.Fire( this, gun, aim );
			var from = ship is null ? shot.From : ship.WorldTransform.PointToLocal( shot.From );
			var to = ship is null ? shot.To : ship.WorldTransform.PointToLocal( shot.To );
			var impact = shot.Victim.IsValid() ? ShotImpact.Flesh : shot.Blocked ? ShotImpact.Wall : ShotImpact.None;
			ShotEffects( ship, ship is not null, from, to, gun.TracerColor, impact, i == 0 ? ammoPath : null, i == 0 ? magGun : null, MagazineSlot );
		}
		PlayWeaponSound( gun.FireSound );
		return ShotResult.Fired;
	}

	void DryFire( ItemDefinition gun )
	{
		PlayWeaponSound( gun.DryFireSound );
		OnDryFire( gun );
	}

	// ───────────────────────────── Melee ─────────────────────────────

	ItemDefinition _swinging;
	Vector3 _swingAim;
	TimeSince _sinceSwing;

	/// <summary>Swings landed on someone (for tests).</summary>
	public int MeleeHits { get; protected set; }

	/// <summary>Start a melee swing: the animation plays now (upper body only, so walking carries on) and the hit lands
	/// after the weapon's <see cref="ItemDefinition.HitDelay"/> (<see cref="UpdateSwing"/>).</summary>
	ShotResult StartSwing( ItemDefinition weapon, Vector3 aim )
	{
		ShotsFired++;
		_swinging = weapon;
		_swingAim = aim;
		_sinceSwing = 0f;
		SwingEffects();
		PlayWeaponSound( weapon.FireSound );
		return ShotResult.Fired;
	}

	/// <summary>Owner, every frame (from <see cref="Animate"/>): land a pending swing's hit once its delay is up.</summary>
	void UpdateSwing()
	{
		var weapon = _swinging;
		if ( weapon is null || _sinceSwing < weapon.HitDelay ) return;
		_swinging = null;
		if ( HeldWeapon != weapon || Health <= 0f ) return;   // put away or died mid-swing

		var ship = !IsEva && Ship.IsValid() ? Ship.GameObject : null;
		bool landed = false;
		foreach ( var (_, at) in Melee.Swing( this, weapon, _swingAim ) )
		{
			MeleeHits++;
			landed = true;
			MeleeHitEffects( ship, ship is not null, ship is null ? at : ship.WorldTransform.PointToLocal( at ) );
		}
		if ( landed )
		{
			PlayWeaponSound( weapon.HitSound );
			// Our own swing connecting: one thud however many it hit, and the view lurches into the blow.
			if ( this is PlayerCharacter )
			{
				CameraShake.AddTrauma( weapon.ImpactShake );
				CameraShake.Kick( _swingAim - WorldPosition, weapon.ImpactShake );
			}
		}
	}

	/// <summary>A swing's animation on every machine (the Swing hold type's attack).</summary>
	[Rpc.Broadcast]
	void SwingEffects()
	{
		Anim?.Target?.Set( "holdtype_attack", 0f );
		Anim?.Target?.Set( "b_attack", true );
	}

	/// <summary>A melee hit's flash on every machine. <paramref name="inShip"/>: <paramref name="at"/> is local to <paramref name="ship"/>.</summary>
	[Rpc.Broadcast]
	void MeleeHitEffects( GameObject ship, bool inShip, Vector3 at )
	{
		if ( inShip && !ship.IsValid() ) return;
		if ( inShip ) at = ship.WorldTransform.PointToWorld( at );
		Effects.Impact( Scene, at, new Color( 1f, 0.3f, 0.25f ), 18f );
	}

	public enum ShotImpact { None, Wall, Flesh }

	/// <summary>A hand-weapon shot's visuals on every machine: the recoil animation, the tracer and the impact.
	/// <paramref name="inShip"/>: the points are local to <paramref name="ship"/> and the tracer rides along with it.
	/// On the host, a remote player's shot also takes its round from their inventory (<paramref name="ammoPath"/>) or from
	/// the magazine of the gun <paramref name="magGun"/> in hotbar <paramref name="magSlot"/> (the shooter only predicted it).</summary>
	[Rpc.Broadcast]
	void ShotEffects( GameObject ship, bool inShip, Vector3 from, Vector3 to, Color color, ShotImpact impact, string ammoPath, string magGun, int magSlot )
	{
		if ( Net.IsAuthority && IsProxy && this is PlayerCharacter )
		{
			if ( !string.IsNullOrEmpty( ammoPath ) )
				Net.InventoryOf( Scene, Network.OwnerId )?.Remove( ResourceLibrary.Get<ItemDefinition>( ammoPath ), 1 );
			if ( !string.IsNullOrEmpty( magGun ) ) HostMagazineChanged( magSlot, ResourceLibrary.Get<ItemDefinition>( magGun ), -1 );
		}

		if ( inShip && !ship.IsValid() ) return;   // that ship doesn't exist here
		if ( Net.IsAuthority && inShip ) NpcCharacter.HeardGunshot( this, ship.GetComponent<Ship>(), from );   // scientists run, pirates come
		Anim?.Target?.Set( "b_attack", true );   // the hold type's fire animation (recoil)

		if ( inShip )
		{
			from = ship.WorldTransform.PointToWorld( from );
			to = ship.WorldTransform.PointToWorld( to );
		}
		Effects.Tracer( Scene, from, to, color, parent: inShip ? ship : null );
		if ( impact == ShotImpact.Flesh ) Effects.Impact( Scene, to, new Color( 1f, 0.3f, 0.25f ), 14f );
		else if ( impact == ShotImpact.Wall ) Effects.Impact( Scene, to, color, 10f );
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
