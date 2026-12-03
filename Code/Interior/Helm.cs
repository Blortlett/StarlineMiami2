namespace SpaceBox;

/// <summary>
/// The ship's controls. Using it hands the ship to the character's player (their <see cref="PlayerPilot"/>
/// possesses it). Leaving the helm (F) puts the character back at <see cref="StandPoint"/>, facing the helm.
/// </summary>
[Title( "Helm" ), Category( "SpaceBox/Interior" ), Icon( "sports_esports" )]
public class Helm : Interactable
{
	/// <summary>Where the character stands when they leave the helm. Its forward should face the helm.</summary>
	[Property] public GameObject StandPoint { get; set; }

	public Helm()
	{
		Prompt = "Take helm";
	}

	/// <summary>Your own ship's helm only, and only while nobody else is flying it.</summary>
	public override bool CanInteract( PlayerCharacter character )
	{
		var ship = Ship;
		return base.CanInteract( character ) && ship.IsValid() && !ship.IsDead && IsOwnShip( character )
			&& !(ship.Pilot.IsValid() && ship.Pilot.Active);   // someone's already flying
	}

	/// <summary>Another ship's helm (a boarded NPC ship) can't be taken: loot only.</summary>
	public override string Refusal( PlayerCharacter character ) =>
		base.CanInteract( character ) && Ship.IsValid() && !Ship.IsDead && !IsOwnShip( character ) ? "Locked - this isn't your ship" : null;

	/// <summary>Is this the character's player's home ship, or an <see cref="UnclaimedShip"/> they can claim by flying it
	/// (only while they have no ship)? No player = e.g. the flight sandbox: not locked.</summary>
	bool IsOwnShip( PlayerCharacter character ) =>
		character?.Player is not PlayerPilot p || p.HomeShip == Ship || (Ship.IsValid() && Ship.IsClaimedBy( Net.LocalId ))
		|| (!p.HomeShip.IsValid() && UnclaimedShip.Is( Ship ));

	public override string GetPrompt( PlayerCharacter character ) =>
		!IsOwnShip( character ) ? "Helm (locked)" : UnclaimedShip.Is( Ship ) ? "Take helm (claim this ship)" : Prompt;

	public override void Interact( PlayerCharacter character )
	{
		character.Player?.TakeHelm( this );
	}

	protected override void DrawGizmos()
	{
		if ( !StandPoint.IsValid() ) return;
		var local = WorldTransform.ToLocal( StandPoint.WorldTransform );
		Gizmo.Draw.Color = Color.Green;
		Gizmo.Draw.Arrow( local.Position, local.Position + local.Rotation.Forward * 40f, 8f, 4f );
	}
}
