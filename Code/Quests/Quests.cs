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

/// <summary>
/// One of the player's active quests, as the quest log panel, the tracker and the target marker see it. Built each frame by
/// <see cref="QuestLog.Active"/> from what the quest really is (a board contract, a ship waiting at a dock, ...).
/// </summary>
public sealed class PersonalQuest
{
	/// <summary>Stable id while the quest lasts, e.g. "board:LocalGang" or "ship:&lt;guid&gt;" (what tracking remembers).</summary>
	public string Key { get; init; }
	/// <summary>Who gave it, e.g. "MISSION BROKER" or "SHIPYARD".</summary>
	public string Giver { get; init; }
	public string Title { get; init; }
	public string Summary { get; init; }
	public string Description { get; init; }
	public string[] Objectives { get; init; } = System.Array.Empty<string>();
	/// <summary>Index of the objective you're on (earlier ones show as done).</summary>
	public int Step { get; init; }
	public string Location { get; init; }
	/// <summary>"1,000 CR", or null for none.</summary>
	public string Reward { get; init; }
	/// <summary>Live progress lines for the tracker and the detail panel, e.g. "Gang members left: 2 / 4".</summary>
	public string[] Status { get; init; } = System.Array.Empty<string>();
	/// <summary>Gang quest: pips (alive of total), else null.</summary>
	public (int Left, int Total)? Pips { get; init; }
	/// <summary>Where the marker points (world), or null for nowhere.</summary>
	public System.Func<Vector3?> Target { get; init; }
	/// <summary>True while the marker should hide (you're already there).</summary>
	public System.Func<PlayerCharacter, bool> Arrived { get; init; }
}
