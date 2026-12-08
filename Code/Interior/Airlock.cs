namespace SpaceBox;

/// <summary>
/// The way in and out of a ship. Inside: E takes you out on a spacewalk, appearing just behind the hull.
/// Outside: E near the outer door (behind the ship) brings you back in, standing here.
/// </summary>
[Title( "Airlock" ), Category( "SpaceBox/Interior" ), Icon( "door_sliding" )]
public class Airlock : Interactable
{
	/// <summary>How far behind the hull the outer door is.</summary>
	[Property] public float OutsideGap { get; set; } = 90f;

	/// <summary>Where the outer door is, instead of behind the hull (a station dock's airlock: its door is over the pads).
	/// Only its XY is used; the door is always level with the flight plane.</summary>
	[Property] public GameObject OutsideMarker { get; set; }

	public Airlock()
	{
		Prompt = "Spacewalk";
		Range = 100f;
	}

	/// <summary>World position of the outer door: straight behind the ship's hull, level with the flight plane.</summary>
	public Vector3 OutsidePoint
	{
		get
		{
			var ship = Ship;
			if ( !ship.IsValid() ) return WorldPosition;
			if ( OutsideMarker.IsValid() ) return OutsideMarker.WorldPosition.WithZ( ship.WorldPosition.z );
			float back = ship.RearX( -300f );
			return ship.WorldTransform.PointToWorld( new Vector3( back - OutsideGap, 0, 0 ) ).WithZ( ship.WorldPosition.z );
		}
	}

	public override string GetPrompt( PlayerCharacter character )
	{
		if ( FromDockFloor( character ) )
			return !CanEnterFromOutside( character ) ? $"{Ship.DisplayName} (locked)"
				: Ship == character.Player?.HomeShip ? "Board your ship"
				: ShipOrder.For( Ship, character ) is not null ? $"Board your new {Ship.DisplayName}"
				: UnclaimedShip.Is( Ship ) ? $"Board the unclaimed {Ship.DisplayName}"
				: RaidTaxi.IsTaxi( Ship ) ? "Board the taxi"
				: $"Board the {Ship.DisplayName}";
		if ( character?.IsEva == true ) return Ship?.IsStatic == true ? "Enter station" : "Enter ship";
		if ( DockedStation is not null ) return "Disembark";
		if ( ShipInMyDock( character ) is Ship s )
			return s == character?.Player?.HomeShip ? "Board your ship"
				: ShipOrder.For( s, character ) is not null ? $"Board your new {s.DisplayName}"
				: RaidTaxi.IsTaxi( s ) ? "Board the taxi"
				: $"Board the unclaimed {s.DisplayName}";
		return "Spacewalk";
	}

	/// <summary>This is a station dock's airlock and there's a ship parked in the dock the character may walk aboard: one they
	/// bought (<see cref="ShipOrder"/>), their home ship, or (while they have none) an <see cref="UnclaimedShip"/>. Null if none.</summary>
	public Ship ShipInMyDock( PlayerCharacter character )
	{
		if ( GetComponentInParent<DockZone>() is not DockZone dock || character?.Player is not PlayerPilot p ) return null;
		// A ship you bought, waiting in this dock, comes first; then your own ship.
		if ( Scene.GetAllComponents<ShipOrder>().Select( o => o.Ship ).FirstOrDefault( s => ShipOrder.For( s, character ) is not null && dock.Contains( s.WorldPosition ) ) is Ship bought )
			return bought;
		if ( HomeShipInMyDock( character ) ) return p.HomeShip;
		// A raid taxi parked here (anyone may ride along).
		if ( Scene.GetAllComponents<RaidTaxi>().FirstOrDefault( t => t.IsParked && dock.Contains( t.WorldPosition ) )?.Ship is Ship taxi ) return taxi;
		if ( p.HomeShip.IsValid() ) return null;
		return Scene.GetAllComponents<UnclaimedShip>().Select( u => u.GetComponent<Ship>() )
			.FirstOrDefault( s => UnclaimedShip.Is( s ) && dock.Contains( s.WorldPosition ) );
	}

	/// <summary>The station dock this (ship's) airlock opens into, if the ship is parked in one.</summary>
	public DockZone DockedStation =>
		Ship.IsValid() && !Ship.IsStatic && DockZone.Find( Scene, OutsidePoint ) is DockZone d && d.Station != Ship ? d : null;

	/// <summary>This is a station dock's airlock and the character's home ship is parked in that dock.</summary>
	public bool HomeShipInMyDock( PlayerCharacter character ) =>
		GetComponentInParent<DockZone>() is DockZone dock && character?.Player?.HomeShip is Ship home
		&& home.IsValid() && !home.IsDead && dock.Contains( home.WorldPosition );

	/// <summary>The character is walking the floor of the station dock this (ship's) airlock's outer door opens into: they
	/// board through the ship's rear door from the dock, no spacewalk.</summary>
	public bool FromDockFloor( PlayerCharacter character ) =>
		character.IsValid() && !character.IsEva && character.Ship.IsValid() && character.Ship.IsStatic
		&& character.Ship != Ship && DockedStation is DockZone d && d.Station == character.Ship;

	public override bool CanInteract( PlayerCharacter character ) =>
		base.CanInteract( character ) && Ship.IsValid() && !Ship.IsDead
		&& (character?.IsEva != true || CanEnterFromOutside( character ))
		&& (!FromDockFloor( character ) || CanEnterFromOutside( character ));

	public override string Refusal( PlayerCharacter character ) =>
		FromDockFloor( character ) && !Ship.IsDead && !CanEnterFromOutside( character ) ? "Locked - this isn't your ship" : null;

	/// <summary>
	/// From outside: your own ship, stations, and a <see cref="Boardable"/> NPC ship while it can be boarded
	/// (a miner holding station to mine, or a derelict). Every other ship's airlock is locked.
	/// </summary>
	public bool CanEnterFromOutside( PlayerCharacter character )
	{
		var ship = Ship;
		if ( !ship.IsValid() ) return false;
		if ( ship.IsStatic ) return true;   // stations
		if ( character?.Player.IsValid() == true && character.Player.HomeShip == ship ) return true;
		if ( ShipOrder.For( ship, character ) is not null ) return true;
		if ( ship.GetComponent<RaidTaxi>() is RaidTaxi taxi && taxi.IsParked ) return true;   // anyone may ride a raid taxi
		if ( character?.Player.IsValid() == true && !character.Player.HomeShip.IsValid() && UnclaimedShip.Is( ship ) ) return true;
		return ship.GetComponent<Boardable>() is Boardable b && b.CanBoard;
	}

	public override void Interact( PlayerCharacter character )
	{
		if ( FromDockFloor( character ) ) character.MoveAboard( Ship, GameObject );
		else if ( character.IsEva ) character.EnterShip( this );
		else character.StartSpacewalk( this );
	}
}
