using System;

namespace SpaceBox;

/// <summary>
/// An asteroid you can mine: holds an amount of Rock, shrinks as it's mined, and disappears when empty,
/// coming back elsewhere in its field after <see cref="RespawnTime"/>. Static - it doesn't drift when hit.
/// Mining (hand miner or ship mining laser) puts Rock straight into the miner's container: a player's
/// inventory, or an NPC ship's <see cref="ShipCargo"/>.
/// </summary>
[Title( "Mineable" ), Category( "SpaceBox/World" ), Icon( "diamond" )]
public class Mineable : Component
{
	[Property] public ItemDefinition Yield { get; set; }
	[Property] public int MaxAmount { get; set; } = 40;
	[Property] public float RespawnTime { get; set; } = 60f;

	public int Remaining { get; private set; }
	public float Fraction => MaxAmount > 0 ? (float)Remaining / MaxAmount : 0f;

	/// <summary>Mined out and waiting to respawn.</summary>
	public bool IsDepleted => _depleted || Remaining <= 0;

	/// <summary>Set while something is mining it (for a highlight).</summary>
	public bool BeingMined => _sinceMined < 0.15f;

	/// <summary>Called when depleted, to pick where it comes back. Null = same place.</summary>
	public Func<Vector3> RespawnPosition { get; set; }

	Vector3 _fullScale;
	ModelRenderer _renderer;
	Color _tint;
	float _bank;
	TimeSince _sinceMined = 999f;
	TimeUntil _respawnAt;
	bool _depleted;

	protected override void OnStart()
	{
		Remaining = MaxAmount;
		_fullScale = WorldScale;
		_renderer = GetComponent<ModelRenderer>();
		_tint = _renderer?.Tint ?? Color.White;
	}

	/// <summary>
	/// Mine <paramref name="amount"/> Rock-worth (fractions accumulate) into <paramref name="into"/>.
	/// Returns false if nothing more can be mined (empty, or the container is full). Only a player's
	/// inventory gets the "full" toast; an NPC's hold fills up quietly.
	/// </summary>
	public bool Mine( float amount, ItemContainer into )
	{
		if ( _depleted || Remaining <= 0 || into is null ) return false;
		var item = Yield ?? Items.Rock;
		_sinceMined = 0f;

		_bank += amount;
		int whole = Math.Min( (int)_bank, Remaining );
		if ( whole <= 0 ) return true;

		if ( !into.CanAdd( item, whole ) )
		{
			if ( into is PlayerInventory ) Toast.Warn( "Inventory full - make room" );
			_bank = MathF.Min( _bank, 1f );   // don't bank up a pile while full (a capped NPC hold mines forever)
			return false;
		}
		into.Add( item, whole );
		_bank -= whole;
		Remaining -= whole;

		// Shrink with what's left (by volume), but never to nothing until it's gone.
		WorldScale = _fullScale * MathF.Max( 0.35f, MathF.Pow( Fraction, 1f / 3f ) );
		if ( Remaining <= 0 ) Deplete();
		return true;
	}

	void Deplete()
	{
		_depleted = true;
		_respawnAt = RespawnTime;
		foreach ( var r in Components.GetAll<Renderer>() ) r.Enabled = false;
		foreach ( var c in Components.GetAll<Collider>() ) c.Enabled = false;
		Effects.Flash( Scene, WorldPosition, _tint * 1.5f, _fullScale.x * 60f, 0.4f, 0f );
	}

	protected override void OnUpdate()
	{
		if ( _depleted )
		{
			if ( _respawnAt > 0f ) return;
			if ( RespawnPosition is not null ) WorldPosition = RespawnPosition();
			WorldScale = _fullScale;
			Remaining = MaxAmount;
			_bank = 0f;
			_depleted = false;
			foreach ( var r in Components.GetAll<Renderer>() ) r.Enabled = true;
			foreach ( var c in Components.GetAll<Collider>() ) c.Enabled = true;
			return;
		}

		// Brighten while being mined so it's obvious the beam is doing something.
		if ( _renderer.IsValid() ) _renderer.Tint = BeingMined ? _tint * 1.35f : _tint;
	}
}
