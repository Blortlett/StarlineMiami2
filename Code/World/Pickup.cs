using System;

namespace SpaceBox;

/// <summary>
/// Items floating in space (scattered cargo). Pulled toward the local player when they're close -
/// on a spacewalk, or flying their ship past - and added to their inventory. Whatever doesn't fit stays.
/// Local-only for now (each client simulates its own copy).
/// </summary>
public class Pickup : Component
{
	public ItemDefinition Item;
	public int Count;
	public Vector3 Velocity;

	const float CharacterRange = 260f;
	const float ShipExtraRange = 300f;

	TimeSince _age;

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

	protected override void OnUpdate()
	{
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
}
