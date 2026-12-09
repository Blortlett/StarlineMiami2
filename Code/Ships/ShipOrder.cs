using System;

namespace SpaceBox;

/// <summary>
/// A ship bought at a <see cref="ShipyardTrader"/>, parked on a dock pad and waiting for its buyer. Only the buyer may walk
/// aboard (<see cref="Airlock"/>); the moment they're aboard, the host hands it over (<see cref="Deliver"/>): it's claimed
/// for them and becomes their home ship, and the ship they traded in (if any) is taken away. The buyer's quest log shows a
/// "board your new ship" quest for every order of theirs (<see cref="QuestLog"/>).
///
/// Made and run by the host (<see cref="PlayerPilot.RequestBuyShip"/>); its synced state tells everyone else who it's for.
/// </summary>
[Title( "Ship Order" ), Category( "SpaceBox" ), Icon( "receipt_long" )]
public class ShipOrder : Component
{
	/// <summary>Connection id of the player who bought it.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Buyer { get; set; }

	/// <summary>The ship they traded in (removed on delivery), or null.</summary>
	[Sync( SyncFlags.FromHost )] public GameObject TradeIn { get; set; }

	/// <summary>Where it's parked, e.g. "Dock 2".</summary>
	[Sync( SyncFlags.FromHost )] public string Where { get; set; }

	/// <summary>The station it was bought at.</summary>
	[Sync( SyncFlags.FromHost )] public string StationName { get; set; }

	/// <summary>Handed over: the buyer has boarded it and it's theirs. The order stays on the ship but no longer counts.</summary>
	[Sync( SyncFlags.FromHost )] public bool Delivered { get; set; }

	/// <summary>Still waiting for its buyer.</summary>
	public bool Pending => !Delivered && Ship.IsValid() && !Ship.IsDead;

	public Ship Ship => GetComponent<Ship>();

	/// <summary>Is this order for connection <paramref name="id"/> (offline: always yours)?</summary>
	public bool IsFor( Guid id ) => Buyer == id;

	/// <summary>The order waiting for <paramref name="character"/>'s player on <paramref name="ship"/>, or null.</summary>
	public static ShipOrder For( Ship ship, PlayerCharacter character ) =>
		ship.IsValid() && character.IsValid() && ship.GetComponent<ShipOrder>() is ShipOrder o && o.Pending && o.IsFor( character.Network.OwnerId ) ? o : null;

	/// <summary>Every order still waiting for connection <paramref name="id"/>.</summary>
	public static IEnumerable<ShipOrder> All( Scene scene, Guid id ) =>
		scene.GetAllComponents<ShipOrder>().Where( o => o.IsValid() && o.Pending && o.IsFor( id ) );

	TimeSince _buyerMissing;

	protected override void OnUpdate()
	{
		if ( !Net.IsAuthority || !Pending ) return;

		// The buyer left the game: nobody can collect it, so it goes away (they already paid; there's no refund).
		if ( Networking.IsActive && !Connection.All.Any( c => c.Id == Buyer ) )
		{
			if ( _buyerMissing > 5f ) GameObject.Destroy();
			return;
		}
		_buyerMissing = 0;

		var ch = Net.CharacterOf( Scene, Buyer );
		if ( ch.IsValid() && !ch.IsEva && ch.Ship == Ship ) Deliver();
	}

	/// <summary>Host: the buyer is aboard. Claim the ship for them, free every other ship they had, and tell their
	/// pilot it's their home ship now.</summary>
	void Deliver()
	{
		var ship = Ship;
		var tradeIn = TradeIn?.GetComponent<Ship>();
		foreach ( var other in Scene.GetAllComponents<Ship>().Where( s => s != ship && s.IsClaimedBy( Buyer ) ).ToList() )
		{
			other.IsClaimed = false;
			other.ClaimedBy = default;
		}
		ship.IsClaimed = true;
		ship.ClaimedBy = Buyer;

		var pilot = Scene.GetAllComponents<PlayerPilot>().FirstOrDefault( p => p.Network.OwnerId == Buyer );
		pilot?.ShipDelivered( ship.GameObject, tradeIn?.GameObject );
		// Whoever owns the traded-in ship removes it: the buyer if they ever flew it (ShipDelivered), else the host here.
		if ( tradeIn.IsValid() && !tradeIn.IsProxy ) tradeIn.GameObject.Destroy();

		Delivered = true;
		MailServer.Fire( pilot, "ship_boarded" );
	}
}
