using System;

namespace SpaceBox;

/// <summary>
/// A small crate anyone can search (prefabs/props/lootbox.prefab; one at the front of every slum house, placed by
/// Tools/setup_station.py). E opens the Cargo window on its contents: take things out, put things in.
///
/// The first time anyone opens it the host rolls <see cref="Table"/> into it. The contents live in a small networked
/// object the host spawns then (<see cref="LootContents"/>, keyed by this box's id), so they're synced and host-checked
/// like a ship's hold, and stay for the rest of the session. Cash taken out goes straight into your credits.
/// </summary>
[Title( "Lootbox" ), Category( "SpaceBox/Interior" ), Icon( "redeem" )]
public class Lootbox : CargoHold
{
	/// <summary>Rolled into the box the first time it's opened.</summary>
	[Property] public LootTable Table { get; set; }

	/// <summary>Slots in the box.</summary>
	[Property] public int Size { get; set; } = 12;

	public Lootbox()
	{
		Prompt = "Search crate";
		Range = 100f;
	}

	LootContents _contents;

	/// <summary>Its contents, once someone has opened it (null before).</summary>
	public LootContents Contents => _contents.IsValid() ? _contents
		: _contents = Scene.GetAllComponents<LootContents>().FirstOrDefault( c => c.IsValid() && !c.GameObject.IsDestroyed && c.BoxId == GameObject.Id );

	public override ShipCargo CargoFor( PlayerCharacter character ) => Contents?.Cargo;

	/// <summary>Anyone on foot, in the same station.</summary>
	public override bool CanInteract( PlayerCharacter character ) =>
		Active && character.IsValid() && !character.IsEva && Ship.IsValid() && character.Ship == Ship;

	public override bool CanOpen( PlayerCharacter character ) => CanInteract( character );

	public override string GetPrompt( PlayerCharacter character ) => character?.OpenCargo == this ? "Close" : Prompt;

	/// <summary>Is it a lootbox right now? (A <see cref="HouseCrate"/> stops being one once its house has an owner.)</summary>
	public virtual bool IsLooting => true;

	protected override string ClosedReason => "You can't open this";

	public override void Interact( PlayerCharacter character )
	{
		if ( character.OpenCargo == this ) { character.CloseCargo(); return; }
		if ( !CanOpen( character ) ) { Toast.Warn( ClosedReason ); return; }
		// Not opened yet (on this machine's view): ask the host to fill it. The window shows it as soon as it arrives.
		if ( IsLooting && !Contents.IsValid() ) character.Player?.Inventory?.RequestOpenLootbox( GameObject );
		character.OpenCargoHold( this );
	}

	/// <summary>Host: throw away its contents (loot and all). Opening it again would roll afresh, if it's still a lootbox.</summary>
	internal void HostWipe()
	{
		if ( !Net.IsAuthority ) return;
		if ( Contents.IsValid() ) Contents.GameObject.Destroy();
		_contents = null;
	}

	/// <summary>Host: the contents, made (and rolled from the loot table) the first time.</summary>
	internal LootContents HostOpen()
	{
		if ( !Net.IsAuthority || !IsLooting ) return null;
		if ( Contents.IsValid() ) return Contents;

		var go = new GameObject( true, $"Loot ({GameObject.Name})" );
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = WorldPosition;
		var contents = go.Components.Create<LootContents>();
		contents.BoxId = GameObject.Id;
		var cargo = go.Components.Create<ShipCargo>();
		cargo.Size = Math.Max( 1, Size );

		if ( Table is null ) Log.Warning( $"Lootbox {GameObject.Name} has no loot table" );
		else foreach ( var st in Table.Roll( Random.Shared ) ) cargo.Add( st.Item, st.Count );

		if ( Networking.IsActive ) go.NetworkSpawn();
		_contents = contents;
		return contents;
	}
}

/// <summary>A <see cref="Lootbox"/>'s contents: a <see cref="ShipCargo"/> on a networked object the host spawns the
/// first time the box is opened.</summary>
[Title( "Loot Contents" ), Category( "SpaceBox/Interior" ), Icon( "inventory" )]
public class LootContents : Component
{
	/// <summary>The id of the <see cref="Lootbox"/> object this belongs to.</summary>
	[Sync( SyncFlags.FromHost )] public Guid BoxId { get; set; }

	public ShipCargo Cargo => GetComponent<ShipCargo>();

	public Lootbox Box => Scene.Directory.FindByGuid( BoxId )?.GetComponent<Lootbox>();
}
