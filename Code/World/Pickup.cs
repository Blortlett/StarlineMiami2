using System;

namespace SpaceBox;

/// <summary>
/// Items floating in space (scattered cargo). Pulled toward the local player when they're close -
/// on a spacewalk, or flying their ship past - and added to their inventory. Whatever doesn't fit stays.
/// Local-only for now (each client simulates its own copy).
///
/// <b>Interior mode</b> (<see cref="SpawnInterior"/>, minimal, from M4): lying on a ship's floor, parented to the ship so it
/// moves with it, and collected when the local player walks over it aboard that ship. M5 (boarding) builds on it.
/// </summary>
public class Pickup : Component
{
	public ItemDefinition Item;
	public int Count;
	public Vector3 Velocity;
	/// <summary>Interior mode: the ship whose floor this lies on (null = floating in space).</summary>
	public Ship Ship;

	const float InteriorGrab = 48f;

	const float CharacterRange = 260f;
	const float ShipExtraRange = 300f;

	TimeSince _age;

	/// <summary>Age starts now (a TimeSince left at its default reads as "ages ago", which skipped the pickup delay).</summary>
	protected override void OnStart() => _age = 0f;

	public static Pickup Spawn( Scene scene, Vector3 position, ItemDefinition item, int count, Vector3 velocity )
	{
		var go = new GameObject( true, $"Pickup ({item?.DisplayName} x{count})" );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NoInterpolation;
		go.WorldPosition = position;
		go.WorldRotation = Rotation.Random;

		var p = go.Components.Create<Pickup>();
		p.Item = item; p.Count = count; p.Velocity = velocity.WithZ( 0 );

		Effects.CreateGlow( go, (item?.IconColor ?? Color.White) * 1.6f, new Vector3( 34, 34, 34 ) );
		Effects.CreateLight( go, item?.IconColor ?? Color.White, 140f );
		return p;
	}

	/// <summary>A pickup lying on a ship's floor at a ship-local point (z is set to the floor).</summary>
	public static Pickup SpawnInterior( Ship ship, Vector3 localPosition, ItemDefinition item, int count )
	{
		var interior = ship.GetComponentInChildren<ShipInterior>();
		float floor = interior.IsValid() ? interior.FloorHeight : 0f;
		var go = new GameObject( ship.GameObject, true, $"Pickup ({item?.DisplayName} x{count})" );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NoInterpolation;
		go.LocalPosition = localPosition.WithZ( floor + 10f );

		var p = go.Components.Create<Pickup>();
		p.Item = item; p.Count = count; p.Ship = ship;

		Effects.CreateGlow( go, (item?.IconColor ?? Color.White) * 1.6f, new Vector3( 22, 22, 10 ) );
		Effects.CreateLight( go, item?.IconColor ?? Color.White, 70f );
		return p;
	}

	protected override void OnUpdate()
	{
		if ( Ship is not null ) { UpdateInterior(); return; }

		float dt = Time.Delta;
		Velocity *= MathF.Exp( -0.8f * dt );
		WorldRotation = Rotation.FromAxis( Vector3.Up, 60f * dt ) * WorldRotation;

		var pilot = PlayerPilot.Local;
		var inv = PlayerInventory.Local;
		if ( pilot is null || inv is null || _age < 0.8f ) { WorldPosition += Velocity * dt; return; }

		// Who's collecting: a spacewalking character, or the ship being flown.
		Vector3? collector = null; float reach = 0f, grab = 0f;
		var ch = pilot.Character;
		if ( ch.IsValid() && ch.IsEva ) { collector = ch.WorldPosition; reach = CharacterRange; grab = 40f; }
		else if ( pilot.Ship.IsValid() ) { collector = pilot.Ship.WorldPosition; reach = pilot.Ship.Radius + ShipExtraRange; grab = pilot.Ship.Radius * 0.6f; }

		if ( collector is Vector3 c && inv.SpaceFor( Item ) > 0 )
		{
			var to = (c - WorldPosition).WithZ( 0 );
			float d = to.Length;
			if ( d < grab )
			{
				int left = inv.Add( Item, Count );
				if ( left < Count ) Toast.Show( $"+{Count - left} {Item.DisplayName}" );
				Count = left;
				if ( Count <= 0 ) { GameObject.Destroy(); return; }
			}
			else if ( d < reach )
			{
				Velocity = Vector3.Lerp( Velocity, to.Normal * 900f, 1f - MathF.Exp( -6f * dt ) );
			}
		}

		WorldPosition += Velocity * dt;
	}

	/// <summary>Interior mode: stay put on the floor; the local player walking over it (aboard, on foot) collects it.</summary>
	void UpdateInterior()
	{
		if ( !Ship.IsValid() ) { GameObject.Destroy(); return; }
		var ch = PlayerPilot.Local?.Character;
		var inv = PlayerInventory.Local;
		if ( _age < 0.5f || !ch.IsValid() || inv is null || ch.IsEva || !ch.IsOnFoot || ch.Ship != Ship ) return;
		if ( new Vector2( ch.LocalPosition.x - LocalPosition.x, ch.LocalPosition.y - LocalPosition.y ).Length > InteriorGrab ) return;
		if ( inv.SpaceFor( Item ) <= 0 ) return;

		int left = inv.Add( Item, Count );
		if ( left < Count ) Toast.Show( $"+{Count - left} {Item.DisplayName}" );
		Count = left;
		if ( Count <= 0 ) GameObject.Destroy();
	}
}
