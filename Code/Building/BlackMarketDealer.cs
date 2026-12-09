using System;

namespace SpaceBox;

/// <summary>
/// What a black market dealer sells (<see cref="BlackMarketDealer"/>). One stock per dealer kind, split into categories
/// (the tabs in the shop panel). Prices are each item's <see cref="ItemDefinition.BuyPrice"/>, tuned on the .item.
/// Built on every call (cheap) so a hotload picks up changes - a static list would keep the old one.
/// </summary>
public static class BlackMarket
{
	public const string Weapons = "weapons";
	public const string Drugs = "drugs";

	public sealed record Category( string Name, List<ItemDefinition> Items );

	public sealed record Stock( string Kind, string Title, List<Category> Categories )
	{
		public bool Sells( ItemDefinition item ) => item is not null && item.BuyPrice > 0 && Categories.Any( c => c.Items.Contains( item ) );
	}

	/// <summary>The stock for a dealer kind (<see cref="Weapons"/> / <see cref="Drugs"/>), or null.</summary>
	public static Stock For( string kind ) => kind switch
	{
		Weapons => new Stock( Weapons, "Weapons Dealer", new()
		{
			new Category( "WEAPONS", new() { Items.RustyPistol, Items.RustyShotgun, Items.RustyRifle } ),
			new Category( "AMMO", new() { Items.SmallRounds, Items.Shells } ),
			new Category( "ARMOR", new()
			{
				Items.WarHelmet, Items.RacingHelmet, Items.TrooperHelmet,
				Items.ProtectiveCoat, Items.WinterCoat, Items.TacticalVest,
				Items.Trackpants, Items.CammoPants,
			} ),
		} ),
		Drugs => new Stock( Drugs, "Drug Dealer", new()
		{
			new Category( "DRUGS", new() { Items.AlienCloves, Items.SpaceRocks, Items.MoonJuice } ),
			new Category( "TOOLS", new() { Items.SecurityBypass } ),
			new Category( "CONSUMABLES", new() { Items.Bandage, Items.Burger } ),
		} ),
		_ => null,
	};
}

/// <summary>
/// An alley gang member who sells under the counter (one per alley block, see <see cref="CivilianSpawner"/>). E opens the
/// black market panel (PlayerHud draws it): category tabs, items on the left, the selected one's details on the right with
/// a Buy button. Buy only for now. Buying is a host request (<see cref="PlayerInventory.RequestBuyItem"/>).
///
/// Not networked itself: every machine adds it locally to an NPC whose synced <see cref="NpcCharacter.NetDealer"/> is set.
/// No trade while its crew is fighting, or once it's dead.
/// </summary>
[Title( "Black Market Dealer" ), Category( "SpaceBox/Building" ), Icon( "local_mall" )]
public class BlackMarketDealer : Interactable
{
	public BlackMarketDealer()
	{
		Prompt = "Black Market";
		Range = 130f;
	}

	NpcCharacter Npc => _npc.IsValid() ? _npc : _npc = GetComponent<NpcCharacter>();
	NpcCharacter _npc;

	/// <summary>What this dealer sells (from the NPC's synced kind).</summary>
	public BlackMarket.Stock Stock => BlackMarket.For( Npc?.NetDealer );

	/// <summary>Alive, calm and selling.</summary>
	public bool Open => Npc.IsValid() && Npc.Health > 0f && !Npc.NetCrewFighting && Stock is not null;

	public override bool CanInteract( PlayerCharacter character ) => Active && Open;

	/// <summary>Alive dealers on <paramref name="me"/>'s station, for the HUD's $ badge and the station map.</summary>
	public static IEnumerable<BlackMarketDealer> Marked( PlayerCharacter me ) =>
		All.OfType<BlackMarketDealer>().Where( d => d.IsValid() && d.Npc.IsValid() && d.Npc.Health > 0f && me.IsValid() && d.Ship == me.Ship );

	GameObject _ring;

	/// <summary>The yellow ring round the dealer's feet: a local, flat WorldPanel that follows it (<see cref="DealerRing"/>).</summary>
	protected override void OnStart()
	{
		_ring = new GameObject( true, "Dealer Ring" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved };
		_ring.WorldScale = 4f;
		var wp = _ring.AddComponent<Sandbox.WorldPanel>();
		wp.PanelSize = new Vector2( 420, 420 );
		wp.LookAtCamera = false;
		wp.HorizontalAlign = Sandbox.WorldPanel.HAlignment.Center;
		wp.VerticalAlign = Sandbox.WorldPanel.VAlignment.Center;
		wp.InteractionRange = 0;
		_ring.AddComponent<DealerRing>().Dealer = this;
	}

	protected override void OnDestroy()
	{
		_ring?.Destroy();
		_ring = null;
	}

	public override string Refusal( PlayerCharacter character ) => Npc.IsValid() && Npc.Health > 0f && Npc.NetCrewFighting ? "Not now" : null;

	public override string GetPrompt( PlayerCharacter character ) => character?.OpenDealer == this ? "Close" : "Black Market";

	public override void Interact( PlayerCharacter character )
	{
		bool open = character.OpenDealer != this;
		character.CloseMenus();
		if ( character.Player?.Inventory is PlayerInventory inv ) inv.IsOpen = false;
		character.OpenDealer = open ? this : null;
	}

	/// <summary>What one (or, with <paramref name="stack"/>, a whole stack: a drug's ounce) costs here.</summary>
	public static int Price( ItemDefinition item, bool stack ) => item is null ? 0 : stack ? item.StackBuyPrice : item.BuyPrice;

	/// <summary>How many a purchase hands over: 1, or a full stack.</summary>
	public static int Amount( ItemDefinition item, bool stack ) => stack ? Math.Max( 1, item?.MaxStack ?? 1 ) : 1;

	/// <summary>Why <paramref name="inv"/> can't buy <paramref name="item"/> (one, or a whole stack) here right now, or null
	/// if they can. The host checks the same when the request arrives.</summary>
	public string WhyNot( PlayerInventory inv, ItemDefinition item, bool stack = false )
	{
		if ( !inv.IsValid() || item is null || Stock?.Sells( item ) != true || Price( item, stack ) <= 0 ) return "Unavailable";
		if ( !Open ) return "Not now";
		if ( inv.Credits < Price( item, stack ) ) return "Not enough credits";
		if ( !inv.CanAdd( item, Amount( item, stack ) ) ) return "Inventory full";
		return null;
	}

	/// <summary>Host side: sell one <paramref name="item"/> (or a whole stack) to <paramref name="inv"/>.</summary>
	public bool Sell( PlayerInventory inv, ItemDefinition item, bool stack = false )
	{
		if ( WhyNot( inv, item, stack ) is string why ) { inv?.Notify( why, true ); return false; }
		int price = Price( item, stack );
		if ( !inv.TryAdd( item, Amount( item, stack ) ) ) return false;
		inv.AddCredits( -price );
		inv.Notify( item.IsDrug || stack ? $"Bought {item.UnitName( stack )} {item.DisplayName} for {price:N0} CR" : $"Bought {item.DisplayName} for {price:N0} CR" );
		if ( item == Items.SecurityBypass ) MailServer.Fire( inv.GetComponent<PlayerPilot>(), "bypass_bought" );
		return true;
	}
}
