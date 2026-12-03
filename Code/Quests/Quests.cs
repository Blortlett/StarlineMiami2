namespace SpaceBox;

public enum QuestKind { SupplyRun, LocalGang, GangHideout }

/// <summary>A job on the mission broker's board. <see cref="Available"/> = can be accepted (the others are placeholders
/// shown as "coming soon").</summary>
public sealed record QuestListing(
	QuestKind Kind,
	string Title,
	string Summary,
	string Description,
	string[] Objectives,
	string Location,
	string Difficulty,
	int Payout,
	bool Available );

/// <summary>What the mission broker offers. Fixed for now; later it can roll from a pool per station.</summary>
public static class QuestCatalog
{
	public static readonly QuestListing[] Listings =
	{
		new( QuestKind.SupplyRun,
			"Unload Supplies",
			"Haul crates off a freighter at the docks.",
			"A supply freighter is waiting on the pads and the dock crew walked off the job. Unload its cargo into the station stores before the next shift.",
			new[] { "Go to the docks", "Unload the freighter's crates" },
			"Station docks", "Easy", 400, false ),

		new( QuestKind.LocalGang,
			"Take Out Local Gang",
			"A gang has moved into the housing ring. Clear them out.",
			"A crew of armed squatters has taken over a house in the residential ring and they're shaking down the neighbours. Station security won't go in. Kick the door, put every one of them down, and get paid the moment the last one drops. Expect pistols, and at least one rifle.",
			new[] { "Find the gang's house in the housing ring", "Kill every gang member" },
			"Housing ring", "Medium", 1000, true ),

		new( QuestKind.GangHideout,
			"Raid Off-Station Hideout",
			"Hit a gang hideout on another station.",
			"The gang's bosses run things from a hideout on another station. Fly out there, board it, and wipe them out. Bring a ship and plenty of rounds.",
			new[] { "Fly to the hideout", "Board and clear it" },
			"Off-station", "Hard", 3000, false ),
	};
}
