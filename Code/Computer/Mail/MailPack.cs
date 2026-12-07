namespace SpaceBox;

/// <summary>What a <see cref="MailPack"/> is for.</summary>
public enum MailPackKind
{
	/// <summary>Filler (spam, newsletters, personal chatter): a few are dealt into every NPC's inbox, seeded per machine.</summary>
	Filler,
	/// <summary>A story chain: its messages arrive in a player's inbox one after another, each handing out an objective.</summary>
	Chain,
}

/// <summary>
/// Emails as a data asset (<c>.mail</c>, a JSON file under <c>Assets/mail/</c>), so writing mail never needs code.
///
/// <b>Filler</b> packs are a pool: every NPC's inbox is dealt a seeded handful from all filler packs together (weighted
/// by <see cref="MailEntry.Weight"/>), so a hacked machine always has something to read.
///
/// <b>Chain</b> packs are quest lines: message 1 is sent when the chain starts (<see cref="AutoStart"/>, or once the
/// chain named in <see cref="StartAfter"/> is finished). A message with an objective is only taken on once the player
/// reads it (until then the quest log just says to check your mail). When its <see cref="MailEntry.Done"/> condition is met
/// the player gets its <see cref="MailEntry.Reward"/> and the next message is sent (after its
/// <see cref="MailEntry.Delay"/>). The current message's <see cref="MailEntry.Objective"/> shows in the quest log and
/// tracker; the chain finishes after its last message's condition.
///
/// Text can use <c>{name}</c>, <c>{first}</c> and <c>{address}</c> (the reader) and the terminal's colour tags
/// (<c>[[cyan]]like this[[/]]</c>). See <c>docs/mail.md</c>.
/// </summary>
[AssetType( Name = "Mail Pack", Extension = "mail", Category = "SpaceBox" )]
public class MailPack : GameResource
{
	[Property] public MailPackKind Kind { get; set; } = MailPackKind.Filler;

	/// <summary>Chain: the quest's name in the quest log, e.g. "A Friend in the Wires".</summary>
	[Property, ShowIf( nameof( Kind ), MailPackKind.Chain )] public string Title { get; set; }

	/// <summary>Chain: start for every player as soon as they have a mail account (their first time at any computer's Mail).</summary>
	[Property, ShowIf( nameof( Kind ), MailPackKind.Chain )] public bool AutoStart { get; set; }

	/// <summary>Chain: start once this chain (its file name without extension, e.g. "fixer_01") is finished.</summary>
	[Property, ShowIf( nameof( Kind ), MailPackKind.Chain )] public string StartAfter { get; set; }

	[Property] public List<MailEntry> Messages { get; set; } = new();

	/// <summary>The id other packs and code use: the file name without extension ("fixer_01").</summary>
	public string Id => System.IO.Path.GetFileNameWithoutExtension( ResourcePath ?? ResourceName ?? "" ).ToLowerInvariant();
}

/// <summary>One email in a <see cref="MailPack"/>.</summary>
public class MailEntry
{
	/// <summary>Sender address, e.g. "deals@megasavings.biz".</summary>
	[Property] public string From { get; set; }
	[Property] public string Subject { get; set; }
	[Property, TextArea] public string Body { get; set; }

	/// <summary>Filler: how often this one is picked compared with the others (1 = normal).</summary>
	[Property] public float Weight { get; set; } = 1f;

	/// <summary>Chain: the objective this email hands out, shown in the quest log/tracker. Empty = none (the next email
	/// follows as soon as this one's <see cref="Done"/> is met).</summary>
	[Property] public string Objective { get; set; }

	/// <summary>
	/// Chain: when this step is done. Empty = straight away. Otherwise one of:
	/// <c>read</c> (the player opened this email) · <c>credits 2000</c> (has at least 2000 CR) · <c>earn 1500</c> (gained
	/// 1500 CR since reading this email) · <c>item items/lockpick.item [count]</c> (carrying it) ·
	/// <c>event &lt;name&gt;</c> (game code called <see cref="MailServer.Fire"/> with that name after this email was read).
	/// With an <see cref="Objective"/>, nothing counts until the email has been read.
	/// Built-in events: <c>hack_login</c>, <c>hack_door</c>, <c>loot_house</c>.
	/// </summary>
	[Property] public string Done { get; set; }

	/// <summary>Chain: credits paid when <see cref="Done"/> is met.</summary>
	[Property] public int Reward { get; set; }

	/// <summary>Chain: seconds to wait after the previous step is done before this email arrives.</summary>
	[Property] public float Delay { get; set; } = 3f;
}
