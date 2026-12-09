namespace SpaceBox;

public enum ItemKind
{
	Resource,
	Ammo,
	Tool,
	/// <summary>Equips into a ship weapon slot (weapons, mining laser; later shields, thrusters...).</summary>
	ShipModule,
	/// <summary>A gun used on foot (Pistol, Rifle, Shotgun): hold it in the hotbar and left click. See <see cref="HandWeapon"/>.</summary>
	HandWeapon,
	/// <summary>A melee weapon used on foot (Baseball Bat): hold it in the hotbar and left click to swing. See <see cref="Melee"/>.
	/// Uses the Hand Weapon group's Damage, FireInterval (time between swings) and Range (reach), plus the Melee group.</summary>
	MeleeWeapon,
	/// <summary>Money lying about (dropped by the homeless): picking it up adds its count to your credits, it never takes a slot.</summary>
	Cash,
	/// <summary>Worn by the player in one fixed armor slot (head, torso or legs). See the Armor group.</summary>
	Armor,
	/// <summary>Contraband sold by the black market's drug dealer: one item is a gram, a full stack (28) an ounce.</summary>
	Drug,
	/// <summary>Used up for health (bandage, burger): hold it in the hotbar and left click. See the Consumable group.</summary>
	Consumable,
}

/// <summary>The three armor slots, in the order they show beside the character (head on top).</summary>
public enum ArmorSlot
{
	None,
	Head,
	Torso,
	Legs,
}

/// <summary>
/// An item type, as a data asset (<c>.item</c>) editable in the editor. Inventories hold references to
/// these plus a count. Everything about an item that isn't code lives here.
/// </summary>
[AssetType( Name = "Item", Extension = "item", Category = "SpaceBox" )]
public class ItemDefinition : GameResource
{
	[Property] public string DisplayName { get; set; } = "Item";
	[Property, TextArea] public string Description { get; set; }
	[Property] public ItemKind Kind { get; set; } = ItemKind.Resource;
	[Property] public int MaxStack { get; set; } = 50;

	/// <summary>Placeholder icon until we have art: a coloured tile with a short label.</summary>
	[Property, Group( "Icon" )] public string ShortName { get; set; } = "?";
	[Property, Group( "Icon" )] public Color IconColor { get; set; } = Color.Gray;
	/// <summary>A picture for the slot (e.g. ui/drugs/moon_juice.png). Empty = the coloured tile (armor uses its clothing's icon).</summary>
	[Property, Group( "Icon" ), ImageAssetPath] public string Icon { get; set; }

	/// <summary>Ship modules: the <see cref="Weapon"/> component type to mount on the hardpoint (e.g. "PulseLaser").</summary>
	[Property, Group( "Ship Module" )] public string WeaponType { get; set; }

	/// <summary>Weapons that use ammo (ship modules and hand weapons): the item consumed per shot,
	/// drawn from the pilot's / shooter's inventory.</summary>
	[Property, Group( "Ammo" )] public ItemDefinition AmmoItem { get; set; }

	/// <summary>Hand weapons: damage per hit on a character.</summary>
	[Property, Group( "Hand Weapon" )] public float Damage { get; set; } = 10f;
	/// <summary>Hand weapons: seconds between shots.</summary>
	[Property, Group( "Hand Weapon" )] public float FireInterval { get; set; } = 0.3f;
	/// <summary>Hand weapons: keeps firing while the button is held (else one shot per click).</summary>
	[Property, Group( "Hand Weapon" )] public bool Automatic { get; set; }
	/// <summary>Hand weapons: how far a shot reaches (units).</summary>
	[Property, Group( "Hand Weapon" )] public float Range { get; set; } = 900f;
	/// <summary>Hand weapons: random aim error either side, in degrees.</summary>
	[Property, Group( "Hand Weapon" )] public float Spread { get; set; } = 1f;
	[Property, Group( "Hand Weapon" )] public Color TracerColor { get; set; } = new Color( 1f, 0.85f, 0.45f );
	/// <summary>Hand weapons: shots per trigger pull (a shotgun's pellets), each with its own spread and full <see cref="Damage"/>.</summary>
	[Property, Group( "Hand Weapon" )] public int Pellets { get; set; } = 1;
	/// <summary>Weapons: screen shake (trauma, 0..1) on the victim's camera when it hits a player: ~0.1 a nudge, 1 a full
	/// shake. Per trigger pull: a shotgun's pellets share it, so a full blast is this much and a graze less.</summary>
	[Property, Group( "Hand Weapon" ), Range( 0, 1 )] public float HitShake { get; set; } = 0.35f;
	/// <summary>Weapons: screen shake (trauma, 0..1) on the shooter's own camera per trigger pull, plus a recoil push
	/// back from the aim. 0 = none (melee: the landed hit has its own thud).</summary>
	[Property, Group( "Hand Weapon" ), Range( 0, 1 )] public float FireShake { get; set; }
	/// <summary>Hand weapons: rounds the gun holds (a shotgun's tube). 0 = no magazine: each shot comes straight out of the bag.
	/// With a magazine, rounds are loaded from the bag one at a time (<see cref="ReloadTime"/> each, R or firing empty).</summary>
	[Property, Group( "Hand Weapon" )] public int MagazineSize { get; set; }
	/// <summary>Hand weapons with a magazine: seconds to load one round.</summary>
	[Property, Group( "Hand Weapon" )] public float ReloadTime { get; set; } = 0.5f;
	/// <summary>Hand weapons with a magazine: a reload swaps the whole magazine (mag out, mag in, rack) and fills it once
	/// <see cref="ReloadTime"/> is up (pistol, rifle). Off: rounds go in one at a time, <see cref="ReloadTime"/> each (shotgun).</summary>
	[Property, Group( "Hand Weapon" )] public bool ReloadWholeMagazine { get; set; }
	public bool HasMagazine => MagazineSize > 0;

	/// <summary>Guns: each shot. Melee: each swing.</summary>
	[Property, Group( "Sounds" )] public SoundEvent FireSound { get; set; }
	/// <summary>Guns: the trigger pulled with nothing to fire.</summary>
	[Property, Group( "Sounds" )] public SoundEvent DryFireSound { get; set; }
	/// <summary>Whole-magazine reload: the empty magazine comes out (reload start).</summary>
	[Property, Group( "Sounds" )] public SoundEvent MagOutSound { get; set; }
	/// <summary>Whole-magazine reload: the fresh magazine goes in. Round-at-a-time reload: each round loaded.</summary>
	[Property, Group( "Sounds" )] public SoundEvent MagInSound { get; set; }
	/// <summary>Reload finished (slide / bolt / pump racked).</summary>
	[Property, Group( "Sounds" )] public SoundEvent RackSound { get; set; }
	/// <summary>Melee: a swing connecting with someone.</summary>
	[Property, Group( "Sounds" )] public SoundEvent HitSound { get; set; }

	/// <summary>Melee: screen shake (trauma, 0..1) on the swinger's own camera when the swing lands on someone.</summary>
	[Property, Group( "Melee" ), Range( 0, 1 )] public float ImpactShake { get; set; } = 0.35f;
	/// <summary>Melee: width of the swing in front of you, in degrees (everyone inside it and within Range is hit).</summary>
	[Property, Group( "Melee" )] public float SwingArc { get; set; } = 100f;
	/// <summary>Melee: seconds from the click to the hit, so it lands when the swing animation connects.</summary>
	[Property, Group( "Melee" )] public float HitDelay { get; set; } = 0.2f;

	/// <summary>Armor: the one slot it goes in.</summary>
	[Property, Group( "Armor" )] public ArmorSlot ArmorSlot { get; set; }
	/// <summary>Armor: protection points. The total of everything worn is the % cut from damage (<see cref="PlayerInventory.ArmorProtection"/>).</summary>
	[Property, Group( "Armor" )] public float Protection { get; set; }
	/// <summary>Armor: the s&box clothing put on the body while worn (legs: trousers and shoes). It replaces the avatar's
	/// clothes for that slot (<see cref="Outfits.WithArmor"/>).</summary>
	[Property, Group( "Armor" )] public List<Clothing> ArmorClothing { get; set; } = new();

	public bool IsArmor => Kind == ItemKind.Armor && ArmorSlot != ArmorSlot.None;

	/// <summary>A picture for the slot: armor uses its first clothing piece's icon. Null = the placeholder tile.</summary>
	public string IconImage => IsArmor ? ArmorClothing?.FirstOrDefault( c => c is not null )?.Icon.Path
		: string.IsNullOrEmpty( Icon ) ? null : Icon;

	public bool IsDrug => Kind == ItemKind.Drug;

	/// <summary>Consumables: health it gives back.</summary>
	[Property, Group( "Consumable" )] public float HealAmount { get; set; }
	/// <summary>Consumables: seconds the heal is spread over (0 = all at once). Any damage while it runs cuts off what's left.</summary>
	[Property, Group( "Consumable" )] public float HealDuration { get; set; }
	/// <summary>Consumables: seconds left click must be held to use it (0 = one click).</summary>
	[Property, Group( "Consumable" )] public float UseTime { get; set; }
	/// <summary>Consumables: what the HUD says while it's being used ("Bandaging").</summary>
	[Property, Group( "Consumable" )] public string UseVerb { get; set; }

	public bool IsConsumable => Kind == ItemKind.Consumable;

	public bool IsHandWeapon => Kind == ItemKind.HandWeapon;
	public bool IsMeleeWeapon => Kind == ItemKind.MeleeWeapon;
	public bool IsCash => Kind == ItemKind.Cash;
	/// <summary>Anything held and used with left click to hurt people: guns and melee weapons.</summary>
	public bool IsWeapon => IsHandWeapon || IsMeleeWeapon;

	/// <summary>Held in the hand (hand weapons): how the citizen holds it - picks the pose, aim, fire and reload animations.</summary>
	[Property, Group( "Held" )] public Sandbox.Citizen.CitizenAnimationHelper.HoldTypes HoldType { get; set; } = Sandbox.Citizen.CitizenAnimationHelper.HoldTypes.None;
	/// <summary>Held: one hand or two (only some hold types, like Pistol, use it).</summary>
	[Property, Group( "Held" )] public Sandbox.Citizen.CitizenAnimationHelper.Hand Handedness { get; set; } = Sandbox.Citizen.CitizenAnimationHelper.Hand.Both;
	/// <summary>Held: the model in the character's right hand (on the citizen's hold_R attachment). Empty = nothing shown.</summary>
	[Property, Group( "Held" )] public Model HeldModel { get; set; }
	/// <summary>Held: model offset from the hand attachment (its local space: x forward along the barrel, z up).</summary>
	[Property, Group( "Held" )] public Vector3 HeldOffset { get; set; }
	[Property, Group( "Held" )] public Angles HeldAngles { get; set; }
	[Property, Group( "Held" )] public float HeldScale { get; set; } = 1f;
	/// <summary>Held: material swapped onto the held model, so one model serves every tier (a rusty and an exotic
	/// recolour of the Synty atlas, see Tools/make_weapon_tiers.py). Empty = the model's own material.</summary>
	[Property, Group( "Held" )] public Material HeldMaterial { get; set; }

	/// <summary>Quality tier of a weapon: 1 shoddy (Rusty ...), 2 standard, 3 exotic. 0 = untiered. Only shown through its name and look.</summary>
	[Property, Group( "Trade" )] public int Tier { get; set; }

	/// <summary>Credits a trader pays for one.</summary>
	[Property, Group( "Trade" )] public int SellPrice { get; set; } = 1;

	/// <summary>Credits a black market dealer charges for one (<see cref="BlackMarket"/>). 0 = not for sale.</summary>
	[Property, Group( "Trade" )] public int BuyPrice { get; set; }

	/// <summary>Credits a black market dealer charges for a whole stack (<see cref="MaxStack"/>) at once - drugs' ounce
	/// (28 g). 0 = only sold one at a time.</summary>
	[Property, Group( "Trade" )] public int StackBuyPrice { get; set; }

	/// <summary>What one of these is called at the counter: "1 g" for drugs, else "1".</summary>
	public string UnitName( bool stack ) => IsDrug ? (stack ? "1 oz" : "1 g") : (stack ? $"{MaxStack}" : "1");

	public override string ToString() => DisplayName;
}

/// <summary>An item and how many, used in recipes and starter kits.</summary>
public class ItemAmount
{
	[Property] public ItemDefinition Item { get; set; }
	[Property] public int Count { get; set; } = 1;
}

/// <summary>Lookups for the item assets the game code needs by name (resources, tools...).</summary>
public static class Items
{
	public static ItemDefinition Get( string path ) => ResourceLibrary.Get<ItemDefinition>( path );

	public static ItemDefinition Rock => Get( "items/rock.item" );
	public static ItemDefinition Fuel => Get( "items/fuel.item" );
	public static ItemDefinition Metal => Get( "items/metal.item" );
	public static ItemDefinition HandMiner => Get( "items/hand_miner.item" );
	public static ItemDefinition Pistol => Get( "items/pistol.item" );
	public static ItemDefinition Rifle => Get( "items/rifle.item" );
	public static ItemDefinition SmallRounds => Get( "items/small_rounds.item" );
	public static ItemDefinition Shotgun => Get( "items/shotgun.item" );
	public static ItemDefinition RustyPistol => Get( "items/rusty_pistol.item" );
	public static ItemDefinition RustyRifle => Get( "items/rusty_rifle.item" );
	public static ItemDefinition RustyShotgun => Get( "items/rusty_shotgun.item" );
	public static ItemDefinition ExoticPistol => Get( "items/exotic_pistol.item" );
	public static ItemDefinition ExoticRifle => Get( "items/exotic_rifle.item" );
	public static ItemDefinition ExoticShotgun => Get( "items/exotic_shotgun.item" );
	public static ItemDefinition Shells => Get( "items/shotgun_shells.item" );
	public static ItemDefinition BaseballBat => Get( "items/baseball_bat.item" );
	public static ItemDefinition Cash => Get( "items/cash.item" );

	/// <summary>Drugs, by tier (1-3), as the drug dealer sells them.</summary>
	public static ItemDefinition AlienCloves => Get( "items/drug_alien_cloves.item" );
	public static ItemDefinition SpaceRocks => Get( "items/drug_space_rocks.item" );
	public static ItemDefinition MoonJuice => Get( "items/drug_moon_juice.item" );
	/// <summary>Opens a locked front door: hold E at it (<see cref="DoorBypass"/>). Used up.</summary>
	public static ItemDefinition SecurityBypass => Get( "items/security_bypass.item" );

	/// <summary>Consumables, as the drug dealer sells them: a bandage heals at once, a burger over time.</summary>
	public static ItemDefinition Bandage => Get( "items/bandage.item" );
	public static ItemDefinition Burger => Get( "items/burger.item" );

	/// <summary>Player armor, by slot and tier (1-3), as the black market sells it.</summary>
	public static ItemDefinition WarHelmet => Get( "items/armor_war_helmet.item" );
	public static ItemDefinition RacingHelmet => Get( "items/armor_racing_helmet.item" );
	public static ItemDefinition TrooperHelmet => Get( "items/armor_trooper_helmet.item" );
	public static ItemDefinition ProtectiveCoat => Get( "items/armor_protective_coat.item" );
	public static ItemDefinition WinterCoat => Get( "items/armor_winter_coat.item" );
	public static ItemDefinition TacticalVest => Get( "items/armor_tactical_vest.item" );
	public static ItemDefinition Trackpants => Get( "items/armor_trackpants.item" );
	public static ItemDefinition CammoPants => Get( "items/armor_cammo_pants.item" );
}
