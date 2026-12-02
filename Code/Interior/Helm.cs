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

	public override bool CanInteract( PlayerCharacter character )
	{
		var ship = Ship;
		return base.CanInteract( character ) && ship.IsValid() && !ship.IsDead
			&& !(ship.Pilot.IsValid() && ship.Pilot.Active);   // someone's already flying
	}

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
