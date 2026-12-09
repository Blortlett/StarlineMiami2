using System;

namespace SpaceBox;

/// <summary>
/// The player's standing with the police: a wanted level in stars (0 = clean, up to <see cref="MaxStars"/>) with a
/// timer. Lives on the <see cref="PlayerPilot"/>'s object (added by it on start). Shown as stars in the top right of
/// the HUD.
///
/// Crimes (reported by the host when the player's damage lands, see <see cref="ReportDamage"/>), and the level each
/// one raises you to:
///  - killing a civilian on foot inside <see cref="PoliceStation.PoliceRange"/> of a station: 1 star;
///  - killing a police officer on foot, anywhere: 2 stars; at 2 stars, <see cref="CopKillsForThree"/> more: 3 stars;
///  - damaging a ship flown by a non-police NPC inside police range: 1 star; damaging a police ship, anywhere: 2 stars;
///  - destroying any ship: 3 stars at once.
/// Homeless and gang members (house gangs and alley crews) are fair game: hurting or killing them is never a crime.
/// A crime never lowers the level (a civilian killed at 2 stars leaves you at 2), and for now nothing goes past
/// <see cref="CapStars"/>.
///
/// The timer (<see cref="DurationFor"/>: 45 s at 1 star, 90 s at 2, 5 min at 3) restarts with every crime, even one
/// that doesn't raise the level, and whenever a police officer on foot can see you (<see cref="Spotted"/>). While
/// wanted, police chase and shoot you (<see cref="PatrolJob"/>, PoliceBrain.cs); at 2 stars and up, extra officers
/// come for you on a station (<see cref="CivilianSpawner"/>).
///
/// It clears when the timer runs out, or when you die (<see cref="PlayerPilot.Die"/> and knock-outs). Paying the fine
/// comes later.
/// </summary>
[Title( "Wanted" ), Category( "SpaceBox/NPC" ), Icon( "gavel" )]
public class Wanted : Component
{
	/// <summary>Stars the HUD draws (lit up to <see cref="Stars"/>).</summary>
	public const int MaxStars = 5;

	/// <summary>The highest level any crime reaches right now (more comes later).</summary>
	public const int CapStars = 3;

	/// <summary>Police killed while at 2 stars that make it 3.</summary>
	public const int CopKillsForThree = 3;

	/// <summary>Seconds each level lasts from the last crime or sighting.</summary>
	[Property, Group( "Timers" )] public float OneStarTime { get; set; } = 45f;
	[Property, Group( "Timers" )] public float TwoStarTime { get; set; } = 90f;
	[Property, Group( "Timers" )] public float ThreeStarTime { get; set; } = 300f;

	/// <summary>Seconds the timer runs at <paramref name="stars"/>.</summary>
	public float DurationFor( int stars ) => stars switch { <= 0 => 0f, 1 => OneStarTime, 2 => TwoStarTime, _ => ThreeStarTime };

	/// <summary>Seconds the current level lasts.</summary>
	public float Duration => DurationFor( Stars );

	/// <summary>Wanted level, 0 (clean) to <see cref="MaxStars"/>. Settable for tests.</summary>
	[Sync] public int Stars { get; set; }

	/// <summary>Police killed since reaching 2 stars (<see cref="CopKillsForThree"/> of them make it 3).</summary>
	public int CopKillsAtTwo { get; private set; }

	/// <summary>Seconds since the level last went to 0 (or since the start). The spawner sends extra police home on it.</summary>
	public RealTimeSince SinceClean { get; private set; }

	public bool IsWanted => Stars > 0;

	/// <summary>Seconds of wanted left (0 when clean). Settable for tests and, later, fines.</summary>
	[Sync] public float WantedFor { get; set; }

	/// <summary>Crimes reported since the start (for tests).</summary>
	public int Crimes { get; private set; }

	public PlayerPilot Pilot => GetComponent<PlayerPilot>();

	/// <summary>The local player's Wanted state, or null.</summary>
	public static Wanted Local => PlayerPilot.Local?.GetComponent<Wanted>();

	protected override void OnUpdate()
	{
		if ( IsProxy || Stars <= 0 ) return;
		WantedFor = MathF.Max( 0f, WantedFor - Time.Delta );
		if ( WantedFor > 0f ) return;
		Clear();
		if ( Pilot == PlayerPilot.Local ) Toast.Show( "No longer wanted" );
	}

	/// <summary>Clean slate (timer ran out, or the player died).</summary>
	public void Clear()
	{
		if ( Stars > 0 ) SinceClean = 0f;
		WantedFor = 0f;
		Stars = 0;
		CopKillsAtTwo = 0;
	}

	/// <summary>A police officer on foot can see the player: the timer starts over (the level stays).</summary>
	public void Spotted()
	{
		if ( Stars > 0 ) WantedFor = Duration;
	}

	/// <summary>
	/// Raise the wanted level to at least <paramref name="stars"/> (never lowers it, never past <see cref="CapStars"/>)
	/// and restart the timer for the (new) level.
	/// </summary>
	public void Raise( int stars, string why = null )
	{
		int was = Stars;
		Stars = Math.Clamp( Math.Max( Stars, stars ), 0, CapStars );
		if ( Stars != was ) CopKillsAtTwo = 0;
		WantedFor = Duration;
		Crimes++;
		if ( Stars > was && Pilot == PlayerPilot.Local )
			Toast.Warn( $"WANTED {new string( '*', Stars )} - {why ?? "the police saw that"}" );
	}

	/// <summary>A police officer was killed: 2 stars, and at 2 stars every <see cref="CopKillsForThree"/>th makes it 3.</summary>
	void CopKilled()
	{
		if ( Stars == 2 && ++CopKillsAtTwo >= CopKillsForThree ) { Raise( 3, "cop killer" ); return; }
		int kills = CopKillsAtTwo;
		Raise( 2, "you killed a police officer" );
		if ( Stars == 2 ) CopKillsAtTwo = kills;   // Raise resets it only when the level changes; keep the count
	}

	/// <summary>
	/// The player's damage landed on <paramref name="victim"/> (a ship or a character); <paramref name="killed"/> if it
	/// was the killing blow. Decides whether that's a crime and how many stars it's worth (0 = not a crime). Pure rule,
	/// no side effects.
	/// </summary>
	public int StarsFor( GameObject victim, bool killed )
	{
		if ( !victim.IsValid() ) return 0;

		// On foot: only killings count, and only of civilians and police.
		if ( victim.GetComponent<NpcCharacter>() is NpcCharacter npc )
		{
			if ( !killed ) return 0;
			if ( npc.IsHomeless || npc.IsHostile || npc.IsCrew || npc.IsPirate || npc.IsWarGang ) return 0;   // the homeless and gangs are fair game
			if ( npc.IsPolice ) return 2;
			return InPoliceRange( victim ) ? 1 : 0;                          // civilians (and anyone else) near a station
		}

		// Ships: destroying any of them is 3 stars; damaging an NPC's is enough for less.
		if ( victim.GetComponent<Ship>() is Ship ship )
		{
			if ( ship == Pilot?.HomeShip || ship.IsStatic ) return 0;
			if ( killed ) return 3;
			if ( ship.GetComponent<PatrolJob>( true ) is not null ) return 2;
			if ( ship.GetComponent<AIPilot>( true ) is null ) return 0;          // only NPC ships (flown, boarded or derelict)
			return InPoliceRange( victim ) ? 1 : 0;
		}
		return 0;
	}

	bool InPoliceRange( GameObject victim )
	{
		var station = PoliceStation.Nearest( Scene, victim.WorldPosition );
		return station.IsValid() && station.InRange( victim.WorldPosition );
	}

	/// <summary>
	/// Host side: judge the player's damage on <paramref name="victim"/> and raise the wanted level if it was a crime.
	/// One method so it can become a host RPC. Returns true if it was a crime.
	/// </summary>
	public bool ReportCrime( GameObject victim, bool killed = false )
	{
		int stars = StarsFor( victim, killed );
		if ( stars <= 0 ) return false;
		if ( killed && victim.GetComponent<NpcCharacter>() is NpcCharacter { IsPolice: true } ) CopKilled();
		else Raise( stars, stars >= 3 ? "you destroyed a ship" : stars == 2 ? "you attacked the police" : null );
		return true;
	}

	/// <summary>
	/// Called wherever damage lands (<see cref="Ship.ApplyDamage"/>, <see cref="CharacterBase.ApplyDamage"/>): if a player
	/// did it, let their <see cref="Wanted"/> judge it.
	/// </summary>
	public static void ReportDamage( GameObject victim, GameObject attacker, bool killed = false )
	{
		if ( !victim.IsValid() || !attacker.IsValid() || attacker == victim ) return;
		var pilot = PlayerOf( attacker );
		if ( !pilot.IsValid() ) return;
		pilot.GetComponent<Wanted>()?.ReportCrime( victim, killed );
	}

	/// <summary>The player behind an attacker: a player's character, the ship a player is flying, or a player's home ship.</summary>
	public static PlayerPilot PlayerOf( GameObject attacker )
	{
		if ( !attacker.IsValid() ) return null;
		if ( attacker.GetComponent<PlayerCharacter>() is PlayerCharacter pc ) return pc.Player;
		var ship = attacker.GetComponent<Ship>() ?? attacker.GetComponentInParent<Ship>();
		if ( !ship.IsValid() ) return null;
		if ( ship.Pilot is PlayerPilot p ) return p;
		return attacker.Scene.GetAllComponents<PlayerPilot>().FirstOrDefault( x => x.HomeShip == ship );
	}

	/// <summary>Where this player is in the world: their character on a spacewalk, else the ship they're on or flying.</summary>
	public Vector3? PlayerPosition
	{
		get
		{
			var p = Pilot;
			if ( !p.IsValid() || p.IsDead ) return null;
			if ( p.Character.IsValid() && p.Character.IsEva ) return p.Character.WorldPosition;
			if ( p.Ship.IsValid() ) return p.Ship.WorldPosition;
			if ( p.Character.IsValid() && p.Character.Ship.IsValid() ) return p.Character.Ship.WorldPosition;
			return p.HomeShip.IsValid() ? p.HomeShip.WorldPosition : null;
		}
	}

	/// <summary>The ship police chase and shoot: the one the player is flying, else their home ship (on foot the police
	/// go after your ship: their guns can't reach you inside, but a spacewalker near it is fair game).</summary>
	public Ship PursuitTarget
	{
		get
		{
			var p = Pilot;
			if ( !p.IsValid() || p.IsDead ) return null;
			if ( p.Ship.IsValid() ) return p.Ship;
			return p.HomeShip.IsValid() && !p.HomeShip.IsDead ? p.HomeShip : null;
		}
	}
}
