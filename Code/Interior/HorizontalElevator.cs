using System;

namespace SpaceBox;

/// <summary>
/// A horizontal elevator (a tram car on a straight track) inside a walkable ship or station. Put it on a child of the
/// <see cref="ShipInterior"/> at the floor, at the track's near end, its forward pointing down the track; the track runs
/// <see cref="Length"/> along that forward. Wall the lane in with two <see cref="InteriorBox"/> fences beside the track
/// (<see cref="LaneHalfWidth"/> out from it): the car and its gates close the ends.
/// <list type="bullet">
/// <item>Parked, the car's door facing that end is open: walk in, press E at the console. The doors shut, locking in
/// everyone aboard, and the car eases off to the other end, carrying its riders; it opens again on arrival.</item>
/// <item>A gate closes each lane end while the car isn't parked there, and a call button beside it brings the car over.</item>
/// <item>Its doors and gates are <see cref="ShipInterior.IMovingWalls"/>: walking and shots treat them as walls, with no
/// interior rebuild as the car moves.</item>
/// </list>
/// Everything visible (track line, car, gates, buttons) is built at runtime.
/// </summary>
[Title( "Horizontal Elevator" ), Category( "SpaceBox/Interior" ), Icon( "tram" )]
public class HorizontalElevator : Component, ShipInterior.IMovingWalls
{
	/// <summary>Track length, from this object along its forward.</summary>
	[Property] public float Length { get; set; } = 10000f;
	[Property] public float CarLength { get; set; } = 500f;
	[Property] public float CarWidth { get; set; } = 400f;
	/// <summary>Half-width of the walled lane (the fences' inner faces), a little more than half the car.</summary>
	[Property] public float LaneHalfWidth { get; set; } = 210f;
	[Property] public float TopSpeed { get; set; } = 2500f;
	[Property] public float Acceleration { get; set; } = 1500f;
	/// <summary>Start parked at the far end.</summary>
	[Property] public bool StartAtFar { get; set; }
	/// <summary>Names of the ends, for prompts ("Ride to Dock 1").</summary>
	[Property] public string NearName { get; set; } = "Hub";
	[Property] public string FarName { get; set; } = "Dock";
	[Property] public Color CarColor { get; set; } = new( 0.55f, 0.6f, 0.68f );
	[Property] public Color LineColor { get; set; } = new( 0.3f, 0.85f, 1f );

	const float DoorT = 24f;        // door / gate thickness
	const float WallHeight = 130f;  // car and gate visuals

	public enum CarState { AtNear, AtFar, Moving }
	public CarState State { get; private set; }

	/// <summary>Distance the car's near end is down the track, 0..<see cref="Travel"/>.</summary>
	public float CarPos { get; private set; }
	public float Travel => MathF.Max( 0f, Length - CarLength );

	/// <summary>Where the car is heading while moving (true = far end).</summary>
	public bool HeadingFar { get; private set; }

	public ShipInterior Interior => GetComponentInParent<ShipInterior>();
	public IReadOnlyList<ShipInterior.WallRect> MovingWalls => _walls;

	readonly List<ShipInterior.WallRect> _walls = new();
	readonly List<CharacterBase> _riders = new();
	Transform _base;              // this object in ship-local space (fixed: the track doesn't move within its ship)
	bool _ready;
	TimeSince _sinceDepart;
	float _tripFrom;
	GameObject _car, _carNearDoor, _carFarDoor, _nearGate, _farGate;

	protected override void OnStart()
	{
		var interior = Interior;
		if ( !interior.IsValid() ) { Log.Warning( $"{GameObject.Name}: Horizontal Elevator needs a ShipInterior parent" ); return; }
		_base = interior.ToShipLocal( GameObject );
		State = StartAtFar ? CarState.AtFar : CarState.AtNear;
		CarPos = StartAtFar ? Travel : 0f;
		BuildVisuals();
		_ready = true;
		UpdateWalls();
		interior.RequestRebuild();   // picks us up as a moving-walls provider
	}

	// ───────────────────────────── Riding ─────────────────────────────

	/// <summary>Is a character standing inside the car (in its walls)?</summary>
	public bool IsAboard( CharacterBase c )
	{
		if ( !_ready || !c.IsValid() || c.IsEva || c.Interior != Interior ) return false;
		var l = ToTrack( new Vector2( c.LocalPosition.x, c.LocalPosition.y ) );
		return l.x >= CarPos && l.x <= CarPos + CarLength && MathF.Abs( l.y ) <= CarWidth * 0.5f;
	}

	/// <summary>Send the car to the other end, with whoever is aboard. Ignored while it's moving.</summary>
	public void Depart()
	{
		if ( !_ready || State == CarState.Moving ) return;
		HeadingFar = State == CarState.AtNear;
		_tripFrom = CarPos;
		_sinceDepart = 0f;
		State = CarState.Moving;

		_riders.Clear();
		foreach ( var c in CharacterBase.All )
			if ( !c.IsProxy && IsAboard( c ) ) _riders.Add( c );

		UpdateWalls();
		UpdateVisuals();
	}

	protected override void OnUpdate()
	{
		if ( !_ready || State != CarState.Moving ) return;

		float target = HeadingFar ? Travel : 0f;
		float dist = MathF.Abs( target - _tripFrom );
		float s = TrapezoidDistance( _sinceDepart, dist, Acceleration, TopSpeed, out bool done );
		float next = _tripFrom + MathF.Sign( target - _tripFrom ) * s;

		// Carry the riders by exactly the car's step, so doors and riders stay in step (no tunnelling through a door).
		var step = AxisX * (next - CarPos);
		CarPos = next;
		_riders.RemoveAll( c => !c.IsValid() || c.IsEva || c.Interior != Interior );
		foreach ( var c in _riders )
			c.LocalPosition += new Vector3( step.x, step.y, 0f );

		if ( done )
		{
			CarPos = target;
			State = HeadingFar ? CarState.AtFar : CarState.AtNear;
			_riders.Clear();
			UpdateVisuals();
		}
		UpdateWalls();
		if ( _car.IsValid() ) _car.LocalPosition = new Vector3( CarPos + CarLength * 0.5f, 0, 0 );
	}

	/// <summary>Distance covered <paramref name="t"/> seconds into a trip of <paramref name="d"/>: accelerate, cruise, brake.</summary>
	static float TrapezoidDistance( float t, float d, float a, float v, out bool done )
	{
		float ta = v / a, da = 0.5f * a * ta * ta;
		if ( 2f * da > d ) { ta = MathF.Sqrt( d / a ); v = a * ta; da = d * 0.5f; }
		float tc = (d - 2f * da) / v;
		float total = 2f * ta + tc;
		done = t >= total;
		if ( t <= 0f ) return 0f;
		if ( done ) return d;
		if ( t < ta ) return 0.5f * a * t * t;
		if ( t < ta + tc ) return da + v * (t - ta);
		float left = total - t;
		return d - 0.5f * a * left * left;
	}

	// ───────────────────────────── Walls ─────────────────────────────

	Vector2 AxisX => new Vector2( _base.Rotation.Forward.x, _base.Rotation.Forward.y ).Normal;
	Vector2 AxisY => new Vector2( -AxisX.y, AxisX.x );
	Vector2 Origin => new( _base.Position.x, _base.Position.y );

	/// <summary>Ship-local XY → track frame (x along the track from the near end, y across).</summary>
	/// <summary>Is ship-local point <paramref name="p"/> somewhere along the car's track (where a rider can be carried)?</summary>
	public bool OnTrack( Vector2 p )
	{
		var l = ToTrack( p );
		return l.x >= -50f && l.x <= Travel + CarLength + 50f && MathF.Abs( l.y ) <= CarWidth * 0.5f + 50f;
	}

	Vector2 ToTrack( Vector2 p ) { var d = p - Origin; return new Vector2( Vector2.Dot( d, AxisX ), Vector2.Dot( d, AxisY ) ); }

	/// <summary>A door-like wall across the lane at track distance <paramref name="x"/>.</summary>
	ShipInterior.WallRect Across( float x ) =>
		new( Origin + AxisX * x, AxisX, AxisY, DoorT * 0.5f, LaneHalfWidth + DoorT );

	void UpdateWalls()
	{
		_walls.Clear();
		bool moving = State == CarState.Moving;
		// The car's doors: shut while moving; parked, only the one facing the end it's at is open.
		if ( moving || State == CarState.AtFar ) _walls.Add( Across( CarPos ) );
		if ( moving || State == CarState.AtNear ) _walls.Add( Across( CarPos + CarLength ) );
		// Gates: an end is closed unless the car is parked there.
		if ( State != CarState.AtNear ) _walls.Add( Across( -DoorT * 0.5f ) );
		if ( State != CarState.AtFar ) _walls.Add( Across( Length + DoorT * 0.5f ) );
	}

	// ───────────────────────────── Visuals ─────────────────────────────

	void BuildVisuals()
	{
		// Track line down the middle of the lane.
		Box( GameObject, "Track Line", new Vector3( Length * 0.5f, 0, 2f ), new Vector3( Length, 14f, 3f ), LineColor * 1.6f );

		_car = Child( GameObject, "Car", new Vector3( CarPos + CarLength * 0.5f, 0, 0 ) );
		Box( _car, "Floor", new Vector3( 0, 0, 5f ), new Vector3( CarLength, CarWidth, 6f ), CarColor * 0.6f );
		foreach ( float side in new[] { 1f, -1f } )
			Box( _car, "Side", new Vector3( 0, side * (CarWidth * 0.5f - 6f), WallHeight * 0.5f ), new Vector3( CarLength, 12f, WallHeight ), CarColor );
		_carNearDoor = Box( _car, "Near Door", new Vector3( -CarLength * 0.5f, 0, WallHeight * 0.5f ), new Vector3( DoorT, CarWidth, WallHeight ), CarColor * 0.8f );
		_carFarDoor = Box( _car, "Far Door", new Vector3( CarLength * 0.5f, 0, WallHeight * 0.5f ), new Vector3( DoorT, CarWidth, WallHeight ), CarColor * 0.8f );

		// Console in the middle of the car: rides with it.
		var console = Box( _car, "Console", new Vector3( 0, CarWidth * 0.5f - 40f, 25f ), new Vector3( 50f, 30f, 50f ), LineColor );
		var ride = console.Components.Create<ElevatorButton>();
		ride.Elevator = this; ride.InCar = true; ride.Range = 260f;

		var gateColor = new Color( 0.9f, 0.55f, 0.15f );
		_nearGate = Box( GameObject, "Near Gate", new Vector3( -DoorT * 0.5f, 0, WallHeight * 0.5f ), new Vector3( DoorT, LaneHalfWidth * 2f, WallHeight ), gateColor );
		_farGate = Box( GameObject, "Far Gate", new Vector3( Length + DoorT * 0.5f, 0, WallHeight * 0.5f ), new Vector3( DoorT, LaneHalfWidth * 2f, WallHeight ), gateColor );

		// Call buttons just outside each end, beside the lane.
		foreach ( bool far in new[] { false, true } )
		{
			float x = far ? Length + 60f : -60f;
			var b = Box( GameObject, far ? "Call Far" : "Call Near", new Vector3( x, LaneHalfWidth + 50f, 30f ), new Vector3( 30f, 30f, 60f ), LineColor );
			var call = b.Components.Create<ElevatorButton>();
			call.Elevator = this; call.AtFar = far; call.Range = 140f;
		}
		UpdateVisuals();
	}

	void UpdateVisuals()
	{
		bool moving = State == CarState.Moving;
		if ( _carNearDoor.IsValid() ) _carNearDoor.Enabled = moving || State == CarState.AtFar;
		if ( _carFarDoor.IsValid() ) _carFarDoor.Enabled = moving || State == CarState.AtNear;
		if ( _nearGate.IsValid() ) _nearGate.Enabled = State != CarState.AtNear;
		if ( _farGate.IsValid() ) _farGate.Enabled = State != CarState.AtFar;
	}

	static GameObject Child( GameObject parent, string name, Vector3 local )
	{
		var go = new GameObject( parent, true, name );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved;
		go.LocalPosition = local;
		return go;
	}

	/// <summary>A tinted dev box of <paramref name="size"/> centred at <paramref name="local"/>; children of it aren't scaled.</summary>
	static GameObject Box( GameObject parent, string name, Vector3 local, Vector3 size, Color color )
	{
		var go = Child( parent, name, local );
		var mesh = new GameObject( go, true, "Mesh" );
		mesh.NetworkMode = NetworkMode.Never;
		mesh.Flags |= GameObjectFlags.NotSaved;
		mesh.LocalScale = size / 50f;   // models/dev/box.vmdl is 50 units
		var r = mesh.Components.Create<ModelRenderer>();
		r.Model = Model.Load( "models/dev/box.vmdl" );
		r.Tint = color.WithAlpha( 1f );
		return go;
	}

	protected override void DrawGizmos()
	{
		Gizmo.Draw.Color = LineColor;
		Gizmo.Draw.Line( Vector3.Zero, Vector3.Forward * Length );
		Gizmo.Draw.LineBBox( new BBox( new Vector3( 0, -LaneHalfWidth, 0 ), new Vector3( CarLength, LaneHalfWidth, WallHeight ) ) );
	}
}

/// <summary>The ride console inside a <see cref="HorizontalElevator"/>'s car, or a call button at one of its ends.</summary>
[Title( "Elevator Button" ), Category( "SpaceBox/Interior" ), Icon( "radio_button_checked" )]
public class ElevatorButton : Interactable
{
	public HorizontalElevator Elevator { get; set; }
	/// <summary>The console inside the car (else a call button).</summary>
	public bool InCar { get; set; }
	/// <summary>Call button: at the far end (else the near end).</summary>
	public bool AtFar { get; set; }

	bool CarHere => Elevator.State == (AtFar ? HorizontalElevator.CarState.AtFar : HorizontalElevator.CarState.AtNear);

	public override bool CanInteract( PlayerCharacter character )
	{
		if ( !base.CanInteract( character ) || !Elevator.IsValid() || Elevator.State == HorizontalElevator.CarState.Moving ) return false;
		return InCar ? Elevator.IsAboard( character ) : !CarHere;
	}

	public override string GetPrompt( PlayerCharacter character )
	{
		if ( !Elevator.IsValid() ) return Prompt;
		if ( InCar ) return $"Ride to {(Elevator.State == HorizontalElevator.CarState.AtNear ? Elevator.FarName : Elevator.NearName)}";
		return "Call elevator";
	}

	public override void Interact( PlayerCharacter character ) => Elevator?.Depart();
}
