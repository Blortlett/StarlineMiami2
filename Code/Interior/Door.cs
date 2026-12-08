using System;

namespace SpaceBox;

/// <summary>
/// A sliding door in a doorway (the station's house fronts and alley doors). Purely visual and local to each machine: a
/// door lives in a streamed section prefab, so every client has its own copy while that section is near its camera, and
/// opens it for whoever walks up (players and NPCs alike). Nothing about a door is networked: whether its house is locked
/// comes from <see cref="HouseLocks"/> (which also does the blocking), and a door just doesn't open for someone who isn't
/// let in. <see cref="DoorSystem"/> does all the checking; doors themselves don't tick.
///
/// Layout: this object sits at the middle of the doorway on the floor, local X across the wall, local Y along it.
/// <see cref="Panel"/> slides along local +Y by <see cref="Slide"/>. <see cref="Indicator"/> (a light over the door) is on
/// only for the local player's nearest door: green when it opens for them, red when it's locked to them.
/// </summary>
public sealed class Door : Component
{
	[Property] public GameObject Panel { get; set; }
	[Property] public GameObject Indicator { get; set; }
	/// <summary>How far the panel slides to open fully (local Y).</summary>
	[Property] public float Slide { get; set; } = 104f;
	/// <summary>How far open the door is stuck (0 = works, 1 = stuck wide open): broken doors in looted houses and wrecks.</summary>
	[Property, Range( 0, 1 )] public float Jammed { get; set; }
	/// <summary>The house this door belongs to (hall and number; streamed content can't refer to objects).</summary>
	[Property] public string Hall { get; set; }
	[Property] public int House { get; set; }
	/// <summary>Between the house and the street or an alley: locks with the house. Doors between rooms never lock.</summary>
	[Property] public bool Outer { get; set; }

	public StationHouse HouseRef { get; internal set; }   // found by DoorSystem when it regrids
	public int DoorIndex { get; internal set; } = -1;      // which of HouseRef's doorways this is (StationHouse.Doors)

	internal Vector3 Spot;          // world position of the doorway's middle (DoorSystem reads it when it regrids)
	public bool Want { get; internal set; }       // someone is in range this tick
	public float Open { get; internal set; }      // 0 closed .. 1 open
	Vector3 _closed;
	ModelRenderer _strip;
	PointLight _light;

	protected override void OnEnabled()
	{
		// Found by name when not set: the station script can't use object references in streamed section content.
		if ( !Panel.IsValid() ) Panel = GameObject.Children.FirstOrDefault( c => c.Name.EndsWith( "Panel" ) );
		if ( !Indicator.IsValid() ) Indicator = GameObject.Children.FirstOrDefault( c => c.Name.EndsWith( "Indicator" ) );
		if ( Panel.IsValid() ) _closed = Panel.LocalPosition;
		if ( Indicator.IsValid() )
		{
			_strip = Indicator.GetComponentInChildren<ModelRenderer>( true );
			_light = Indicator.GetComponentInChildren<PointLight>( true );
			Indicator.Enabled = false;
		}
		Open = 0f;
		Want = false;
		Apply( Target );
		if ( Outer ) GameObject.GetOrAddComponent<DoorBypass>();
		Scene.GetSystem<DoorSystem>()?.Add( this );
	}

	protected override void OnDisabled() => Scene.GetSystem<DoorSystem>()?.Remove( this );

	internal float Target => MathF.Max( Want ? 1f : 0f, Jammed );

	/// <summary>Move the panel to <paramref name="open"/> (0..1, eased).</summary>
	internal void Apply( float open )
	{
		Open = open;
		if ( !Panel.IsValid() ) return;
		float e = open * open * (3f - 2f * open);
		Panel.LocalPosition = _closed + new Vector3( 0f, Slide * e, 0f );
	}

	/// <summary>Light the indicator (green = opens for you, red = locked) or turn it off.</summary>
	internal void ShowIndicator( bool on, bool locked = false )
	{
		if ( !Indicator.IsValid() ) return;
		Indicator.Enabled = on;
		if ( !on ) return;
		var c = locked ? new Color( 1f, 0.12f, 0.08f ) : new Color( 0.15f, 1f, 0.3f );
		if ( _strip.IsValid() ) _strip.Tint = c;
		if ( _light.IsValid() ) _light.LightColor = c;
	}
}

/// <summary>
/// Opens and closes every loaded <see cref="Door"/> in the scene. Ten times a second it puts each character (players and
/// NPCs, whatever this machine can see) through a coarse grid of the loaded doors, so the cost is one or two grid cells
/// per character, not characters x doors; doors in sections that aren't streamed in don't exist. Only doors that are
/// moving get touched each frame.
/// </summary>
public sealed class DoorSystem : GameObjectSystem
{
	/// <summary>A door opens when a character comes this close (units, flat), and closes once nobody is within <see cref="StayOpen"/>.</summary>
	public static float OpenRange = 55f;
	public static float StayOpen = 80f;
	/// <summary>The local player's nearest door within this range shows its light.</summary>
	public static float LightRange = 220f;
	/// <summary>Open / close speed (fractions of the full slide per second).</summary>
	public static float Speed = 3.5f;
	const float Interval = 0.1f;
	const float Cell = 256f;            // >= LightRange, so a 3x3 block of cells covers every range used here

	readonly List<Door> _doors = new();
	readonly Dictionary<(int, int), List<Door>> _grid = new();
	readonly HashSet<Door> _moving = new();
	readonly List<Door> _done = new();
	readonly List<Door> _near = new();
	bool _dirty;
	float _wait;
	Door _lit;
	bool _litLocked;
	HouseLocks _locks;

	public DoorSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 10, Tick, "Doors" );
	}

	internal void Add( Door d ) { _doors.Add( d ); _dirty = true; }

	internal void Remove( Door d )
	{
		_doors.Remove( d );
		_moving.Remove( d );
		if ( _lit == d ) _lit = null;
		_dirty = true;
	}

	/// <summary>A door's house: the station's house with its hall and number.</summary>
	static StationHouse HouseOf( Door d )
	{
		var ship = d.GetComponentInParent<Ship>();
		return StationHouse.In( ship ).FirstOrDefault( h => h.Number == d.House && h.Hall == d.Hall );
	}

	/// <summary>Is <paramref name="d"/> shut to <paramref name="c"/> (an outside door of a locked house it isn't let in, and
	/// it's not already inside)?</summary>
	bool ShutTo( Door d, CharacterBase c ) => ShutTo( d, c, _locks );

	/// <summary>Is <paramref name="d"/> locked to <paramref name="c"/> right now (see <see cref="DoorBypass"/>)?</summary>
	public bool IsShutTo( Door d, CharacterBase c ) => d.IsValid() && c.IsValid() && ShutTo( d, c, HouseLocks.Of( Scene ) );

	static bool ShutTo( Door d, CharacterBase c, HouseLocks _locks ) =>
		d.Outer && _locks is not null && d.HouseRef.IsValid() && _locks.IsDoorLocked( d.HouseRef, d.DoorIndex )
		&& !_locks.AllowsThrough( d.HouseRef, d.DoorIndex, c ) && !HouseLocks.IsInside( d.HouseRef, c );

	static (int, int) CellOf( Vector3 p ) => ((int)MathF.Floor( p.x / Cell ), (int)MathF.Floor( p.y / Cell ));

	void Rebuild()
	{
		_dirty = false;
		_grid.Clear();
		foreach ( var d in _doors )
		{
			d.Spot = d.WorldPosition;     // read here, not on enable: streamed content is enabled before it's moved into place
			if ( d.Outer && !d.HouseRef.IsValid() ) d.HouseRef = HouseOf( d );
			if ( d.Outer && d.HouseRef.IsValid() && d.HouseRef.Ship is Ship ship )
			{
				var local = ship.WorldTransform.PointToLocal( d.Spot );
				d.DoorIndex = d.HouseRef.NearestOutsideDoor( new Vector2( local.x, local.y ) );
			}
			var c = CellOf( d.Spot );
			if ( !_grid.TryGetValue( c, out var list ) ) _grid[c] = list = new();
			list.Add( d );
		}
	}

	void Tick()
	{
		if ( _doors.Count == 0 ) { _lit = null; return; }
		float dt = Time.Delta;

		// Slide the doors that are on their way (every frame, only those).
		foreach ( var d in _moving )
		{
			float t = d.Target;
			float o = d.Open < t ? MathF.Min( t, d.Open + Speed * dt ) : MathF.Max( t, d.Open - Speed * dt );
			d.Apply( o );
			if ( o == t ) _done.Add( d );
		}
		foreach ( var d in _done ) _moving.Remove( d );
		_done.Clear();

		_wait -= dt;
		if ( _wait > 0f ) return;
		_wait = Interval;
		if ( _dirty ) Rebuild();
		_locks = HouseLocks.Of( Scene );

		// Who wants which door open: every door forgets, then each character marks the doors it's near.
		foreach ( var d in _doors ) d.Want = false;
		foreach ( var c in CharacterBase.All )
		{
			if ( !c.IsValid() || c.Health <= 0f ) continue;
			Mark( c );
		}
		foreach ( var d in _doors )
			if ( d.Open != d.Target ) _moving.Add( d );

		// The local player's nearest door lights up.
		Door best = null;
		var me = PlayerCharacter.Local;
		if ( me.IsValid() && me.Health > 0f )
		{
			var p = me.WorldPosition;
			float bestSq = LightRange * LightRange;
			foreach ( var d in Near( p ) )
			{
				float sq = (d.Spot - p).WithZ( 0 ).LengthSquared;
				if ( sq < bestSq && MathF.Abs( d.Spot.z - p.z ) < 150f ) { bestSq = sq; best = d; }
			}
		}
		bool locked = best.IsValid() && ShutTo( best, me );
		if ( best != _lit || locked != _litLocked )
		{
			if ( _lit.IsValid() ) _lit.ShowIndicator( false );
			_lit = best;
			_litLocked = locked;
			if ( _lit.IsValid() ) _lit.ShowIndicator( true, locked );
		}
	}

	void Mark( CharacterBase c )
	{
		var p = c.WorldPosition;
		foreach ( var d in Near( p ) )
		{
			if ( d.Want || MathF.Abs( d.Spot.z - p.z ) > 150f || ShutTo( d, c ) ) continue;
			float r = d.Open > 0.01f ? StayOpen : OpenRange;
			if ( (d.Spot - p).WithZ( 0 ).LengthSquared < r * r ) d.Want = true;
		}
	}

	/// <summary>The doors in the 3x3 cells round <paramref name="p"/> (a reused list: use it before the next call).</summary>
	List<Door> Near( Vector3 p )
	{
		_near.Clear();
		var (cx, cy) = CellOf( p );
		for ( int x = cx - 1; x <= cx + 1; x++ )
			for ( int y = cy - 1; y <= cy + 1; y++ )
				if ( _grid.TryGetValue( (x, y), out var list ) ) _near.AddRange( list );
		return _near;
	}
}

/// <summary>
/// Breaking in with a <see cref="Items.SecurityBypass"/>: on a locked outside <see cref="Door"/>, a player carrying one
/// sees "Hold 'E' to unlock"; holding E for <see cref="Seconds"/> asks the host to unlock that doorway for good (as if
/// its owner had, see <see cref="HouseLocks.SetDoorLock"/>) and uses the bypass up. Without a bypass the door offers
/// nothing. Added locally by every outside door (doors are local, streamed visuals); the host checks the house's own
/// doorway, so it works whether or not the host has that section loaded.
/// </summary>
public sealed class DoorBypass : Interactable
{
	/// <summary>How long E is held to get through a lock.</summary>
	public static float Seconds = 2.5f;

	public DoorBypass()
	{
		Prompt = "Hold 'E' to unlock";
		Range = 100f;
	}

	Door Door => _door.IsValid() ? _door : _door = GetComponent<Door>();
	Door _door;

	public override float HoldTime => Seconds;

	public override bool CanInteract( PlayerCharacter character ) =>
		Active && Door is Door d && d.Outer && d.HouseRef.IsValid() && d.DoorIndex >= 0
		&& character?.Player?.Inventory?.Has( Items.SecurityBypass, 1 ) == true
		&& Scene.GetSystem<DoorSystem>()?.IsShutTo( d, character ) == true;

	public override string GetPrompt( PlayerCharacter character ) =>
		character?.HoldProgress > 0f ? $"Unlocking...  {(int)(character.HoldProgress * 100f)}%" : Prompt;

	public override void Interact( PlayerCharacter character )
	{
		if ( Door is Door d && d.HouseRef.IsValid() )
			character.Player?.Inventory?.RequestBypassDoor( d.HouseRef.GameObject, d.DoorIndex );
	}
}
