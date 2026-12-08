using System;

namespace SpaceBox;

/// <summary>
/// Items floating in space (scattered cargo), or lying on a ship's floor. <b>Host-run:</b> only the host spawns them
/// (network-spawned, so everyone sees the same ones), moves them and decides who gets them. The nearest player in reach
/// pulls them in - on a spacewalk, or flying their ship past - and they go into that player's inventory; whatever
/// doesn't fit stays.
///
/// <b>Interior mode</b> (<see cref="SpawnInterior"/>): lying on a ship's floor, parented to the ship so it moves with it,
/// and collected when a player walks over it aboard that ship.
/// </summary>
public class Pickup : Component
{
	[Property] public ItemDefinition Item { get; set; }
	[Sync( SyncFlags.FromHost )] public int Count { get; set; }
	/// <summary>A magazine gun's rounds in its magazine (<see cref="ItemStack.Loaded"/>; -1 = full). Kept when picked up.</summary>
	[Sync( SyncFlags.FromHost )] public int Loaded { get; set; } = -1;
	public Vector3 Velocity;
	/// <summary>Interior mode: the ship whose floor this lies on (null = floating in space). Host side.</summary>
	public Ship Ship;

	const float InteriorGrab = 48f;
	const float CharacterRange = 260f;
	const float ShipExtraRange = 300f;

	TimeSince _age;

	/// <summary>Age starts now (a TimeSince left at its default reads as "ages ago", which skipped the pickup delay).</summary>
	protected override void OnStart() => _age = 0f;

	/// <summary>Host side: a floating pickup. Null (and nothing spawned) on a client.</summary>
	public static Pickup Spawn( Scene scene, Vector3 position, ItemDefinition item, int count, Vector3 velocity, int loaded = -1 )
	{
		if ( !Net.IsAuthority ) { Log.Warning( "Pickup.Spawn on a client: pickups are made by the host" ); return null; }
		var go = new GameObject( true, $"Pickup ({item?.DisplayName} x{count})" );
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = position;
		go.WorldRotation = Rotation.Random;
		var p = go.Components.Create<Pickup>();
		p.Item = item; p.Count = count; p.Loaded = loaded; p.Velocity = velocity.WithZ( 0 );
		Effects.CreateGlow( go, (item?.IconColor ?? Color.White) * 1.6f, new Vector3( 34, 34, 34 ) );
		Effects.CreateLight( go, item?.IconColor ?? Color.White, 140f );
		go.Components.GetOrCreate<SectorVisibility>();   // only sent to players with its sector loaded
		if ( Networking.IsActive ) go.NetworkSpawn();
		return p;
	}

	/// <summary>Host side: a pickup lying on a ship's floor at a ship-local point (z is set to the floor).</summary>
	public static Pickup SpawnInterior( Ship ship, Vector3 localPosition, ItemDefinition item, int count, int loaded = -1 )
	{
		if ( !Net.IsAuthority ) { Log.Warning( "Pickup.SpawnInterior on a client: pickups are made by the host" ); return null; }
		var interior = ship.GetComponentInChildren<ShipInterior>();
		float floor = interior.IsValid() ? interior.FloorHeight : 0f;
		var go = new GameObject( ship.GameObject, true, $"Pickup ({item?.DisplayName} x{count})" );
		go.Flags |= GameObjectFlags.NotSaved;
		go.LocalPosition = localPosition.WithZ( floor + 10f );
		var p = go.Components.Create<Pickup>();
		p.Item = item; p.Count = count; p.Loaded = loaded; p.Ship = ship;
		Effects.CreateGlow( go, (item?.IconColor ?? Color.White) * 1.6f, new Vector3( 22, 22, 10 ) );
		Effects.CreateLight( go, item?.IconColor ?? Color.White, 70f );
		go.Components.Create<NetParent>();   // its parent (a station) may not be built yet on a joining client
		go.Components.GetOrCreate<SectorVisibility>();   // only sent to players with its sector loaded
		if ( Networking.IsActive ) go.NetworkSpawn();
		return p;
	}

	protected override void OnUpdate()
	{
		if ( !Net.IsAuthority ) return;   // the host moves it; everyone else sees the synced transform
		if ( Ship is not null ) { UpdateInterior(); return; }

		float dt = Time.Delta;
		Velocity *= MathF.Exp( -0.8f * dt );
		WorldRotation = Rotation.FromAxis( Vector3.Up, 60f * dt ) * WorldRotation;

		if ( _age >= 0.8f && NearestCollector() is (Vector3 at, float reach, float grab, PlayerInventory inv) )
		{
			var to = (at - WorldPosition).WithZ( 0 );
			float d = to.Length;
			if ( d < grab ) { if ( GiveTo( inv ) ) return; }
			else if ( d < reach ) Velocity = Vector3.Lerp( Velocity, to.Normal * 900f, 1f - MathF.Exp( -6f * dt ) );
		}

		WorldPosition += Velocity * dt;
	}

	/// <summary>The closest player who could collect this (on a spacewalk, or flying a ship they own), with room for it.</summary>
	(Vector3 at, float reach, float grab, PlayerInventory inv)? NearestCollector()
	{
		(Vector3, float, float, PlayerInventory)? best = null;
		float bestD = float.MaxValue;
		var here = WorldPosition;

		foreach ( var ch in Scene.GetAllComponents<PlayerCharacter>() )
		{
			if ( !ch.IsValid() || !ch.IsEva || !ch.IsOnFoot ) continue;
			float d = Net.Distance2D( ch.WorldPosition, here );
			if ( d > CharacterRange || d >= bestD || InventoryOf( ch.Network.OwnerId ) is not PlayerInventory inv || !Fits( inv ) ) continue;
			bestD = d; best = (ch.WorldPosition, CharacterRange, 40f, inv);
		}

		foreach ( var ship in Scene.GetAllComponents<Ship>() )
		{
			if ( !ship.IsValid() || ship.IsStatic || ship.IsDead || ship.CruiseControl ) continue;   // flown ships only
			var inv = ship.OwnerInventory;
			float reach = ship.Radius + ShipExtraRange;
			float d = Net.Distance2D( ship.WorldPosition, here );
			if ( inv is null || d > reach || d >= bestD || !Fits( inv ) ) continue;
			bestD = d; best = (ship.WorldPosition, reach, ship.Radius * 0.6f, inv);
		}
		return best;
	}

	PlayerInventory InventoryOf( Guid owner ) => Net.InventoryOf( Scene, owner );

	/// <summary>Room for it in <paramref name="inv"/> (cash always fits: it goes into credits).</summary>
	bool Fits( PlayerInventory inv ) => Item?.IsCash == true || inv.SpaceFor( Item ) > 0;

	/// <summary>Add what fits to <paramref name="inv"/>; true if the pickup's gone. Cash goes into their credits.</summary>
	bool GiveTo( PlayerInventory inv )
	{
		if ( Item?.IsCash == true )
		{
			inv.AddCredits( Count );
			inv.Notify( $"+${Count}" );
			Count = 0;
			GameObject.Destroy();
			return true;
		}
		int left = inv.Add( Item, Count, loaded: Loaded );
		if ( left < Count ) inv.Notify( $"+{Count - left} {Item.DisplayName}" );
		Count = left;
		if ( Count > 0 ) return false;
		GameObject.Destroy();
		return true;
	}

	/// <summary>Interior mode: stay put on the floor; a player walking over it (aboard, on foot) collects it.</summary>
	void UpdateInterior()
	{
		if ( !Ship.IsValid() ) { GameObject.Destroy(); return; }
		if ( _age < 0.5f ) return;
		foreach ( var ch in Scene.GetAllComponents<PlayerCharacter>() )
		{
			if ( !ch.IsValid() || ch.IsEva || !ch.IsOnFoot || ch.Ship != Ship ) continue;
			if ( new Vector2( ch.LocalPosition.x - LocalPosition.x, ch.LocalPosition.y - LocalPosition.y ).Length > InteriorGrab ) continue;
			if ( InventoryOf( ch.Network.OwnerId ) is PlayerInventory inv && Fits( inv ) && GiveTo( inv ) ) return;
		}
	}
}
