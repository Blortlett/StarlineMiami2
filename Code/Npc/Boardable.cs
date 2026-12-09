using System;

namespace SpaceBox;

/// <summary>
/// Lets a player board this NPC ship through its rear airlock (only miners this pass).
///  - <see cref="CanBoard"/>: while the miner holds station to mine (<see cref="MineJob.States.Mining"/>), or once it's
///    <see cref="IsDerelict"/>. Not while it's flying between rocks. <see cref="Airlock.CanEnterFromOutside"/> asks this.
///  - While a player is aboard, or the captain is away from the helm (fighting, walking back), the AI lets go of the controls:
///    the pilot is told to <see cref="AIPilot.Idle"/> and switched off, so the ship sits on cruise control and the
///    <see cref="MineJob"/> pauses. When the captain is back at the helm, both resume.
///  - When the captain dies (or is gone), the ship is <see cref="IsDerelict"/> for good: AI and job off, hold open.
///    <see cref="NpcSpawner"/> removes a derelict once nobody has been aboard or near it for a while.
/// The captain is the <see cref="NpcCharacter"/> with <see cref="NpcCharacter.IsCaptain"/> under this ship; if the prefab
/// has none, one is spawned at the helm. Simulated by the host.
/// </summary>
[Title( "Boardable" ), Category( "SpaceBox/NPC" ), Icon( "login" )]
public class Boardable : Component
{
	/// <summary>A player within this distance (units) of the ship counts as watching it (derelicts aren't removed).</summary>
	[Property] public float WatchDistance { get; set; } = 9000f;

	public Ship Ship => GetComponent<Ship>();
	public AIPilot Pilot => GetComponent<AIPilot>( true );   // also while switched off
	public MineJob MineJob => GetComponent<MineJob>();

	/// <summary>The ship's captain (null once it's gone).</summary>
	public NpcCharacter Captain { get; private set; }

	/// <summary>The captain is dead: no AI, the hold is open, and the spawner will clear the ship away.</summary>
	[Sync] public bool IsDerelict { get; private set; }

	/// <summary>A player is standing inside (on foot, not on a spacewalk).</summary>
	public bool IsBoarded
	{
		get
		{
			// Every fixed update for every boardable ship: a plain loop, not PlayersAboard()'s LINQ.
			var ship = Ship;
			var all = CharacterBase.All;
			for ( int i = 0; i < all.Count; i++ )
				if ( all[i] is PlayerCharacter c && c.IsValid() && c.Ship == ship && !c.IsEva && c.Health > 0f ) return true;
			return false;
		}
	}

	/// <summary>The AI is off because of boarding (a player aboard, or the captain away from the helm).</summary>
	public bool HoldsControls { get; private set; }

	/// <summary>Can a player come in through the airlock right now?</summary>
	public bool CanBoard => Ship.IsValid() && !Ship.IsDead
		&& (IsDerelict || MineJob?.State == MineJob.States.Mining);

	/// <summary>Seconds since a player was aboard or within <see cref="WatchDistance"/>.</summary>
	public float SinceWatched => _sinceWatched;
	TimeSince _sinceWatched;

	/// <summary>Players standing inside this ship.</summary>
	public IEnumerable<PlayerCharacter> PlayersAboard()
	{
		var ship = Ship;
		return CharacterBase.All.OfType<PlayerCharacter>().Where( c => c.IsValid() && c.Ship == ship && !c.IsEva && c.Health > 0f );
	}

	protected override void OnStart()
	{
		_sinceWatched = 0f;
		if ( IsProxy ) return;
		Captain = GetComponentsInChildren<NpcCharacter>( true ).FirstOrDefault( c => c.IsCaptain );
		if ( !Captain.IsValid() && Ship.GetComponentInChildren<ShipInterior>() is ShipInterior interior )
			Captain = NpcCharacter.SpawnCaptain( interior );
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || !Ship.IsValid() || Ship.IsDead ) return;

		if ( Watched() ) _sinceWatched = 0f;

		if ( !IsDerelict && (!Captain.IsValid() || Captain.IsDead) ) MakeDerelict();
		if ( IsDerelict ) return;

		// The captain left the helm (or is about to: a player is aboard) -> hands off; back at the helm -> resume.
		bool hold = IsBoarded || Captain.State != NpcCharacter.CaptainState.AtHelm;
		if ( hold && !HoldsControls ) LetGo();
		else if ( !hold && HoldsControls ) Resume();
	}

	/// <summary>A player is aboard or near enough to see the ship.</summary>
	bool Watched()
	{
		if ( IsBoarded ) return true;
		var here = Ship.WorldPosition.WithZ( 0 );
		foreach ( var p in Scene.GetAllComponents<PlayerPilot>() )
		{
			var at = p.Character.IsValid() ? p.Character.WorldPosition : p.CurrentShip.IsValid() ? p.CurrentShip.WorldPosition : (Vector3?)null;
			if ( at is Vector3 a && a.WithZ( 0 ).Distance( here ) < WatchDistance ) return true;
		}
		return false;
	}

	void LetGo()
	{
		HoldsControls = true;
		if ( !Pilot.IsValid() ) return;
		Pilot.HoldFire();
		Pilot.Idle();
		Pilot.Enabled = false;   // nobody at the controls: the ship's cruise control brings it to rest
	}

	void Resume()
	{
		HoldsControls = false;
		if ( Pilot.IsValid() ) Pilot.Enabled = true;   // the MineJob picks up where it left off (same rock)
	}

	/// <summary>The captain is dead: AI off for good, the job stops (freeing its rock), the hold opens.</summary>
	void MakeDerelict()
	{
		IsDerelict = true;
		HoldsControls = true;
		if ( Pilot.IsValid() ) { Pilot.HoldFire(); Pilot.Idle(); Pilot.Enabled = false; }
		foreach ( var job in GetComponents<NpcJob>() ) job.Enabled = false;
	}

	/// <summary>Knocked out aboard: the captain heals and heads back to the helm straight away.</summary>
	public void CaptainStandDown()
	{
		if ( Captain.IsValid() && !Captain.IsDead ) Captain.StandDown();
	}
}
