using System;

namespace SpaceBox;

/// <summary>
/// The player's standing with the police: a single Wanted flag with a timer. Lives on the <see cref="PlayerPilot"/>'s
/// object (added by it on start).
///
/// Crimes (reported by the host when the player's damage lands, see <see cref="ReportDamage"/>):
///  - damaging a ship flown by a non-police NPC, or an <see cref="NpcCharacter"/>, inside <see cref="PoliceStation.PoliceRange"/>
///    of a station (out of range nobody sees it);
///  - damaging police, anywhere.
/// Each crime (re)starts the <see cref="Duration"/> timer. While Wanted, police in range chase and shoot you
/// (<see cref="PatrolJob"/>).
///
/// It clears when the timer runs out, or when your home ship is destroyed and you start over in a new one
/// (<see cref="PlayerPilot.Die"/>) - only then have you lost the ship and its loot. Being knocked out aboard an NPC
/// ship doesn't clear it. Paying the fine comes later.
/// </summary>
[Title( "Wanted" ), Category( "SpaceBox/NPC" ), Icon( "gavel" )]
public class Wanted : Component
{
	/// <summary>Seconds a crime keeps you Wanted.</summary>
	[Property] public float Duration { get; set; } = 180f;

	[Sync] public bool IsWanted { get; private set; }

	/// <summary>Seconds of Wanted left (0 when clean). Settable for tests and, later, fines.</summary>
	[Sync] public float WantedFor { get; set; }

	/// <summary>Crimes reported since the start (for tests).</summary>
	public int Crimes { get; private set; }

	public PlayerPilot Pilot => GetComponent<PlayerPilot>();

	/// <summary>The local player's Wanted state, or null.</summary>
	public static Wanted Local => PlayerPilot.Local?.GetComponent<Wanted>();

	protected override void OnUpdate()
	{
		if ( IsProxy ) return;
		if ( WantedFor > 0f ) WantedFor = MathF.Max( 0f, WantedFor - Time.Delta );
		bool now = WantedFor > 0f;
		if ( IsWanted && !now && Pilot == PlayerPilot.Local ) Toast.Show( "No longer wanted" );
		IsWanted = now;
	}

	/// <summary>Clean slate (home ship destroyed).</summary>
	public void Clear()
	{
		WantedFor = 0f;
		IsWanted = false;
	}

	/// <summary>
	/// The player's damage landed on <paramref name="victim"/> (a ship or a character). Decides whether that's a crime
	/// the police saw and, if so, makes you Wanted for <see cref="Duration"/>. Host side; one method so it can become a
	/// host RPC. Returns true if it was a crime.
	/// </summary>
	public bool ReportCrime( GameObject victim )
	{
		if ( !victim.IsValid() ) return false;
		var pilot = Pilot;

		var ship = victim.GetComponent<Ship>();
		var npc = victim.GetComponent<NpcCharacter>();
		if ( ship.IsValid() && (ship == pilot?.HomeShip || ship.IsStatic) ) return false;
		if ( npc.IsValid() && (npc.IsHostile || npc.IsAggressive || npc.IsCrewFighting) ) return false;    // gang members (and a homeless or alley gang already fighting) are fair game

		bool police = ship.IsValid() && ship.GetComponent<PatrolJob>( true ) is not null;
		if ( !police )
		{
			// Only NPCs count: a ship with an AI pilot (still flown, boarded or derelict), or an NPC on foot.
			bool npcVictim = npc.IsValid() || (ship.IsValid() && ship.GetComponent<AIPilot>( true ) is not null);
			if ( !npcVictim ) return false;

			var station = PoliceStation.Nearest( Scene, victim.WorldPosition );
			if ( !station.IsValid() || !station.InRange( victim.WorldPosition ) ) return false;
		}

		bool was = IsWanted;
		WantedFor = Duration;
		IsWanted = true;
		Crimes++;
		if ( !was && pilot == PlayerPilot.Local )
			Toast.Warn( police ? "WANTED - you attacked the police" : "WANTED - the police saw that" );
		return true;
	}

	/// <summary>
	/// Called wherever damage lands (<see cref="Ship.ApplyDamage"/>, <see cref="CharacterBase.ApplyDamage"/>): if a player
	/// did it, let their <see cref="Wanted"/> judge it.
	/// </summary>
	public static void ReportDamage( GameObject victim, GameObject attacker )
	{
		if ( !victim.IsValid() || !attacker.IsValid() || attacker == victim ) return;
		var pilot = PlayerOf( attacker );
		if ( !pilot.IsValid() ) return;
		pilot.GetComponent<Wanted>()?.ReportCrime( victim );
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
