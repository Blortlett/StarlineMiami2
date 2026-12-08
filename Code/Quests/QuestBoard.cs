using System;
namespace SpaceBox;

/// <summary>
/// The mission broker on a station. E opens the quest board (PlayerHud draws it): the jobs on offer on the left, the
/// selected one's details on the right, Accept / Abandon. No dialogue yet.
/// </summary>
[Title( "Quest Board" ), Category( "SpaceBox/Quests" ), Icon( "assignment" )]
public class QuestBoard : Interactable
{
	protected override void OnStart() => DressStaff( Outfits.Broker );

	public QuestBoard()
	{
		Prompt = "Missions";
		Range = 150f;
	}

	public override string GetPrompt( PlayerCharacter character ) => character?.OpenQuestBoard == this ? "Close" : "Missions";

	public override void Interact( PlayerCharacter character )
	{
		character.OpenQuestBoard = character.OpenQuestBoard == this ? null : this;
		if ( character.OpenQuestBoard == this )
		{
			character.OpenTrader = null;
			character.OpenBench = null;
			character.OpenShipyard = null;
			character.OpenBlackjack = null;
			character.OpenDealer = null;
			if ( character.Player?.Inventory is PlayerInventory inv ) inv.IsOpen = false;
		}
	}

	/// <summary>The station this board hands out work on.</summary>
	public Ship Station => Ship;

	/// <summary>Ask the host to start <paramref name="q"/> for <paramref name="character"/>'s player (<see cref="QuestLog.RequestAccept"/>).</summary>
	public bool Accept( PlayerCharacter character, QuestListing q )
	{
		var log = QuestLog.For( character?.Player );
		if ( log is null || !log.CanAccept( q ) ) return false;
		log.RequestAccept( GameObject, Array.IndexOf( QuestCatalog.Listings, q ) );
		return true;
	}
}
