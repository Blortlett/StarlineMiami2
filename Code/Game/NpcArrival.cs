namespace SpaceBox;

/// <summary>
/// Holds the scene's NPC ships back at the start of a game so the player can get going in peace.
/// The NPCs are hidden until <see cref="Delay"/> seconds after the local player first powers up
/// their ship (piloting it with fuel in the tank), then they warp in at a distance and behave as normal.
/// Put it on the Game Manager. Once they've arrived they stay (including after the player dies).
/// </summary>
[Title( "NPC Arrival" ), Category( "SpaceBox" ), Icon( "schedule" )]
public class NpcArrival : Component
{
	/// <summary>Seconds after the first power-up before the NPCs show up.</summary>
	[Property] public float Delay { get; set; } = 30f;

	/// <summary>How far from the player they appear (they then fly in on their own).</summary>
	[Property] public float ArrivalDistance { get; set; } = 9000f;

	/// <summary>Shown when they arrive. Empty = no message.</summary>
	[Property] public string ArrivalMessage { get; set; } = "Unknown ships incoming";

	public bool PoweredUp { get; private set; }
	public bool Arrived { get; private set; }
	public float ArrivesIn => PoweredUp && !Arrived ? System.MathF.Max( 0f, _arriveAt ) : -1f;

	readonly List<GameObject> _held = new();
	TimeUntil _arriveAt;

	protected override void OnStart()
	{
		if ( IsProxy ) return;
		foreach ( var ai in Scene.GetAllComponents<AIPilot>().ToList() )
		{
			_held.Add( ai.GameObject );
			ai.GameObject.Enabled = false;
		}
	}

	protected override void OnUpdate()
	{
		if ( IsProxy || Arrived ) return;

		if ( !PoweredUp )
		{
			// "Powered up" = the local player is at the helm and the ship is burning fuel.
			var ship = PlayerPilot.Local?.Ship;
			if ( ship.IsValid() && !ship.OutOfFuel && ship.GetComponent<ShipLoadout>() is { HasFuel: true } )
			{
				PoweredUp = true;
				_arriveAt = Delay;
			}
			return;
		}

		if ( _arriveAt > 0f ) return;
		Arrive();
	}

	/// <summary>Bring the NPCs in now (also used by tests).</summary>
	public void Arrive()
	{
		if ( Arrived ) return;
		Arrived = true;

		var centre = PlayerPilot.Local?.CurrentShip?.WorldPosition ?? WorldPosition;
		for ( int i = 0; i < _held.Count; i++ )
		{
			var go = _held[i];
			if ( !go.IsValid() ) continue;
			// Spread them around one side so they come in as a group.
			var dir = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward;
			go.WorldPosition = (centre + dir * ArrivalDistance).WithZ( 0 );
			go.WorldRotation = Rotation.LookAt( (centre - go.WorldPosition).WithZ( 0 ) );
			go.Enabled = true;
			// Hand the ship to its AI explicitly - don't rely on component start order after re-enabling.
			if ( go.Components.Get<AIPilot>( true ) is AIPilot ai && go.Components.Get<Ship>( true ) is Ship ship )
			{
				ai.Possess( ship );
				ship.RefreshWeapons(); // they were disabled when the ship first started, so collect their guns now
			}
		}

		if ( !string.IsNullOrEmpty( ArrivalMessage ) ) Toast.Warn( ArrivalMessage );
	}
}
