namespace SpaceBox;

public enum QuestKind { EvictHomeless, LocalGang, PirateRaid }

/// <summary>A job on the Station Security bounty board. <see cref="Available"/> = can be accepted (the others are placeholders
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

/// <summary>What Station Security offers. Fixed for now; later it can roll from a pool per station.</summary>
public static class QuestCatalog
{
	/// <summary>The listings. A static keeps its old contents across a hotload: after editing <see cref="Build"/>, restart the
	/// editor (or copy <see cref="Build"/>'s result over it, as Tools/tests/evict_homeless.cs does).</summary>
	public static readonly QuestListing[] Listings = Build();

	/// <summary>The pirate raid's steps (<see cref="QuestLog"/> works out which one you're on from the taxi).</summary>
	public static string[] RaidObjectives => new[]
	{
		"Board the taxi at the dock",
		"Tell the pilot to fly to the pirate station",
		"Ride to the pirate station",
		$"Kill {QuestLog.RaidKillTarget} pirates",
		"Return to the taxi when you're ready",
		"Tell the pilot to take you home",
	};

	public static QuestListing[] Build() => new QuestListing[]
	{
		new( QuestKind.EvictHomeless,
			"Evict the Homeless",
			"Squatters have holed up in a wrecked house. Clear them out.",
			"A band of homeless squatters has dug into one of the wrecked houses in the slums, and the residents' committee wants them gone. Station Security has marked every one of them. Go in and put them all down - expect them to swing bats at you once you start.",
			new[] { "Go to the squatters' house in the slums", "Kill every squatter" },
			"Slums", "Easy", 400, true ),

		new( QuestKind.LocalGang,
			"Take Out Local Gang",
			"A gang has moved into the housing ring. Clear them out.",
			"A crew of armed squatters has taken over a house in the residential ring and they're shaking down the neighbours. Station Security can't spare the officers to go in. Kick the door, put every one of them down, and get paid the moment the last one drops. Expect pistols, and at least one rifle.",
			new[] { "Find the gang's house in the housing ring", "Kill every gang member" },
			"Housing ring", "Medium", 1000, true ),

		new( QuestKind.PirateRaid,
			"Raid the Pirate Station",
			"Ride out to the pirate station at Blight and thin their numbers.",
			"The pirates running out of the station at Blight have been hitting our freighters. Station Security has hired a ship to take you there - it'll be waiting at the nearest free dock. Board it, tell the pilot to go, and once you're docked, go in and kill twelve of them. The pilot waits for you; come back aboard when you're done and leave. Anyone aboard rides along, so bring friends and plenty of rounds.",
			RaidObjectives,
			"Blight · Pirate station", "Hard", 3000, true ),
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
	/// <summary>Who gave it, e.g. "STATION SECURITY" or "SHIPYARD".</summary>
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
	/// <summary>Kill quests: pips (alive of total), else null.</summary>
	public (int Left, int Total)? Pips { get; init; }
	/// <summary>Kill quests: where each living target is (world), for the small markers over their heads, or null.</summary>
	public System.Func<IEnumerable<Vector3>> Targets { get; init; }
	/// <summary>Where the marker points (world), or null for nowhere.</summary>
	public System.Func<Vector3?> Target { get; init; }
	/// <summary>True while the marker should hide (you're already there).</summary>
	public System.Func<PlayerCharacter, bool> Arrived { get; init; }
}
