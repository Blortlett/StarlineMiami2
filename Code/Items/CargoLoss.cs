using System;

namespace SpaceBox;

/// <summary>
/// What survives when a ship blows up or a player dies: a share of every stack is destroyed, the rest
/// floats out as pickups. One rule for everyone (NPC holds and your own gear).
///
/// Each stack keeps <c>floor(count × (1 - loss))</c>. A single item can't be split, so it survives with
/// a <c>1 - loss</c> chance instead.
/// </summary>
public static class CargoLoss
{
	/// <summary>The share destroyed: 40% (60% survives).</summary>
	public const float Default = 0.4f;

	/// <summary>
	/// Apply the loss to <paramref name="stacks"/> and return the survivors as new stacks (the input is
	/// not changed). <paramref name="seed"/> makes the single-item rolls repeatable (tests); null = random.
	/// </summary>
	public static List<ItemStack> Apply( IEnumerable<ItemStack> stacks, float loss = Default, int? seed = null )
	{
		float keep = 1f - loss.Clamp( 0f, 1f );
		var rng = seed is int s ? new Random( s ) : Random.Shared;
		var kept = new List<ItemStack>();

		foreach ( var st in stacks ?? Enumerable.Empty<ItemStack>() )
		{
			if ( st?.Item is null || st.Count <= 0 ) continue;

			int n = st.Count == 1
				? (rng.NextDouble() < keep ? 1 : 0)
				: (int)MathF.Floor( st.Count * keep + 0.0001f );   // epsilon: 50 × 0.6 must give 30, not 29

			if ( n > 0 ) kept.Add( new ItemStack( st.Item, n, st.Loaded ) );
		}
		return kept;
	}

	/// <summary>Throw items out as floating pickups around a point.</summary>
	public static void Scatter( Scene scene, Vector3 at, IEnumerable<ItemStack> items )
	{
		foreach ( var s in items ?? Enumerable.Empty<ItemStack>() )
		{
			if ( s?.Item is null || s.Count <= 0 ) continue;
			var dir = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward;
			Pickup.Spawn( scene, at + dir * Game.Random.Float( 40f, 220f ), s.Item, s.Count, dir * Game.Random.Float( 150f, 450f ), s.Loaded );
		}
	}
}
