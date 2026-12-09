using System;

namespace SpaceBox;

public enum JumpPhase { None, Spool, Align, Travel }

/// <summary>
/// The jump drive: a real, straight-line flight to another sector at huge speed (not a teleport).
///
/// The ship's owner flies it. Pick a sector (<see cref="StartJump"/>); the host checks and takes the fuel and remembers
/// the jump (<see cref="RequestJump"/>), so its speed checks let the ship through along that line. Then: spool up (the
/// ship comes to a stop), turn to face the arrival point, and travel - rotation locked, the body kinematic so nothing can
/// stop or hit it - accelerating to <see cref="JumpSpeed"/> (more for long trips: no trip takes much over
/// <see cref="JumpMaxTravelTime"/>), cruising and slowing down to arrive just inside the sector.
///
/// The destination sector starts loading as soon as the jump is approved (it's in <see cref="SectorStreamer"/>'s wanted
/// list for the jumping ship's owner and for the host), and sectors passed on the way aren't loaded.
/// Characters aboard stay parented to the ship, so nothing about them changes.
/// </summary>
public partial class Ship
{
	/// <summary>Cruise speed (units/s) of a jump. Long trips go faster: see <see cref="JumpMaxTravelTime"/>.</summary>
	public const float JumpSpeed = 50000f;

	/// <summary>Seconds of travel (after spooling and turning) the longest trip takes at most.</summary>
	public const float JumpMaxTravelTime = 18f;

	/// <summary>Seconds to reach cruise speed (and to slow down from it).</summary>
	public const float JumpRampTime = 2f;

	/// <summary>Seconds of spool-up before the ship turns.</summary>
	public const float JumpSpoolTime = 2.5f;

	/// <summary>Turn rate (degrees/s) while lining up.</summary>
	public const float JumpTurnRate = 120f;

	/// <summary>How far inside a sector (as a fraction of its radius, from the centre) a jump arrives.</summary>
	public const float JumpArrivalFraction = 0.5f;

	/// <summary>Where we are in a jump (synced from the owner: the HUD and star streaks of everyone aboard follow it).</summary>
	[Sync] public JumpPhase JumpPhase { get; set; }

	/// <summary>The destination sector's resource path, while jumping.</summary>
	[Sync] public string JumpTargetPath { get; set; }

	public bool IsJumping => JumpPhase != JumpPhase.None;

	/// <summary>Flown from code by the owner (a taxi's autopilot, <see cref="RaidTaxi"/>): no input, no physics, no collider;
	/// that code sets the transform, <see cref="NetVelocity"/> and <see cref="EngineOutput"/>.</summary>
	[Sync] public bool Autopiloted { get; set; }

	/// <summary>While <see cref="Autopiloted"/>: the turn rate being applied (drives the banking visuals).</summary>
	public void SetAutopilotYawRate( float degreesPerSecond ) => YawRate = degreesPerSecond;
	public SectorDefinition JumpTarget => string.IsNullOrEmpty( JumpTargetPath ) ? null : SectorStreamer.Sectors.FirstOrDefault( s => s.ResourcePath == JumpTargetPath );

	/// <summary>Where a jump from <paramref name="from"/> to <paramref name="sector"/> comes out: on the line to its
	/// centre, <see cref="JumpArrivalFraction"/> of its radius short of it.</summary>
	public static Vector3 JumpArrival( SectorDefinition sector, Vector3 from )
	{
		var to = sector.Position.WithZ( from.z );
		var dir = (to - from).WithZ( 0 );
		if ( dir.Length < 1f ) return to;
		return to - dir.Normal * sector.Radius * JumpArrivalFraction;
	}

	/// <summary>Fuel a jump of <paramref name="distance"/> units costs: ~10 to a neighbouring planet, ~35 across the
	/// system (a full tank is 50), never less than 3.</summary>
	public static int JumpFuelCost( float distance ) => Math.Max( 3, (int)MathF.Ceiling( distance / 40000f - 7.5f ) );

	/// <summary>Cruise speed for a trip of <paramref name="distance"/>.</summary>
	public static float JumpCruiseSpeed( float distance ) => MathF.Max( JumpSpeed, distance / JumpMaxTravelTime );

	/// <summary>Seconds of travel for a trip of <paramref name="distance"/> (ramp up, cruise, ramp down).</summary>
	public static float JumpTravelTime( float distance )
	{
		float v = JumpCruiseSpeed( distance ), a = v / JumpRampTime;
		float ramps = v * v / a;   // both ramps together
		return distance >= ramps ? 2f * JumpRampTime + (distance - ramps) / v : 2f * MathF.Sqrt( distance / a );
	}

	/// <summary>Distance covered <paramref name="t"/> seconds into a trip of <paramref name="distance"/>, and the speed then.</summary>
	static (float s, float v) JumpProfile( float distance, float t )
	{
		float vMax = JumpCruiseSpeed( distance ), a = vMax / JumpRampTime;
		float peak = MathF.Min( vMax, MathF.Sqrt( distance * a ) );   // short trips never reach cruise speed
		float ramp = peak / a, rampDist = 0.5f * a * ramp * ramp;
		float cruise = (distance - 2f * rampDist) / peak;
		if ( t <= ramp ) return (0.5f * a * t * t, a * t);
		if ( t <= ramp + cruise ) return (rampDist + peak * (t - ramp), peak);
		float d = MathF.Min( t - ramp - cruise, ramp );
		return (MathF.Min( distance, rampDist + peak * cruise + peak * d - 0.5f * a * d * d ), MathF.Max( 0f, peak - a * d ));
	}

	/// <summary>Why this ship can't jump to <paramref name="sector"/> now (null = it can).</summary>
	public string JumpBlocked( SectorDefinition sector )
	{
		if ( sector is null ) return "no destination";
		if ( IsStatic || IsDead ) return "can't jump";
		if ( IsJumping ) return "already jumping";
		if ( sector.Contains( WorldPosition ) ) return $"already in {sector.DisplayName}";
		var loadout = GetComponent<ShipLoadout>();
		int cost = JumpFuelCost( WorldPosition.Distance( JumpArrival( sector, WorldPosition ) ) );
		if ( loadout is not null && !loadout.InfiniteFuel && loadout.FuelCount < cost ) return $"needs {cost} fuel (have {loadout.FuelCount})";
		return null;
	}

	/// <summary>Owner: jump to <paramref name="sector"/>. Asks the host first (it takes the fuel). Returns why not, or null.</summary>
	public string StartJump( SectorDefinition sector )
	{
		if ( IsProxy ) return "not your ship";
		var why = JumpBlocked( sector );
		if ( why is not null ) return why;
		if ( Networking.IsActive && !Networking.IsHost ) RequestJump( sector.ResourcePath );
		else if ( HostApproveJump( sector ) ) BeginJump( sector.ResourcePath );
		else return "not approved";
		return null;
	}

	/// <summary>Owner: stop a jump that's still spooling or turning. The fuel is spent.</summary>
	public void CancelJump()
	{
		if ( IsProxy || JumpPhase is JumpPhase.None or JumpPhase.Travel ) return;
		EndJump();
	}

	[Rpc.Host]
	void RequestJump( string sectorPath )
	{
		if ( Rpc.Caller is null || Rpc.Caller.Id != Network.OwnerId ) return;
		var sector = SectorStreamer.Sectors.FirstOrDefault( s => s.ResourcePath == sectorPath );
		if ( HostApproveJump( sector ) ) JumpApproved( sectorPath );
		else JumpRefused( JumpBlocked( sector ) ?? "refused" );
	}

	[Rpc.Owner]
	void JumpApproved( string sectorPath ) => BeginJump( sectorPath );

	[Rpc.Owner]
	void JumpRefused( string why ) => Toast.Warn( $"Jump: {why}" );

	// ───────────────────────────── Host: the jump it knows about ─────────────────────────────

	Vector3 _hostJumpFrom;
	SectorDefinition _hostJumpTo;
	RealTimeUntil _hostJumpUntil;

	/// <summary>Host: the ship is on a jump the host approved (its speed and fuel checks stand aside, along the line).</summary>
	internal bool HostJumpActive => _hostJumpTo is not null && _hostJumpUntil > 0f;

	/// <summary>Host: the sector this ship is jumping to (the streamer keeps it loaded), or null.</summary>
	internal SectorDefinition HostJumpTarget => HostJumpActive ? _hostJumpTo : null;

	/// <summary>Host: check and take the fuel, remember the jump.</summary>
	bool HostApproveJump( SectorDefinition sector )
	{
		if ( JumpBlocked( sector ) is not null ) return false;
		var arrival = JumpArrival( sector, WorldPosition );
		float distance = WorldPosition.Distance( arrival );
		var loadout = GetComponent<ShipLoadout>();
		if ( loadout is not null && !loadout.InfiniteFuel ) loadout.FuelCount -= JumpFuelCost( distance );
		_hostJumpFrom = WorldPosition;
		_hostJumpTo = sector;
		// Spooling, turning (at most half a turn), travel, and slack for lag.
		_hostJumpUntil = JumpSpoolTime + 180f / JumpTurnRate + JumpTravelTime( distance ) + 10f;
		return true;
	}

	/// <summary>Host: is the ship where an approved jump could have put it - near the line from where it started to where
	/// it arrives? (The line is measured from the start: the owner works it out from where it stopped, close by.)</summary>
	bool HostJumpAllows()
	{
		if ( !HostJumpActive ) return false;
		var to = JumpArrival( _hostJumpTo, _hostJumpFrom );
		var p = WorldPosition.WithZ( 0 );
		var a = _hostJumpFrom.WithZ( 0 );
		var ab = to.WithZ( 0 ) - a;
		float t = ab.LengthSquared < 1f ? 0f : Math.Clamp( (p - a).Dot( ab ) / ab.LengthSquared, 0f, 1f );
		return p.Distance( a + ab * t ) < 6000f;
	}

	[Rpc.Host]
	void JumpFinished( bool travelled )
	{
		if ( Rpc.Caller is null || Rpc.Caller.Id != Network.OwnerId ) return;
		HostJumpEnded( travelled );
	}

	/// <summary>Host: the jump is over. If it arrived, every player aboard their own ship gets the "ship_jump" story event
	/// (mail chains: "travel to another planet").</summary>
	void HostJumpEnded( bool travelled )
	{
		bool arrived = travelled && _hostJumpTo is not null;
		_hostJumpTo = null;
		_motion?.Reset();
		if ( !arrived ) return;
		foreach ( var ch in Scene.GetAllComponents<PlayerCharacter>().ToList() )
			if ( ch.IsValid() && !ch.IsEva && ch.Ship == this && ch.Player is PlayerPilot p && IsClaimedBy( p.Network.OwnerId ) )
				MailServer.Fire( p, "ship_jump" );
	}

	// ───────────────────────────── Owner: flying the jump ─────────────────────────────

	Vector3 _jumpFrom, _jumpDir;
	float _jumpLength;
	TimeSince _jumpPhaseTime;

	void BeginJump( string sectorPath )
	{
		JumpTargetPath = sectorPath;
		JumpPhase = JumpPhase.Spool;
		_jumpPhaseTime = 0;
		var streamer = SectorStreamer.Of( Scene );
		if ( streamer is not null ) streamer.Destination = JumpTarget;   // start building it now
	}

	void EndJump()
	{
		bool travelled = JumpPhase == JumpPhase.Travel;
		JumpPhase = JumpPhase.None;
		JumpTargetPath = null;
		Body.MotionEnabled = true;
		if ( travelled ) SetMotion( _jumpDir * MaxSpeed * 0.5f, 0f );
		var streamer = SectorStreamer.Of( Scene );
		if ( streamer is not null ) streamer.Destination = null;
		if ( Networking.IsActive && !Networking.IsHost ) JumpFinished( travelled );
		else HostJumpEnded( travelled );
	}

	/// <summary>Owner, every fixed tick while jumping (instead of the pilot's input).</summary>
	void JumpFixedUpdate( float dt )
	{
		var target = JumpTarget;
		if ( target is null ) { EndJump(); return; }

		switch ( JumpPhase )
		{
			case JumpPhase.Spool:
				Body.Velocity = Body.Velocity.WithZ( 0 ) * MathF.Max( 0f, 1f - 2f * dt );
				Body.AngularVelocity = Vector3.Zero;
				YawRate = 0f;
				if ( _jumpPhaseTime >= JumpSpoolTime ) { JumpPhase = JumpPhase.Align; _jumpPhaseTime = 0; }
				break;

			case JumpPhase.Align:
			{
				Body.Velocity = Body.Velocity.WithZ( 0 ) * MathF.Max( 0f, 1f - 4f * dt );
				Body.AngularVelocity = Vector3.Zero;
				var dir = (JumpArrival( target, WorldPosition ) - WorldPosition).WithZ( 0 );
				float want = Rotation.LookAt( dir.Normal ).Yaw();
				float yaw = WorldRotation.Yaw();
				float delta = Angles.NormalizeAngle( want - yaw );
				float step = Math.Clamp( delta, -JumpTurnRate * dt, JumpTurnRate * dt );
				WorldRotation = Rotation.FromYaw( yaw + step );
				YawRate = step / dt;
				if ( MathF.Abs( delta ) < 0.5f )
				{
					WorldRotation = Rotation.FromYaw( want );
					YawRate = 0f;
					_jumpFrom = WorldPosition;
					var to = JumpArrival( target, _jumpFrom );
					_jumpLength = _jumpFrom.Distance( to );
					_jumpDir = (to - _jumpFrom).Normal;
					Body.Velocity = Vector3.Zero;
					Body.MotionEnabled = false;   // kinematic: nothing stops it, it pushes through
					JumpPhase = JumpPhase.Travel;
					_jumpPhaseTime = 0;
				}
				break;
			}

			case JumpPhase.Travel:
			{
				var (s, v) = JumpProfile( _jumpLength, _jumpPhaseTime );
				WorldPosition = _jumpFrom + _jumpDir * s;
				NetVelocity = _jumpDir * v;
				if ( s >= _jumpLength - 1f ) EndJump();
				break;
			}
		}
	}
}
