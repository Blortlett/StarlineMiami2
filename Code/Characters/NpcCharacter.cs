using System;

namespace SpaceBox;

/// <summary>
/// An NPC on foot: a citizen body with health that can be shot, dies, and drops its gun and rounds.
/// Without <see cref="IsCaptain"/> it has no brain and stands where it's put (the M4 test dummy). A captain runs the
/// brain in CaptainBrain.cs (at the helm, fighting, returning, dead).
///
/// Inside a ship it's a child of the ship (like the player) and lives in ship-local space; it can only be hurt by
/// hand weapons fired aboard that ship (<see cref="CharacterBase.CanBeDamaged"/>). Placed in space
/// (<see cref="SpawnInSpace"/>) it's a "spacewalker": everything can hit it.
/// Simulated by the host.
/// </summary>
[Title( "NPC Character" ), Category( "SpaceBox" ), Icon( "person" )]
public partial class NpcCharacter : CharacterBase
{
	/// <summary>The gun it carries (and drops). Default: a Rusty Pistol (a Pistol for ship captains).</summary>
	[Property, Group( "Gear" )] public ItemDefinition Weapon
	{
		get => _weapon;
		set { if ( value != _weapon ) WeaponLoaded = -1; _weapon = value; }   // a different gun comes full
	}
	ItemDefinition _weapon;

	/// <summary>Rounds carried for it (and dropped).</summary>
	[Property, Group( "Gear" )] public int Rounds { get; set; } = 12;

	/// <summary>Rounds in <see cref="Weapon"/>'s magazine (-1 = never fired, full). Dropped with the gun.</summary>
	public int WeaponLoaded { get; set; } = -1;

	[Property, Group( "Look" )] public Color Tint { get; set; } = new Color( 1f, 0.62f, 0.5f );

	/// <summary>Seconds the body lies there after death before it's removed.</summary>
	[Property, Group( "Health" )] public float CorpseTime { get; set; } = 4f;

	public const float DefaultMaxHealth = 60f;

	public bool IsDead { get; private set; }

	public override ItemDefinition HeldWeapon => Weapon;

	/// <summary>Alive, and not tucked away at the helm (a captain there is hidden and seated).</summary>
	public override bool CanBeShot => !IsDead && Health > 0f && !(IsCaptain && State == CaptainState.AtHelm) && !IsTaxiDriver;

	/// <summary>A raid taxi's pilot (<see cref="RaidTaxi"/>): stands at the helm, can't be hurt, talks with the taxi
	/// conversation (Assets/dialogue/taxi.convo).</summary>
	[Sync( SyncFlags.FromHost )] public bool IsTaxiDriver { get; set; }

	/// <summary>Host: a pirate died (<paramref name="attacker"/> may be null). The raid quest counts these.</summary>
	public static event Action<NpcCharacter, GameObject> PirateKilled;

	TimeSince _sinceDeath;

	/// <summary>Its key on house whitelists (<see cref="HouseLocks.KeyOf"/>), made once: it's checked on every step past a
	/// locked doorway.</summary>
	public string LockKey => _lockKey ??= "n:" + GameObject.Id;
	string _lockKey;

	// ───────────────────────────── Spawning ─────────────────────────────

	/// <summary>An NPC standing inside a ship at a ship-local point (pushed out of walls).</summary>
	public static NpcCharacter Spawn( ShipInterior interior, Vector3 localPosition )
	{
		var ship = interior.Ship;
		var c = Create( ship.GameObject );
		c.Ship = ship;
		c.Interior = interior;
		var p = interior.ResolveCircle( new Vector2( localPosition.x, localPosition.y ), c.Radius );
		c.LocalPosition = new Vector3( p.x, p.y, interior.FloorHeight );
		return c;
	}

	/// <summary>An NPC floating free in space at a world point (a spacewalker: anything can hit it).</summary>
	public static NpcCharacter SpawnInSpace( Scene scene, Vector3 worldPosition )
	{
		var c = Create( null );
		c.IsEva = true;
		c.WorldPosition = worldPosition;
		c.Wear( Outfits.Spacer, Random.Shared.Next() );
		return c;
	}

	/// <summary>A ship's captain, seated (hidden) at the helm of <paramref name="interior"/>'s ship.</summary>
	public static NpcCharacter SpawnCaptain( ShipInterior interior )
	{
		var c = Create( interior.Ship.GameObject, captain: true );
		c.GameObject.Name = "Captain";
		c.Ship = interior.Ship;
		c.Interior = interior;
		c.SeatAtHelm();
		c.Wear( Outfits.Spacer, Random.Shared.Next() );
		return c;
	}

	static NpcCharacter Create( GameObject parent, bool captain = false )
	{
		var go = parent.IsValid() ? new GameObject( parent, true, "NPC Character" ) : new GameObject( true, "NPC Character" );
		go.Flags |= GameObjectFlags.NoInterpolation;
		var c = go.Components.Create<NpcCharacter>();
		c.IsCaptain = captain;
		c.Weapon ??= captain ? Items.Pistol : Items.RustyPistol;   // captains carry tier 2, everyone else rusty
		c.MaxHealth = DefaultMaxHealth;
		c.Health = c.MaxHealth;
		c.CreateBody();
		if ( c.Body?.GetComponent<SkinnedModelRenderer>() is SkinnedModelRenderer r ) r.Tint = c.Tint;
		go.Components.Create<NetParent>();   // its parent (a station) may not be built yet on a joining client
		if ( Networking.IsActive && Networking.IsHost )
		{
			go.NetworkSpawn();
			if ( !captain ) go.Network.AlwaysTransmit = false;   // sent only to players near it (IsVisibleToConnection)
		}
		return c;
	}

	// ───────────────────────────── Update ─────────────────────────────

	/// <summary>Placed in a prefab (not made by <see cref="Spawn"/>): build the body and find our ship here.</summary>
	protected override void OnStart()
	{
		if ( IsProxy ) return;
		if ( !IsCivilian && !IsScientist && !IsTaxiDriver ) Weapon ??= IsCaptain ? Items.Pistol : Items.RustyPistol;
		if ( !Body.IsValid() )
		{
			CreateBody();
			if ( Body?.GetComponent<SkinnedModelRenderer>() is SkinnedModelRenderer r ) r.Tint = Tint;
			Health = MaxHealth;
		}
		if ( string.IsNullOrEmpty( NetWardrobe ) ) Wear( Outfits.Spacer, Random.Shared.Next() );   // prefab-placed captains, test dummies
		if ( !IsEva && !Ship.IsValid() )
		{
			Ship = GetComponentInParent<Ship>();
			Interior = Ship?.GetComponentInChildren<ShipInterior>();
		}
		if ( IsCaptain && State == CaptainState.AtHelm ) SeatAtHelm();
	}

	protected override void OnUpdate()
	{
		UpdateDealer();
		EnsureTalk();
		if ( IsProxy ) { ProxyUpdate(); return; }

		if ( IsDead )
		{
			if ( _sinceDeath > CorpseTime ) GameObject.Destroy();
			return;
		}

		RegenHealth();
		if ( Think( out float dt ) )
		{
			if ( !IsEva && Interior.IsValid() && Ship.IsValid() && DialogueUpdate( dt ) ) { }   // held in a conversation: no brain
			else if ( IsCaptain && !IsEva && Interior.IsValid() && Ship.IsValid() ) CaptainUpdate( dt );
			else if ( IsPirate && !IsEva && Interior.IsValid() && Ship.IsValid() ) PirateUpdate( dt );
			else if ( IsScientist && !IsEva && Interior.IsValid() && Ship.IsValid() ) ScientistUpdate( dt );
			else if ( IsHostile && !IsEva && Interior.IsValid() && Ship.IsValid() ) GangUpdate( dt );
			else if ( IsCivilian && !IsEva && Interior.IsValid() && Ship.IsValid() ) CivilianUpdate( dt );
			else if ( IsCrew && !IsEva && Interior.IsValid() && Ship.IsValid() ) CrewUpdate( dt );
			else if ( IsPolice && !IsEva && Interior.IsValid() && Ship.IsValid() ) PoliceUpdate( dt );
			else if ( IsWarGang && !IsEva && Interior.IsValid() && Ship.IsValid() ) WarUpdate( dt );
			if ( !IsEva && Interior.IsValid() && LocalPosition.z != Interior.FloorHeight ) LocalPosition = LocalPosition.WithZ( Interior.FloorHeight );
		}
		Animate();
	}

	// ───────────────────────────── Thinking LOD ─────────────────────────────

	/// <summary>An NPC no player is within this distance of (flat units), and that this machine isn't drawing, thinks only
	/// every <see cref="FarThinkEvery"/> frames, with the time since it last thought: same behaviour, a third of the cost.</summary>
	public const float FarThinkDistance = 2000f;
	public const int FarThinkEvery = 3;

	/// <summary>Console: <c>spacebox_npc_think_lod 0</c> to make every NPC think every frame.</summary>
	[ConVar( "spacebox_npc_think_lod", Help = "Far, unseen NPCs think every few frames (1 = on)" )]
	public static bool ThinkLod { get; set; } = true;

	float _thinkDt;
	int _thinkFrame = Random.Shared.Next( FarThinkEvery );   // staggered: the far NPCs share the work out over the frames
	bool _far;
	RealTimeUntil _nextFarCheck;

	/// <summary>Should the brain run this frame, and with what time step?</summary>
	bool Think( out float dt )
	{
		_thinkDt += Time.Delta;
		if ( _nextFarCheck <= 0f )
		{
			_nextFarCheck = 0.5f + Random.Shared.Float( 0f, 0.1f );
			_far = !AnyPlayerWithin( FarThinkDistance );
		}
		bool lod = ThinkLod && _far && BodyCulled && TalkPartner is null;
		if ( lod && ++_thinkFrame % FarThinkEvery != 0 && _thinkDt < 0.1f ) { dt = 0f; return false; }
		dt = _thinkDt;
		_thinkDt = 0f;
		return true;
	}

	bool AnyPlayerWithin( float range )
	{
		var here = WorldPosition;
		var all = CharacterBase.All;
		for ( int i = 0; i < all.Count; i++ )
			if ( all[i] is PlayerCharacter p && p.IsValid() && (p.WorldPosition - here).WithZ( 0 ).LengthSquared < range * range ) return true;
		return false;
	}

	// ───────────────────────────── Damage ─────────────────────────────

	/// <summary>Gang members don't hurt each other (stray bursts in a crowded house, bats swung in a scrum).</summary>
	protected override bool CanBeDamaged( GameObject attacker )
	{
		if ( IsHostile && attacker?.GetComponent<NpcCharacter>() is NpcCharacter n && n.IsHostile ) return false;
		if ( IsCrew && attacker?.GetComponent<NpcCharacter>() is NpcCharacter m && m.Crew == Crew ) return false;
		if ( IsPolice && attacker?.GetComponent<NpcCharacter>() is NpcCharacter o && o.IsPolice ) return false;
		if ( IsWarGang && attacker?.GetComponent<NpcCharacter>() is NpcCharacter w && w.IsWarGang ) return false;   // warzone squads are on the same side
		if ( (IsPirate || IsScientist) && attacker?.GetComponent<NpcCharacter>() is NpcCharacter q && q.IsPirate ) return false;   // pirates' strays spare their own
		return base.CanBeDamaged( attacker );
	}

	protected override void OnDamaged( float amount, GameObject attacker, ItemDefinition weapon )
	{
		EndTalk();   // nobody chats on through a beating
		if ( IsHostile ) GangHurt( attacker );
		else if ( IsCivilian ) CivilianHurt( attacker );
		else if ( IsCrew ) CrewHurt( attacker );
		else if ( IsPolice ) PoliceHurt( attacker );
		else if ( IsWarGang ) WarHurt( attacker );
		else if ( IsPirate ) PirateHurt( attacker );
		else if ( IsScientist ) ScientistHurt( attacker );
	}

	// ───────────────────────────── Death ─────────────────────────────

	protected override void OnKilled( GameObject attacker )
	{
		IsDead = true;
		_sinceDeath = 0f;
		State = CaptainState.Dead;
		BodyShown = true;
		if ( IsPirate ) PirateKilled?.Invoke( this, attacker );

		// The body falls over (no ragdoll yet).
		if ( Body.IsValid() ) Body.LocalRotation = Rotation.FromPitch( -90f );
		DropGear();
	}

	/// <summary>The gun and its rounds: on the floor inside a ship (interior pickups, parented to it), else floating in space.</summary>
	void DropGear()
	{
		var drops = new List<ItemStack>();
		int loaded = Weapon?.HasMagazine == true ? WeaponLoaded : -1;
		if ( IsHomeless )
		{
			if ( HomelessCash > 0 && Items.Cash is not null ) drops.Add( new ItemStack( Items.Cash, HomelessCash ) );   // just cash, not the bat
		}
		else if ( IsCivilian || IsScientist )
		{
			// Ordinary civilians: a bit of pocket cash.
			int cash = Random.Shared.Next( CivilianCashMin, Math.Max( CivilianCashMin, CivilianCashMax ) + 1 );
			if ( cash > 0 && Items.Cash is not null ) drops.Add( new ItemStack( Items.Cash, cash ) );
			if ( Weapon is not null ) drops.Add( new ItemStack( Weapon, 1, loaded ) );
		}
		else if ( IsWarGang )
		{
			if ( Weapon is not null ) drops.Add( new ItemStack( Weapon, 1, loaded ) );
			WarGangDrops( drops );
		}
		else if ( Weapon is not null ) drops.Add( new ItemStack( Weapon, 1, loaded ) );
		if ( Weapon?.AmmoItem is not null && Rounds > 0 ) drops.Add( new ItemStack( Weapon.AmmoItem, Rounds ) );
		Rounds = 0;

		for ( int i = 0; i < drops.Count; i++ )
		{
			float ang = i * 2.4f;
			var off = new Vector3( MathF.Cos( ang ), MathF.Sin( ang ), 0 ) * 26f;
			if ( !IsEva && Ship.IsValid() )
			{
				var p = Interior.IsValid() ? Interior.ResolveCircle( new Vector2( LocalPosition.x + off.x, LocalPosition.y + off.y ), 12f ) : new Vector2( LocalPosition.x + off.x, LocalPosition.y + off.y );
				Pickup.SpawnInterior( Ship, new Vector3( p.x, p.y, 0 ), drops[i].Item, drops[i].Count, drops[i].Loaded );
			}
			else Pickup.Spawn( Scene, WorldPosition + off, drops[i].Item, drops[i].Count, off.Normal * 60f, drops[i].Loaded );
		}
	}

	// ───────────────────────────── Ammo ─────────────────────────────

	protected override bool TakeRound( ItemDefinition ammo )
	{
		if ( IsCaptain || IsHostile || IsCrew || IsPolice || IsPirate || IsWarGang ) return true;   // captains and gangs never run dry; their Rounds are what they drop
		if ( Rounds <= 0 ) return false;
		Rounds--;
		return true;
	}

	public override int RoundsLeft( ItemDefinition ammo ) => Rounds;

	protected override int StoredMagazine( ItemDefinition gun ) => gun == Weapon ? WeaponLoaded : -1;

	protected override void StoreMagazine( ItemDefinition gun, int rounds ) { if ( gun == Weapon ) WeaponLoaded = rounds; }

	// ───────────────────────────── Test hooks ─────────────────────────────

	/// <summary>Test hook: move to a free spot in this ship with an interior wall between it and
	/// <paramref name="from"/> (who must be aboard the same ship). Prefers a spot on the walkable floor; small interiors
	/// (the Fighter is one open room) have none, so it falls back to a spot just past a wall, outside the floor.
	/// Returns false if neither was found.</summary>
	public bool PlaceBehindWallFrom( CharacterBase from )
	{
		if ( IsEva || !Interior.IsValid() || from?.Ship != Ship ) return false;
		var floors = FloorRects();
		var spot = FindBehindWall( from, floors ) ?? FindBehindWall( from, null );
		if ( spot is not Vector2 b ) { Log.Warning( "PlaceBehindWallFrom: no spot behind a wall found" ); return false; }
		LocalPosition = new Vector3( b.x, b.y, Interior.FloorHeight );
		return true;
	}

	Vector2? FindBehindWall( CharacterBase from, List<Rect2> floors )
	{
		var me = new Vector2( from.LocalPosition.x, from.LocalPosition.y );

		Vector2? best = null; float bestD = float.MaxValue;
		foreach ( var w in Interior.Walls )
		{
			var dir = (w.Center - me).Normal;
			for ( float e = 20f; e <= 220f; e += 20f )
			{
				// Just past the wall's far face along the line from the shooter through its centre.
				float halfAlong = MathF.Abs( Vector2.Dot( dir, w.AxisX ) ) * w.HalfX + MathF.Abs( Vector2.Dot( dir, w.AxisY ) ) * w.HalfY;
				var p = w.Center + dir * (halfAlong + e);
				float d = (p - me).Length;
				if ( d < 100f || d > 800f || d >= bestD ) continue;
				if ( (Interior.ResolveCircle( p, Radius ) - p).Length > 0.5f ) continue;       // inside or touching a wall
				if ( floors is not null && !floors.Any( f => f.Contains( p ) ) ) continue;    // off the walkable floor
				if ( !Interior.ClipSegment( me, p ).Hit ) continue;                          // no wall between
				best = p; bestD = d;
			}
		}

		return best;
	}

	readonly record struct Rect2( Vector2 Center, Vector2 AxisX, Vector2 AxisY, float HalfX, float HalfY )
	{
		public bool Contains( Vector2 p )
		{
			var d = p - Center;
			return MathF.Abs( Vector2.Dot( d, AxisX ) ) <= HalfX && MathF.Abs( Vector2.Dot( d, AxisY ) ) <= HalfY;
		}
	}

	/// <summary>The interior's floor panels (baked for streamed station sections, so they're there even when not drawn).</summary>
	List<Rect2> FloorRects() => Interior.Floors.Select( f => new Rect2( f.Center, f.AxisX, f.AxisY, f.HalfX, f.HalfY ) ).ToList();
}
