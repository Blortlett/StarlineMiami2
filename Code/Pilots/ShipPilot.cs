namespace SpaceBox;

/// <summary>
/// Something that flies a <see cref="Ship"/>. A ship has at most one pilot; the pilot is asked for a
/// <see cref="ShipInput"/> every physics tick. Players and AI are just different pilots, so any ship
/// can be flown by either, and a player can hop between ships without the ship caring.
/// </summary>
public abstract class ShipPilot : Component
{
	/// <summary>The ship being flown. If left empty, a pilot sitting on a ship's GameObject will fly that ship.</summary>
	[Property] public Ship Ship { get; private set; }

	protected override void OnStart()
	{
		if ( Ship.IsValid() )
			Possess( Ship );
		else if ( GetComponent<Ship>() is Ship own )
			Possess( own );
	}

	protected override void OnDestroy()
	{
		Release();
	}

	public void Possess( Ship ship )
	{
		if ( Ship.IsValid() && Ship != ship && Ship.Pilot == this )
			Ship.Pilot = null;

		Ship = ship;

		if ( ship.IsValid() )
		{
			if ( ship.Pilot.IsValid() && ship.Pilot != this )
				ship.Pilot.Release();

			ship.Pilot = this;
		}

		OnPossessed( ship );
	}

	public void Release()
	{
		if ( Ship.IsValid() && Ship.Pilot == this )
			Ship.Pilot = null;

		Ship = null;
	}

	protected virtual void OnPossessed( Ship ship ) { }

	/// <summary>Multiplier on damage dealt by this pilot's weapons.</summary>
	public virtual float DamageScale => 1f;

	/// <summary>Called from the ship's fixed update (owner only). Return what you want to do this tick.</summary>
	public abstract ShipInput BuildInput( Ship ship );
}
