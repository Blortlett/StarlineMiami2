using System;

namespace SpaceBox;

/// <summary>
/// Build mode (B), on foot inside your own ship. Pick a piece from the build list; a ghost follows the
/// mouse on a grid in the ship's own coordinates (R rotates). Green = placeable, red = not:
///  - must sit on the floor, not overlap walls or other pieces, and not block the helm, airlock or
///    where you stand.
/// Left click places it (taking the recipe's materials); right click on a placed piece removes it and
/// refunds the materials, or is declined if they won't fit in your inventory.
/// </summary>
[Title( "Build Mode" ), Category( "SpaceBox/Building" ), Icon( "handyman" )]
public class BuildMode : Component
{
	[Property] public float GridSize { get; set; } = 20f;
	/// <summary>Space kept clear around the helm stand point, airlock and spawn point.</summary>
	[Property] public float KeepClearRadius { get; set; } = 32f;

	public PlayerCharacter Character => GetComponent<PlayerCharacter>();

	public bool IsActive { get; private set; }
	public RecipeDefinition Selected { get; set; }
	public bool CanPlace { get; private set; }
	public string Blocked { get; private set; }

	/// <summary>For automated tests: when set, replaces the mouse position (ship-local cell).</summary>
	public Vector2? ScriptedCell { get; set; }

	/// <summary>Set by the HUD while the mouse is over the build list (so clicks there don't place).</summary>
	public static bool MouseOverUi { get; set; }

	float _yaw;
	Vector2 _pos;
	GameObject _ghost;

	public IEnumerable<RecipeDefinition> Buildables => RecipeDefinition.For( CraftStation.Build );

	public void Toggle()
	{
		IsActive = !IsActive;
		if ( IsActive && Selected is null ) Selected = Buildables.FirstOrDefault();
		if ( !IsActive ) { _ghost?.Destroy(); _ghost = null; }
	}

	protected override void OnDestroy() => _ghost?.Destroy();

	protected override void OnUpdate()
	{
		var ch = Character;
		if ( IsProxy || !ch.IsValid() ) return;

		bool allowed = ch.IsOnFoot && !ch.IsEva && ch.Ship.IsValid() && !ch.Ship.IsDead && ch.Ship == ch.Player?.HomeShip;
		if ( !ch.Typing && InputActions.Pressed( "BuildMode", "b" ) && (allowed || IsActive) ) Toggle();
		if ( IsActive && !allowed ) Toggle();
		if ( !IsActive ) return;

		if ( InputActions.Pressed( "BuildRotate", "r" ) ) _yaw = (_yaw + 90f) % 360f;

		// Mouse -> ship-local floor point, snapped.
		var interior = ch.Interior;
		var ship = ch.Ship;
		var mouse = PlayerPilot.MouseOnPlane( ship.WorldTransform.PointToWorld( new Vector3( 0, 0, interior.FloorHeight ) ).z );
		if ( ScriptedCell is Vector2 sc ) _pos = sc;
		else if ( mouse is Vector3 m )
		{
			var local = ship.WorldTransform.PointToLocal( m );
			_pos = new Vector2( MathF.Round( local.x / GridSize ) * GridSize, MathF.Round( local.y / GridSize ) * GridSize );
		}

		var size = Selected is null ? Vector2.Zero : RotatedSize( Selected.Footprint, _yaw );
		CanPlace = Selected is not null && Validate( interior, _pos, size, out var why );
		Blocked = CanPlace ? null : (Selected is null ? "Pick something to build" : Blocked);
		UpdateGhost( ship, interior, size );

		if ( MouseOverUi ) return;
		if ( Input.Pressed( "Attack1" ) ) TryPlace( interior );
		if ( Input.Pressed( "Attack2" ) ) TryRemove( interior );
	}

	/// <summary>Place / remove at the current cell (what left / right click do).</summary>
	public void PlaceHere() => TryPlace( Character.Interior );
	public void RemoveHere() => TryRemove( Character.Interior );

	static Vector2 RotatedSize( Vector2 s, float yaw ) => ((int)yaw / 90) % 2 == 1 ? new Vector2( s.y, s.x ) : s;

	bool Validate( ShipInterior interior, Vector2 c, Vector2 size, out string why )
	{
		var half = size * 0.5f;
		why = null;

		// On the floor: every corner (and the centre) inside some floor panel.
		var floors = interior.GetComponentsInChildren<InteriorBox>().Where( b => b.Kind == InteriorBox.BoxKind.Floor )
			.Select( b => (pos: interior.ToShipLocal( b.GameObject ).Position, size: b.Size) ).ToList();
		bool OnFloor( Vector2 p ) => floors.Any( f => MathF.Abs( p.x - f.pos.x ) <= f.size.x * 0.5f + 0.5f && MathF.Abs( p.y - f.pos.y ) <= f.size.y * 0.5f + 0.5f );
		foreach ( var corner in new[] { c, c + new Vector2( half.x, half.y ), c + new Vector2( -half.x, half.y ), c + new Vector2( half.x, -half.y ), c - half } )
			if ( !OnFloor( corner ) ) { Blocked = "Must be placed on the floor"; return false; }

		// Not overlapping walls or other pieces (walls are axis-aligned boxes in ship space).
		foreach ( var w in interior.Walls )
		{
			var wh = MathF.Abs( w.AxisX.x ) > 0.5f ? new Vector2( w.HalfX, w.HalfY ) : new Vector2( w.HalfY, w.HalfX );
			if ( MathF.Abs( c.x - w.Center.x ) < half.x + wh.x - 0.5f && MathF.Abs( c.y - w.Center.y ) < half.y + wh.y - 0.5f )
			{ Blocked = "Overlaps a wall or another piece"; return false; }
		}

		// Keep the helm, airlock, spawn point and yourself clear.
		var ship = interior.Ship;
		var keep = new List<Vector3>();
		foreach ( var h in ship.GetComponentsInChildren<Helm>() ) if ( h.StandPoint.IsValid() ) keep.Add( interior.ToShipLocal( h.StandPoint ).Position );
		foreach ( var a in ship.GetComponentsInChildren<Airlock>() ) keep.Add( interior.ToShipLocal( a.GameObject ).Position );
		if ( interior.SpawnPoint.IsValid() ) keep.Add( interior.ToShipLocal( interior.SpawnPoint ).Position );
		keep.Add( Character.LocalPosition );
		foreach ( var k in keep )
		{
			float dx = MathF.Max( 0f, MathF.Abs( k.x - c.x ) - half.x ), dy = MathF.Max( 0f, MathF.Abs( k.y - c.y ) - half.y );
			if ( MathF.Sqrt( dx * dx + dy * dy ) < KeepClearRadius ) { Blocked = "Would block a walkway"; return false; }
		}

		if ( !Selected.HasInputs( Character.Player.Inventory ) ) { Blocked = "Not enough materials"; return false; }
		return true;
	}

	/// <summary>How far from the character (ship-local) a piece may be placed; the host checks it too.</summary>
	public const float MaxReach = 600f;

	/// <summary>Place the selected piece here: the spot is checked on this machine (<see cref="CanPlace"/>), the host checks
	/// you're aboard and pays for it (<see cref="PlayerInventory.RequestBuild"/>) and spawns it for everyone.</summary>
	void TryPlace( ShipInterior interior )
	{
		if ( Selected is null ) return;
		if ( !CanPlace ) { Toast.Warn( Blocked ?? "Can't place that here" ); return; }
		Character.Player.Inventory?.RequestBuild( interior.Ship.GameObject, Selected.ResourcePath, _pos, _yaw );
	}

	/// <summary>Host side: make a placed piece in <paramref name="interior"/> at ship-local <paramref name="pos"/>, network-spawned
	/// (owned by the host). Its walls join the interior on every machine (<see cref="PlacedPiece"/>).</summary>
	public static GameObject SpawnPiece( ShipInterior interior, RecipeDefinition recipe, Vector2 pos, float yaw )
	{
		var prefab = string.IsNullOrEmpty( recipe.PlaceablePrefab ) ? null : GameObject.GetPrefab( recipe.PlaceablePrefab );
		var go = prefab is not null ? prefab.Clone() : new GameObject( true, recipe.DisplayName );
		go.SetParent( interior.GameObject, false );
		go.LocalPosition = new Vector3( pos.x, pos.y, interior.FloorHeight );
		go.LocalRotation = Rotation.FromYaw( yaw );
		go.Name = recipe.DisplayName;

		var piece = go.GetComponent<PlacedPiece>() ?? go.Components.Create<PlacedPiece>();
		piece.Recipe = recipe;
		piece.Footprint = recipe.Footprint;
		if ( go.GetComponent<InteriorBox>() is null )
		{
			var box = go.Components.Create<InteriorBox>();
			box.Kind = InteriorBox.BoxKind.Wall;
			box.Size = new Vector3( recipe.Footprint.x, recipe.Footprint.y, 80 );
		}

		if ( Networking.IsActive ) go.NetworkSpawn();
		interior.RequestRebuild();
		return go;
	}

	/// <summary>Remove the piece under the cursor, for a refund (<see cref="PlayerInventory.RequestRemovePiece"/>).</summary>
	void TryRemove( ShipInterior interior )
	{
		var hit = interior.GetComponentsInChildren<PlacedPiece>().FirstOrDefault( p =>
		{
			var rel = interior.ToShipLocal( p.GameObject );
			var sz = RotatedSize( p.Footprint, MathF.Round( rel.Rotation.Yaw() / 90f ) * 90f % 360f );
			return MathF.Abs( _pos.x - rel.Position.x ) <= sz.x * 0.5f && MathF.Abs( _pos.y - rel.Position.y ) <= sz.y * 0.5f;
		} );
		if ( hit is null ) return;
		if ( Character.OpenBench.IsValid() && Character.OpenBench.GameObject == hit.GameObject ) Character.OpenBench = null;
		Character.Player.Inventory?.RequestRemovePiece( hit.GameObject );
	}

	void UpdateGhost( Ship ship, ShipInterior interior, Vector2 size )
	{
		if ( Selected is null ) { _ghost?.Destroy(); _ghost = null; return; }
		if ( !_ghost.IsValid() )
		{
			_ghost = new GameObject( true, "Build Ghost" );
			_ghost.NetworkMode = NetworkMode.Never;
			_ghost.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NoInterpolation;
			Effects.CreateGlow( _ghost, Color.White, Vector3.One * 64f );
		}
		_ghost.SetParent( ship.GameObject, false );
		_ghost.LocalPosition = new Vector3( _pos.x, _pos.y, interior.FloorHeight + 30f );
		_ghost.LocalRotation = Rotation.Identity;
		var glow = _ghost.Children.FirstOrDefault();
		if ( glow is null ) return;
		// A flat glowing box (the sphere mesh scaled is fine as a placeholder marker).
		glow.LocalScale = new Vector3( size.x, size.y, 60f ) / 64f;
		if ( glow.GetComponent<ModelRenderer>() is ModelRenderer r )
		{
			r.Model = Model.Load( "models/dev/box.vmdl" );
			glow.LocalScale = new Vector3( size.x, size.y, 60f ) / 50f;
			r.Tint = (CanPlace ? new Color( 0.3f, 1f, 0.45f ) : new Color( 1f, 0.3f, 0.25f )) * 0.9f;
		}
	}
}
