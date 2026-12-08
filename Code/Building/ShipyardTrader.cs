using System;

namespace SpaceBox;

/// <summary>
/// The ship seller on a station. E opens the shipyard (PlayerHud draws it): ships for sale on the left, the selected one's
/// stats on the right with a Buy button. A bought ship is parked on a free pad at one of this station's docks and waits
/// for you (<see cref="ShipOrder"/>); your current ship is traded in for half its price, taken away once you board the new one.
///
/// Stock = the player's ship list (<see cref="PlayerPilot.ShipPrefabs"/>) that has a <see cref="Ship.Price"/>. Buying is a
/// host request (<see cref="PlayerPilot.RequestBuyShip"/>).
/// </summary>
[Title( "Shipyard Trader" ), Category( "SpaceBox/Building" ), Icon( "sailing" )]
public class ShipyardTrader : Interactable
{
	protected override void OnStart() => DressStaff( Outfits.ShipDealer );

	public ShipyardTrader()
	{
		Prompt = "Shipyard";
		Range = 150f;
	}

	public override string GetPrompt( PlayerCharacter character ) => character?.OpenShipyard == this ? "Close" : "Shipyard";

	public override void Interact( PlayerCharacter character )
	{
		character.OpenShipyard = character.OpenShipyard == this ? null : this;
		if ( character.OpenShipyard == this )
		{
			character.OpenTrader = null;
			character.OpenBench = null;
			character.OpenQuestBoard = null;
			character.OpenBlackjack = null;
			character.OpenDealer = null;
			if ( character.Player?.Inventory is PlayerInventory inv ) inv.IsOpen = false;
		}
	}

	/// <summary>The station this shipyard parks ships at.</summary>
	public Ship Station => Ship;

	/// <summary>One ship for sale: its index in the buyer's <see cref="PlayerPilot.ShipPrefabs"/> and the prefab's <see cref="Ship"/>
	/// (read-only: stats, name, price).</summary>
	public sealed record Listing( int Index, GameObject Prefab, Ship Ship )
	{
		public int Price => Ship.Price;
		public int Hardpoints => Prefab.GetComponentsInChildren<Hardpoint>( true ).Count();
		public int FuelCapacity => Prefab.GetComponentInChildren<ShipLoadout>( true )?.FuelCapacity ?? 0;
	}

	/// <summary>What's for sale to <paramref name="pilot"/>.</summary>
	public static IEnumerable<Listing> Stock( PlayerPilot pilot )
	{
		if ( !pilot.IsValid() ) yield break;
		for ( int i = 0; i < pilot.ShipPrefabs.Count; i++ )
		{
			var prefab = pilot.ShipPrefabs[i];
			if ( prefab.IsValid() && prefab.GetComponent<Ship>() is Ship s && s.Price > 0 ) yield return new Listing( i, prefab, s );
		}
	}

	/// <summary>The ship <paramref name="pilot"/>'s player owns now (claimed, alive), or null. Works on any machine: claims are synced.</summary>
	public static Ship OwnedShip( PlayerPilot pilot ) => pilot.IsValid()
		? pilot.Scene.GetAllComponents<Ship>().FirstOrDefault( s => !s.IsStatic && !s.IsDead && s.IsClaimedBy( pilot.Network.OwnerId ) )
		: null;

	/// <summary>Credits <paramref name="pilot"/> gets back for the ship they own now: half its price, or 0 without one. A free
	/// dock ship (<see cref="UnclaimedShip"/>) isn't theirs to sell: it's worth nothing and goes back up for grabs instead.</summary>
	public static int TradeInFor( PlayerPilot pilot ) =>
		OwnedShip( pilot ) is Ship s && !s.GetComponent<UnclaimedShip>().IsValid() ? s.TradeInValue : 0;

	/// <summary>Why <paramref name="pilot"/> can't buy <paramref name="listing"/> here right now, or null if they can. The host
	/// checks the same (and more) when the request arrives.</summary>
	public string WhyNot( PlayerPilot pilot, Listing listing )
	{
		if ( !pilot.IsValid() || listing is null ) return "Unavailable";
		if ( ShipOrder.All( Scene, pilot.Network.OwnerId ).FirstOrDefault() is ShipOrder o ) return $"Collect your {o.Ship.DisplayName} first";
		if ( OwnedShip( pilot )?.DisplayName == listing.Ship.DisplayName ) return "You already fly one";
		int cost = Math.Max( 0, listing.Price - TradeInFor( pilot ) );
		if ( (pilot.Inventory?.Credits ?? 0) < cost ) return "Not enough credits";
		if ( DockZone.FreePad( Station, WorldPosition ) is null ) return "No free pads";
		return null;
	}

	/// <summary>Ask the host to buy <paramref name="listing"/>.</summary>
	public void Buy( PlayerCharacter character, Listing listing )
	{
		if ( character?.Player is not PlayerPilot pilot || listing is null ) return;
		pilot.RequestBuyShip( GameObject, listing.Index );
	}
}
