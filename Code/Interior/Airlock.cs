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
			var box = ship.GetComponent<BoxCollider>();
			float back = box.IsValid() ? box.Center.x - box.Scale.x * 0.5f : -300f;
			return ship.WorldTransform.PointToWorld( new Vector3( back - OutsideGap, 0, 0 ) ).WithZ( ship.WorldPosition.z );
		}
	}

	public override string GetPrompt( PlayerCharacter character ) => character?.IsEva == true ? "Enter ship" : "Spacewalk";

	public override bool CanInteract( PlayerCharacter character ) =>
		base.CanInteract( character ) && Ship.IsValid() && !Ship.IsDead;

	public override void Interact( PlayerCharacter character )
	{
		if ( character.IsEva ) character.EnterShip( this );
		else character.StartSpacewalk( this );
	}
}
