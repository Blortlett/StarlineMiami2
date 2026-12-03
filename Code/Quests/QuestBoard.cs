namespace SpaceBox;

/// <summary>
/// The mission broker on a station. E opens the quest board (PlayerHud draws it): the jobs on offer on the left, the
/// selected one's details on the right, Accept / Abandon. No dialogue yet.
/// </summary>
[Title( "Quest Board" ), Category( "SpaceBox/Quests" ), Icon( "assignment" )]
public class QuestBoard : Interactable
{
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
			if ( character.Player?.Inventory is PlayerInventory inv ) inv.IsOpen = false;
		}
	}

	/// <summary>The station this board hands out work on.</summary>
	public Ship Station => Ship;

	public bool Accept( PlayerCharacter character, QuestListing q )
	{
		var log = QuestLog.For( character?.Player );
		return log is not null && log.Accept( q, Station );
	}
}
