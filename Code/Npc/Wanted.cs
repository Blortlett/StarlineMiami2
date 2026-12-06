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
///  - killing a police officer on foot, anywhere: 2 stars;
///  - damaging a ship flown by a non-police NPC inside police range: 1 star; damaging a police ship, anywhere: 2 stars.
/// Homeless and gang members (house gangs and alley crews) are fair game: hurting or killing them is never a crime.
/// A crime never lowers the level (a civilian killed at 2 stars leaves you at 2), and for now nothing goes past
/// <see cref="CapStars"/>. Every crime restarts the <see cref="Duration"/> timer. While wanted, police in range chase
/// and shoot you (<see cref="PatrolJob"/>, <see cref="PoliceBrain"/>).
///
/// It clears when the timer runs out, or when your home ship is destroyed and you start over in a new one
/// (<see cref="PlayerPilot.Die"/>) - only then have you lost the ship and its loot. Being knocked out aboard an NPC
/// ship doesn't clear it. Paying the fine comes later.
/// </summary>
[Title( "Wanted" ), Category( "SpaceBox/NPC" ), Icon( "gavel" )]
public class Wanted : Component
{
	/// <summary>Stars the HUD draws (lit up to <see cref="Stars"/>).</summary>
	public const int MaxStars = 5;

	/// <summary>The highest level any crime reaches right now (police killers are 2 stars; more comes later).</summary>
	public const int CapStars = 2;

	/// <summary>Seconds a crime keeps you wanted.</summary>
	[Property] public float Duration { get; set; } = 180f;

	/// <summary>Wanted level, 0 (clean) to <see cref="MaxStars"/>. Settable for tests.</summary>
	[Sync] public int Stars { get; set; }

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
		Stars = 0;
		if ( Pilot == PlayerPilot.Local ) Toast.Show( "No longer wanted" );
	}

	/// <summary>Clean slate (home ship destroyed).</summary>
	public void Clear()
	{
		WantedFor = 0f;
		Stars = 0;
	}

	/// <summary>
	/// Raise the wanted level to at least <paramref name="stars"/> (never lowers it, never past <see cref="CapStars"/>)
	/// and restart the timer.
	/// </summary>
	public void Raise( int stars )
	{
		int was = Stars;
		Stars = Math.Clamp( Math.Max( Stars, stars ), 0, CapStars );
		WantedFor = Duration;
		Crimes++;
		if ( Stars > was && Pilot == PlayerPilot.Local )
			Toast.Warn( Stars >= 2 ? $"WANTED {Stars} STARS - you attacked the police" : "WANTED - the police saw that" );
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
			if ( npc.IsHomeless || npc.IsHostile || npc.IsCrew ) return 0;   // the homeless and gangs are fair game
			if ( npc.IsPolice ) return 2;
			return InPoliceRange( victim ) ? 1 : 0;                          // civilians (and anyone else) near a station
		}

		// Ships: damaging one is enough.
		if ( victim.GetComponent<Ship>() is Ship ship )
		{
			if ( ship == Pilot?.HomeShip || ship.IsStatic ) return 0;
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
		Raise( stars );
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
