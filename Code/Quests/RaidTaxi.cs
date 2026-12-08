using System;

namespace SpaceBox;

public enum TaxiState { Waiting, Outbound, AtTarget, Returning, Home }

/// <summary>
/// The ride for the pirate station raid (<see cref="QuestKind.PirateRaid"/>): a ship the host spawns on a free dock pad
/// of the station the job was taken at, with a pilot NPC standing at its helm (<see cref="NpcCharacter.IsTaxiDriver"/>,
/// can't be hurt). Anyone may walk aboard while it's parked (<see cref="Airlock.CanEnterFromOutside"/>); only the player
/// who took the job (<see cref="Hirer"/>) can tell the pilot where to go (Assets/dialogue/taxi.convo).
///
/// | State     | |
/// |-----------|-|
/// | Waiting   | Parked at the home station. "Take me to the pirate station" → Outbound. |
/// | Outbound  | Undocks (straight out of the bay), jumps to the pirate station's sector (<see cref="Ship.StartJump"/>), flies to a free bay and backs onto its pad → AtTarget. |
/// | AtTarget  | Parked in the pirate station's bay, waiting. "Take me home" → Returning. Leaving with the job done pays out (<see cref="QuestLog.RaidLeft"/>). |
/// | Returning | The same trip back, to a free pad of the home station → Home. |
/// | Home      | Parked; leaves (despawns) once nobody is aboard. |
///
/// The flying is scripted (<see cref="Ship.Autopiloted"/>: kinematic, no collider) except the jump itself, which is the
/// ship's own jump drive with infinite fuel. Everyone aboard rides along: they're parented to the ship. Host-run.
/// </summary>
[Title( "Raid Taxi" ), Category( "SpaceBox/Quests" ), Icon( "local_taxi" )]
public class RaidTaxi : Component
{
	/// <summary>What the taxi pilot says (<see cref="Dialogue.PickConversation"/>).</summary>
	public const string ConversationPath = "dialogue/taxi.convo";

	/// <summary>The ship prefab used (by name, from the player's <see cref="PlayerPilot.ShipPrefabs"/>): the biggest walkable
	/// ship, which still fits a pirate bay.</summary>
	public const string PrefabName = "bomber";

	/// <summary>Connection id of the player who took the job.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Hirer { get; set; }
	[Sync( SyncFlags.FromHost )] public TaxiState State { get; set; }
	/// <summary>The job's kills are done: leaving the station now pays out.</summary>
	[Sync( SyncFlags.FromHost )] public bool Cleared { get; set; }
	/// <summary>The pilot NPC's object.</summary>
	[Sync( SyncFlags.FromHost )] public GameObject DriverObject { get; set; }
	/// <summary>Where it's parked now, e.g. "Dock 2" / "Bay 1" (empty while flying).</summary>
	[Sync( SyncFlags.FromHost )] public string Where { get; set; }

	public Ship Ship => GetComponent<Ship>();
	public NpcCharacter Driver => DriverObject?.GetComponent<NpcCharacter>();

	/// <summary>Standing still on a pad (people can get on and off).</summary>
	public bool IsParked => State is TaxiState.Waiting or TaxiState.AtTarget or TaxiState.Home;

	public static bool IsTaxi( Ship ship ) => ship.IsValid() && ship.GetComponent<RaidTaxi>().IsValid();

	/// <summary>The taxi a pilot NPC flies, or null.</summary>
	public static RaidTaxi Of( NpcCharacter npc ) => npc.IsValid() && npc.IsTaxiDriver ? npc.Ship?.GetComponent<RaidTaxi>() : null;

	bool IsHirer( PlayerCharacter p ) => p.IsValid() && p.Network.OwnerId == Hirer;
	bool Aboard( PlayerCharacter p ) => p.IsValid() && !p.IsEva && p.Ship == Ship;

	/// <summary>May <paramref name="p"/> send the taxi to the pirate station now?</summary>
	public bool CanDepart( PlayerCharacter p ) => State == TaxiState.Waiting && !Released && IsHirer( p ) && Aboard( p );

	/// <summary>May <paramref name="p"/> send the taxi home now (job done or not: leaving early fails it)?</summary>
	public bool CanReturn( PlayerCharacter p ) => State == TaxiState.AtTarget && IsHirer( p ) && Aboard( p );

	// ───────────────────────────── Host state ─────────────────────────────

	/// <summary>Host: the quest log of the player who hired it (told when it leaves the station).</summary>
	public QuestLog Quest { get; set; }

	/// <summary>Host: the pirate station (while it's loaded).</summary>
	public Ship TargetStation { get; private set; }

	/// <summary>The job is over (abandoned or paid): go home if needed, then leave once empty.</summary>
	[Sync( SyncFlags.FromHost )] public bool Released { get; private set; }

	Guid _homeStationId;
	SectorDefinition _homeSector;
	Vector3 _homePad;

	// ───────────────────────────── Spawning ─────────────────────────────

	/// <summary>Host: park a taxi on the free pad of <paramref name="station"/> nearest <paramref name="near"/>, its pilot at
	/// the helm. Null if every pad is taken (or the prefab is missing).</summary>
	public static RaidTaxi Spawn( Ship station, Vector3 near, IReadOnlyList<GameObject> prefabs, Guid hirer )
	{
		var prefab = prefabs?.FirstOrDefault( p => p.IsValid() && p.Name.Equals( PrefabName, StringComparison.OrdinalIgnoreCase ) )
			?? prefabs?.Where( p => p.IsValid() ).LastOrDefault();
		if ( !station.IsValid() || prefab is null ) return null;
		if ( DockZone.FreePad( station, near ) is not { } free ) return null;
		var (dock, pad) = free;

		var go = prefab.Clone( pad.WithZ( station.WorldPosition.z ), Rotation.FromYaw( dock.WorldRotation.Yaw() ) );
		go.Name = $"Raid Taxi ({dock.DisplayName})";
		var ship = go.GetComponent<Ship>();
		if ( !ship.IsValid() || !go.GetComponentInChildren<ShipInterior>().IsValid() ) { go.Destroy(); return null; }
		ship.RespawnAfterDeath = false;
		ship.MaxHull = 1_000_000f;   // nobody's shooting the ride home down
		ship.MaxShield = 0f;
		if ( go.GetComponent<ShipLoadout>() is ShipLoadout loadout ) loadout.InfiniteFuel = true;

		var taxi = go.Components.Create<RaidTaxi>();
		taxi.Hirer = hirer;
		taxi.State = TaxiState.Waiting;
		taxi.Where = dock.DisplayName;
		taxi._homeStationId = station.GameObject.Id;
		taxi._homeSector = SectorStreamer.Sectors.FirstOrDefault( s => s.Contains( station.WorldPosition ) );
		taxi._homePad = pad;

		if ( Networking.IsActive )
		{
			go.Components.GetOrCreate<SectorVisibility>();
			go.NetworkSpawn();
			go.Network.SetOwnerTransfer( OwnerTransfer.Fixed );
		}
		taxi.SpawnDriver();
		return taxi;
	}

	void SpawnDriver()
	{
		var interior = GameObject.GetComponentInChildren<ShipInterior>();
		if ( !interior.IsValid() ) return;
		var helm = GameObject.GetComponentInChildren<Helm>( true );
		var marker = helm?.StandPoint ?? interior.SpawnPoint;
		var at = marker.IsValid() ? interior.ToShipLocal( marker ).Position : Vector3.Zero;
		var npc = NpcCharacter.Spawn( interior, at );
		npc.GameObject.Name = "Taxi Pilot";
		npc.IsTaxiDriver = true;
		npc.Weapon = null;
		npc.Wear( Outfits.Spacer, Random.Shared.Next() );
		if ( marker.IsValid() ) npc.LocalRotation = Rotation.FromYaw( interior.ToShipLocal( marker ).Rotation.Yaw() + 180f );   // back to the helm, facing the cabin
		DriverObject = npc.GameObject;
	}

	// ───────────────────────────── Orders (host) ─────────────────────────────

	/// <summary>Host: the hirer told the pilot to go (the "taxi" dialogue action).</summary>
	public void HostGo( PlayerCharacter p )
	{
		if ( !Net.IsAuthority ) return;
		if ( CanDepart( p ) ) Depart( TaxiState.Outbound );
		else if ( CanReturn( p ) ) Depart( TaxiState.Returning );
	}

	/// <summary>Host: the job is over (abandoned, or the hirer left). Empty: gone at once. Else it takes whoever's aboard
	/// home (straight away if it's sitting at the pirate station) and leaves once they're off.</summary>
	public void Release()
	{
		if ( !Net.IsAuthority || Released ) return;
		Released = true;
		Quest = null;
		if ( !AnyoneAboard ) { GameObject.Destroy(); return; }
		if ( State == TaxiState.AtTarget ) Depart( TaxiState.Returning );
		else if ( State == TaxiState.Waiting ) State = TaxiState.Home;
	}

	bool AnyoneAboard => Scene.GetAllComponents<PlayerCharacter>().Any( Aboard );

	void Depart( TaxiState to )
	{
		bool leavingTarget = State == TaxiState.AtTarget && to == TaxiState.Returning;
		State = to;
		Where = null;
		_legs.Clear();
		var ship = Ship;
		var dock = DockZone.Find( Scene, ship.WorldPosition );
		// Straight out of the bay (parked nose out), well clear of the station.
		var outward = dock.IsValid() ? dock.WorldRotation.Forward.WithZ( 0 ).Normal : ship.Forward;
		float clear = dock.IsValid() ? dock.Size.x + 2500f : 2500f;
		_legs.Enqueue( Leg.Move( ship.WorldPosition + outward * clear, 1400f ) );
		_legs.Enqueue( Leg.Jump() );
		_legs.Enqueue( Leg.Dock() );
		StartLeg();
		if ( leavingTarget ) Quest?.RaidLeft( this );   // pays out (or fails the job); may Release us
	}

	// ───────────────────────────── Flying (host) ─────────────────────────────

	enum LegKind { Move, Turn, Jump, Dock }

	sealed class Leg
	{
		public LegKind Kind;
		public Vector3 To;
		public float Yaw, Speed;
		public static Leg Move( Vector3 to, float speed ) => new() { Kind = LegKind.Move, To = to, Speed = speed };
		public static Leg Turn( float yaw ) => new() { Kind = LegKind.Turn, Yaw = yaw };
		public static Leg Jump() => new() { Kind = LegKind.Jump };
		public static Leg Dock() => new() { Kind = LegKind.Dock };
	}

	readonly Queue<Leg> _legs = new();
	Leg _leg;
	Vector3 _from;
	float _fromYaw, _duration;
	TimeSince _legTime;
	bool _jumpStarted;
	TimeSince _sinceRetry;

	/// <summary>Where the trip in progress goes.</summary>
	SectorDefinition Destination => State == TaxiState.Outbound ? PirateSector : _homeSector;

	static SectorDefinition _pirateSector;

	/// <summary>The sector with the pirate station in it.</summary>
	public static SectorDefinition PirateSector => _pirateSector ??=
		SectorStreamer.Sectors.FirstOrDefault( s => SiteSpawn.Content( s.Prefab )?.ToJsonString().Contains( "pirate_station" ) == true )
		?? SectorStreamer.Sectors.FirstOrDefault( s => s.DisplayName == "Blight" );

	void StartLeg()
	{
		_leg = _legs.Count > 0 ? _legs.Dequeue() : null;
		_from = WorldPosition;
		_fromYaw = WorldRotation.Yaw();
		_legTime = 0;
		_jumpStarted = false;
		var ship = Ship;
		if ( _leg is null ) { Park(); return; }
		switch ( _leg.Kind )
		{
			case LegKind.Move:
				_duration = MathF.Max( 2f, _from.Distance( _leg.To ) / _leg.Speed );
				ship.Autopiloted = true;
				if ( ship.Body.IsValid() ) ship.Body.MotionEnabled = false;
				break;
			case LegKind.Turn:
				_duration = MathF.Max( 1f, MathF.Abs( Angles.NormalizeAngle( _leg.Yaw - _fromYaw ) ) / 60f );
				ship.Autopiloted = true;
				if ( ship.Body.IsValid() ) ship.Body.MotionEnabled = false;
				break;
			default:
				ship.Autopiloted = false;
				if ( ship.Body.IsValid() ) { ship.Body.MotionEnabled = true; ship.SetMotion( Vector3.Zero, 0f ); }
				break;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Net.IsAuthority || _leg is null ) return;
		var ship = Ship;
		if ( !ship.IsValid() ) return;
		float t = _duration > 0f ? Math.Clamp( _legTime / _duration, 0f, 1f ) : 1f;
		float e = t * t * (3f - 2f * t);   // ease in and out
		switch ( _leg.Kind )
		{
			case LegKind.Move:
			{
				var prev = WorldPosition;
				WorldPosition = Vector3.Lerp( _from, _leg.To, e );
				ship.NetVelocity = (WorldPosition - prev) / MathF.Max( Time.Delta, 0.001f );
				ship.EngineOutput = 0.4f + 0.8f * (1f - MathF.Abs( 2f * t - 1f ));
				ship.SetAutopilotYawRate( 0f );
				if ( t >= 1f ) StartLeg();
				break;
			}
			case LegKind.Turn:
			{
				float delta = Angles.NormalizeAngle( _leg.Yaw - _fromYaw );
				float before = WorldRotation.Yaw();
				WorldRotation = Rotation.FromYaw( _fromYaw + delta * e );
				ship.SetAutopilotYawRate( Angles.NormalizeAngle( WorldRotation.Yaw() - before ) / MathF.Max( Time.Delta, 0.001f ) );
				ship.NetVelocity = Vector3.Zero;
				ship.EngineOutput = 0.25f;
				if ( t >= 1f ) StartLeg();
				break;
			}
			case LegKind.Jump:
				FlyJump( ship );
				break;
			case LegKind.Dock:
				FindPad();
				break;
		}
	}

	void FlyJump( Ship ship )
	{
		var sector = Destination;
		if ( sector is null || sector.Contains( WorldPosition ) ) { if ( !ship.IsJumping ) StartLeg(); return; }   // already there
		if ( !_jumpStarted )
		{
			var why = ship.StartJump( sector );
			if ( why is null ) _jumpStarted = true;
			else if ( _sinceRetry > 3f ) { _sinceRetry = 0; Log.Warning( $"Raid taxi: can't jump to {sector.DisplayName}: {why}" ); }
			return;
		}
		if ( !ship.IsJumping ) StartLeg();
	}

	/// <summary>Arrived in the destination's sector: once its station is built, line up on a free pad's bay and back in.</summary>
	void FindPad()
	{
		var streamer = SectorStreamer.Of( Scene );
		var sector = Destination;
		var station = State == TaxiState.Outbound ? FindPirateStation() : Scene.Directory.FindByGuid( _homeStationId )?.GetComponent<Ship>();
		if ( !station.IsValid() )
		{
			if ( streamer is not null && sector is not null ) streamer.Destination ??= sector;   // keep it loading with nobody aboard
			return;
		}
		if ( streamer is not null && streamer.Destination == sector ) streamer.Destination = null;

		if ( State == TaxiState.Outbound )
		{
			TargetStation = station;
			station.GetComponentInChildren<PirateStationSpawner>()?.EnsurePirates( QuestLog.RaidKillTarget + 4 );
		}

		var near = State == TaxiState.Returning ? _homePad : WorldPosition;
		if ( DockZone.FreePad( station, near ) is not { } free )
		{
			if ( _sinceRetry > 5f ) { _sinceRetry = 0; Log.Info( "Raid taxi: every pad is taken, holding" ); }
			return;
		}
		var (dock, pad) = free;
		pad = pad.WithZ( station.WorldPosition.z );
		var outward = dock.WorldRotation.Forward.WithZ( 0 ).Normal;
		var lineUp = pad + outward * (dock.Size.x + 2500f);
		var toLineUp = (lineUp - WorldPosition).WithZ( 0 );
		float far = toLineUp.Length;
		if ( far > 50f ) _legs.Enqueue( Leg.Turn( Rotation.LookAt( toLineUp.Normal ).Yaw() ) );
		if ( far > 50f ) _legs.Enqueue( Leg.Move( lineUp, MathF.Max( 2500f, far / 8f ) ) );
		_legs.Enqueue( Leg.Turn( dock.WorldRotation.Yaw() ) );   // nose out
		_legs.Enqueue( Leg.Move( pad, 900f ) );                   // and back in
		_parkDock = dock.DisplayName;
		StartLeg();
	}

	string _parkDock;

	Ship FindPirateStation()
	{
		var sector = PirateSector;
		return Scene.GetAllComponents<PirateStationSpawner>()
			.Select( s => s.GetComponentInParent<Ship>() )
			.FirstOrDefault( s => s.IsValid() && (sector is null || sector.Contains( s.WorldPosition )) );
	}

	void Park()
	{
		var ship = Ship;
		ship.Autopiloted = false;
		if ( ship.Body.IsValid() ) { ship.Body.MotionEnabled = true; ship.SetMotion( Vector3.Zero, 0f ); }
		ship.NetVelocity = Vector3.Zero;
		ship.EngineOutput = 0f;
		Where = _parkDock;
		if ( State == TaxiState.Outbound ) State = TaxiState.AtTarget;
		else if ( State == TaxiState.Returning ) State = TaxiState.Home;
		if ( State == TaxiState.AtTarget && Released ) Depart( TaxiState.Returning );   // abandoned on the way: straight back
		_sinceEmpty = 0;
	}

	// ───────────────────────────── Every frame ─────────────────────────────

	TimeSince _sinceEmpty;
	bool _setClientDestination;

	protected override void OnUpdate()
	{
		// A passenger's machine: start loading where we're jumping to (the host does that for its own ship).
		if ( !Net.IsAuthority )
		{
			var streamer = SectorStreamer.Of( Scene );
			var me = PlayerCharacter.Local;
			bool riding = me.IsValid() && me.Ship == Ship && Ship.IsJumping;
			if ( streamer is not null && riding ) { streamer.Destination = Ship.JumpTarget; _setClientDestination = true; }
			else if ( streamer is not null && _setClientDestination ) { streamer.Destination = null; _setClientDestination = false; }
			return;
		}

		// Back home with the job over: leave once everyone's off.
		if ( State == TaxiState.Home && (Released || Quest is null) )
		{
			if ( AnyoneAboard ) _sinceEmpty = 0;
			else if ( _sinceEmpty > 4f ) GameObject.Destroy();
		}

		// The hirer left the game (their quest log went with them).
		if ( !Released && Quest is not null && !Quest.IsValid() ) Release();
	}
}
