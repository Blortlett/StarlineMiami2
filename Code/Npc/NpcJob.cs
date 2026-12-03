namespace SpaceBox;

/// <summary>
/// One thing an NPC ship does (patrol, explore, mine...). A job reads the world and gives the ship's
/// <see cref="AIPilot"/> its orders; the pilot does the flying. Jobs run on the host only.
///
/// A job reports <see cref="IsDone"/> when its goal is met. That's the chaining hook: an
/// <see cref="NpcRoutine"/> on the same ship then starts the next job. Without a routine, a job is its
/// own routine and simply starts over when it's done.
/// </summary>
public abstract class NpcJob : Component
{
	public Ship Ship => GetComponent<Ship>();
	public AIPilot Pilot => GetComponent<AIPilot>();

	/// <summary>Set by the job when its goal is met.</summary>
	public bool IsDone { get; protected set; }

	/// <summary>True between <see cref="Begin"/> and <see cref="End"/>.</summary>
	public bool IsRunning { get; private set; }

	internal void StartJob()
	{
		IsDone = false;
		IsRunning = true;
		Begin();
	}

	internal void StopJob()
	{
		if ( !IsRunning ) return;
		IsRunning = false;
		End();
	}

	/// <summary>The job starts (or restarts).</summary>
	protected virtual void Begin() { }

	/// <summary>Every physics tick while this is the current job and the ship is alive.</summary>
	protected abstract void Tick();

	/// <summary>The job stops (done, or the routine moved on).</summary>
	protected virtual void End() { }

	internal void TickJob() => Tick();

	internal bool CanRun => Ship.IsValid() && !Ship.IsDead && Pilot.IsValid() && Pilot.Active;

	protected override void OnFixedUpdate()
	{
		// A routine drives its jobs itself.
		if ( IsProxy || GetComponent<NpcRoutine>() is not null ) return;
		if ( !CanRun ) return;

		if ( !IsRunning || IsDone )
		{
			StopJob();
			StartJob();
		}
		Tick();
	}

	protected override void OnDisabled() => StopJob();
}

/// <summary>
/// An NPC ship's ordered list of jobs. The current job runs until it reports done, then the next one
/// starts, looping back to the first. E.g. later: Mine (until full) → Travel (station) → Sell → repeat.
/// </summary>
[Title( "NPC Routine" ), Category( "SpaceBox/NPC" ), Icon( "playlist_play" )]
public class NpcRoutine : Component
{
	/// <summary>Jobs in order. Empty = every <see cref="NpcJob"/> on this object, in component order.</summary>
	[Property] public List<NpcJob> Jobs { get; set; } = new();

	public NpcJob Current { get; private set; }
	int _index = -1;

	IReadOnlyList<NpcJob> Ordered => Jobs is { Count: > 0 } ? Jobs : Components.GetAll<NpcJob>().ToList();

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		var jobs = Ordered;
		if ( jobs.Count == 0 ) return;

		if ( Current is null || !Current.IsValid() || Current.IsDone )
		{
			int next = (_index + 1) % jobs.Count;
			if ( !jobs[next].CanRun ) return;
			Current?.StopJob();
			_index = next;
			Current = jobs[next];
			Current.StartJob();
		}

		if ( Current.CanRun ) Current.TickJob();
	}
}
