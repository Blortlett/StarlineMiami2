using System;

namespace SpaceBox;

/// <summary>
/// Shared dialogue rules (both modes): which lines and conversations an NPC has, conditions on the player, the host-side
/// actions, names and text substitution. Barks are in NpcCharacter.Dialogue.cs, the face-to-face conversation in
/// <see cref="DialogueSession"/>; the data is <see cref="BarkPack"/> / <see cref="Conversation"/>.
/// </summary>
public static class Dialogue
{
	// ───────────────────────────── Tuning ─────────────────────────────

	/// <summary>A player passing this close (units, ~6.5 m) may set off a bark.</summary>
	public static float BarkRange = 260f;
	/// <summary>Seconds an NPC waits after barking before it may bark again.</summary>
	public static float BarkCooldown = 25f;
	/// <summary>Seconds between any two barks aimed at the same player (keeps a crowded street from all talking at once).</summary>
	public static float BarkGapPerPlayer = 3.5f;

	/// <summary>Multiplies every <see cref="BarkChance"/> (tests set it high to force barks).</summary>
	public static float BarkChanceScale = 1f;

	/// <summary>Chance a walk-past sets the NPC off, by who it is.</summary>
	public static float BarkChance( DialogueSpeaker s ) => BarkChanceScale * s switch
	{
		DialogueSpeaker.Civilian => 0.3f,
		DialogueSpeaker.Homeless => 0.5f,
		DialogueSpeaker.Police => 0.35f,
		DialogueSpeaker.Gang => 0.55f,
		_ => 0f,
	};

	/// <summary>Seconds a bubble stays up for <paramref name="text"/> (longer lines stay longer).</summary>
	public static float BubbleTime( string text ) => 2.6f + (text?.Length ?? 0) * 0.045f;

	// ───────────────────────────── Content ─────────────────────────────

	public static IEnumerable<BarkPack> BarkPacks => ResourceLibrary.GetAll<BarkPack>().Where( p => p is not null );
	public static IEnumerable<Conversation> Conversations => ResourceLibrary.GetAll<Conversation>().Where( c => c is not null && c.Nodes.Count > 0 );

	/// <summary>A bark line for <paramref name="speaker"/> that suits <paramref name="player"/>, or null.</summary>
	public static BarkLine PickBark( DialogueSpeaker speaker, PlayerCharacter player, Random rng )
	{
		var lines = BarkPacks.Where( p => p.Speaker == speaker ).SelectMany( p => p.Lines )
			.Where( l => !string.IsNullOrWhiteSpace( l.Text ) && Holds( l.When, player ) ).ToList();
		return Weighted( lines, l => l.Weight, rng );
	}

	/// <summary>The conversation <paramref name="npc"/> has with <paramref name="player"/>: its <see cref="NpcTalk"/>'s own
	/// if set, else one of its speaker kind's, picked by a seed (the NPC and how many times this player has talked to it).</summary>
	public static Conversation PickConversation( NpcCharacter npc, PlayerCharacter player, int seed )
	{
		if ( npc.GetComponent<NpcTalk>()?.Conversation is Conversation own && own.Nodes.Count > 0 ) return own;
		if ( npc.IsTaxiDriver ) return ResourceLibrary.Get<Conversation>( RaidTaxi.ConversationPath );
		var pool = Conversations.Where( c => c.Speaker == npc.TalkSpeaker && Holds( c.When, player, npc ) ).OrderBy( c => c.ResourcePath ).ToList();
		return Weighted( pool, c => c.Weight, new Random( seed ) );
	}

	static T Weighted<T>( List<T> items, Func<T, float> weight, Random rng ) where T : class
	{
		if ( items.Count == 0 ) return null;
		float total = items.Sum( i => MathF.Max( 0f, weight( i ) ) );
		if ( total <= 0f ) return items[rng.Next( items.Count )];
		float r = rng.Float( 0f, total );
		foreach ( var i in items )
		{
			r -= MathF.Max( 0f, weight( i ) );
			if ( r <= 0f ) return i;
		}
		return items[^1];
	}

	// ───────────────────────────── Conditions ─────────────────────────────

	/// <summary>The player's inventory (on the host a remote player's character has no <see cref="PlayerCharacter.Player"/>
	/// link, so it's looked up by owner).</summary>
	static PlayerInventory InventoryOf( PlayerCharacter p ) =>
		p?.Player?.Inventory ?? (p.IsValid() ? Net.InventoryOf( p.Scene, p.Network.OwnerId ) : null);

	public static bool IsWanted( PlayerCharacter p ) => InventoryOf( p )?.GetComponent<Wanted>()?.IsWanted == true;
	public static bool IsArmed( PlayerCharacter p ) => p?.HeldWeapon is not null;

	static bool Holds( BarkWhen when, PlayerCharacter p ) => when switch
	{
		BarkWhen.PlayerWanted => IsWanted( p ),
		BarkWhen.PlayerNotWanted => !IsWanted( p ),
		BarkWhen.PlayerArmed => IsArmed( p ),
		BarkWhen.PlayerUnarmed => !IsArmed( p ),
		BarkWhen.PlayerHurt => p.IsValid() && p.Health < p.MaxHealth * 0.5f,
		_ => true,
	};

	/// <summary>Credits the player has (the local inventory on a client, theirs on the host).</summary>
	static int CreditsOf( PlayerCharacter p ) => InventoryOf( p )?.Credits ?? 0;

	/// <summary>Does a choice/conversation condition hold? Null if it does, else a short reason ("Need 50 CR").</summary>
	public static string Why( string condition, PlayerCharacter p, NpcCharacter npc = null )
	{
		if ( string.IsNullOrWhiteSpace( condition ) ) return null;
		var words = condition.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		for ( int i = 0; i < words.Length; i++ )
		{
			switch ( words[i].ToLowerInvariant() )
			{
				case "credits" when i + 1 < words.Length && int.TryParse( words[i + 1], out var n ):
					i++;
					if ( CreditsOf( p ) < n ) return $"Need {n:N0} CR";
					break;
				case "has" when i + 2 < words.Length && int.TryParse( words[i + 2], out var count ):
					var item = Items.Get( words[i + 1] );
					i += 2;
					if ( item is null || (InventoryOf( p )?.Count( item ) ?? 0) < count ) return item?.IsDrug == true ? $"Need {count} g of {item.DisplayName}" : $"Need {count} {item?.DisplayName}";
					break;
				case "wanted": if ( !IsWanted( p ) ) return "Only when wanted"; break;
				case "!wanted": if ( IsWanted( p ) ) return "Not while wanted"; break;
				case "armed": if ( !IsArmed( p ) ) return "Need a weapon out"; break;
				case "!armed": if ( IsArmed( p ) ) return "Put your weapon away"; break;
				case "taxi_out": if ( RaidTaxi.Of( npc )?.CanDepart( p ) != true ) return "Not now"; break;
				case "taxi_done": if ( RaidTaxi.Of( npc ) is not RaidTaxi t1 || !t1.CanReturn( p ) || !t1.Cleared ) return "Not now"; break;
				case "taxi_abort": if ( RaidTaxi.Of( npc ) is not RaidTaxi t2 || !t2.CanReturn( p ) || t2.Cleared ) return "Not now"; break;
			}
		}
		return null;
	}

	static bool Holds( string condition, PlayerCharacter p, NpcCharacter npc = null ) => Why( condition, p, npc ) is null;

	/// <summary>Why <paramref name="c"/> can't be picked right now (its condition, plus any <c>pay N</c>), or null.</summary>
	public static string ChoiceBlocked( DialogueChoice c, PlayerCharacter p, NpcCharacter npc )
	{
		if ( Why( c.Condition, p, npc ) is string why ) return why;
		int pay = Pay( c.Action );
		return pay > 0 && CreditsOf( p ) < pay ? $"Need {pay:N0} CR" : null;
	}

	static int Pay( string action )
	{
		int total = 0;
		foreach ( var (verb, arg) in Actions( action ) )
			if ( verb == "pay" && int.TryParse( arg, out var n ) ) total += n;
		return total;
	}

	static IEnumerable<(string Verb, string Arg)> Actions( string action )
	{
		if ( string.IsNullOrWhiteSpace( action ) ) yield break;
		foreach ( var part in action.Split( ';', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var t = part.Trim();
			int sp = t.IndexOf( ' ' );
			yield return sp < 0 ? (t.ToLowerInvariant(), "") : (t[..sp].ToLowerInvariant(), t[(sp + 1)..].Trim());
		}
	}

	// ───────────────────────────── Actions (host) ─────────────────────────────

	/// <summary>Host: run a choice's <see cref="DialogueChoice.Action"/> for <paramref name="player"/> talking to
	/// <paramref name="npc"/>. Refused (nothing happens) if the choice is blocked.</summary>
	public static void RunActions( DialogueChoice c, PlayerCharacter player, NpcCharacter npc, PlayerInventory inv )
	{
		if ( !Net.IsAuthority || c is null || ChoiceBlocked( c, player, npc ) is not null ) return;
		foreach ( var (verb, arg) in Actions( c.Action ) )
		{
			switch ( verb )
			{
				case "pay" when int.TryParse( arg, out var n ) && n > 0:
					inv?.AddCredits( -n );
					inv?.Notify( $"Paid {n:N0} CR" );
					break;
				case "give" when int.TryParse( arg, out var n ) && n > 0:
					inv?.AddCredits( n );
					inv?.Notify( $"+{n:N0} CR" );
					break;
				case "event":
					MailServer.Fire( inv?.GetComponent<PlayerPilot>(), arg );
					break;
				case "aggro":
					npc?.DialogueAggro( player );
					break;
				case "flee":
					npc?.DialogueFlee( player );
					break;
				case "taxi":
					RaidTaxi.Of( npc )?.HostGo( player );
					break;
				default:
					Log.Warning( $"Dialogue: unknown action '{verb}'" );
					break;
			}
		}
	}

	// ───────────────────────────── Names and text ─────────────────────────────

	static readonly string[] First =
	{
		"Ade", "Bex", "Cal", "Dara", "Eli", "Fen", "Gus", "Hana", "Ivo", "Jun", "Kit", "Lena", "Milo", "Nadia", "Oren", "Pia",
		"Quinn", "Rosa", "Sami", "Tova", "Ula", "Vic", "Wes", "Xan", "Yara", "Zeke", "Marta", "Dmitri", "Priya", "Tomas",
		"Ines", "Kofi", "Lu", "Nell", "Otto", "Rin", "Sol", "Tam", "Vera", "Wim",
	};

	static readonly string[] Last =
	{
		"Abara", "Brandt", "Castell", "Doyle", "Eze", "Falk", "Grieve", "Holm", "Ivanova", "Juarez", "Kade", "Lowe", "Maro",
		"Nakamura", "Okafor", "Pell", "Quist", "Reyes", "Sato", "Thorne", "Ulrich", "Vance", "Webb", "Yilmaz", "Zane",
	};

	static readonly string[] Street =
	{
		"Knuckles", "Spanner", "Rat", "Two-Teeth", "Shiv", "Brick", "Ghost", "Static", "Mags", "Fuse", "Crank", "Pipes",
		"Socket", "Slag", "Wick", "Rivet",
	};

	/// <summary>The NPC's name, the same on every machine (seeded by its object id).</summary>
	public static string NameOf( NpcCharacter npc )
	{
		if ( npc.GetComponent<NpcTalk>()?.DisplayName is string own && own.Length > 0 ) return own;
		int h = Interactable.StableHash( npc.GameObject.Id.ToString() );
		string first = First[h % First.Length], last = Last[(h / First.Length) % Last.Length];
		return npc.TalkSpeaker switch
		{
			DialogueSpeaker.Police => $"Officer {last}",
			DialogueSpeaker.Gang => Street[h % Street.Length],
			DialogueSpeaker.Homeless => first,
			_ => $"{first} {last}",
		};
	}

	/// <summary>Who they are, under the name ("Resident", "Station Police"...).</summary>
	public static string RoleOf( NpcCharacter npc ) => npc.GetComponent<NpcTalk>()?.Role is string r && r.Length > 0 ? r : npc.IsTaxiDriver ? "Taxi Pilot" : npc.TalkSpeaker switch
	{
		DialogueSpeaker.Police => "Station Police",
		DialogueSpeaker.Gang => "Alley Crew",
		DialogueSpeaker.Homeless => "Squatter",
		DialogueSpeaker.Civilian => "Resident",
		_ => "",
	};

	public static string PlayerName( PlayerCharacter p )
	{
		var name = p.IsValid() && p.Network.Owner is Connection c ? c.DisplayName : Connection.Local?.DisplayName;
		return string.IsNullOrWhiteSpace( name ) ? "stranger" : name;
	}

	/// <summary>Fill in <c>{npc}</c>, <c>{player}</c> and <c>{first}</c> (the player's first word).</summary>
	public static string Format( string text, NpcCharacter npc, PlayerCharacter p )
	{
		if ( string.IsNullOrEmpty( text ) ) return "";
		var player = PlayerName( p );
		return text.Replace( "{npc}", npc.IsValid() ? NameOf( npc ) : "" )
			.Replace( "{player}", player )
			.Replace( "{first}", player.Split( ' ' )[0] );
	}
}
